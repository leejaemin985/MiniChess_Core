using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using MiniChess.Core.Snapshots;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace MiniChess.Protocol
{
    /// <summary>
    /// 스냅샷 차이. 상태 갱신마다 전체 스냅샷 대신 앞 스냅샷에서 바뀐 부분만 보낸다(StateUpdateMessage.Changes).
    /// 스냅샷 타입을 몰라도 되게 JSON 트리(ProtocolJson.ToTree)끼리 비교하므로, 스냅샷에 값이 늘어도 여기는 고치지 않는다.
    /// 차이는 바뀐 곳만 남긴 트리다.
    ///   - 객체: 바뀌거나 생긴 속성만. 앞뒤 값이 둘 다 객체거나 둘 다 목록이면 그 안의 차이, 아니면 새 값.
    ///     없어진 속성(딕셔너리처럼 속성 목록이 바뀌는 객체)은 RemovedKey 에 이름 목록으로 온다.
    ///   - 목록: 위치("0", "1", ...)별 차이. 길이가 바뀌면 CountKey 에 새 길이가 오고, 늘어난 칸은 새 값으로 온다.
    ///   예: { "TurnNumber": 8, "Units": { "Count": 3, "0": { "Hp": 5 } }, "Parameters": { "Heal": 2, "-": ["Damage"] } }
    /// 받는 쪽은 적용한 결과의 해시(Hash)를 서버가 보낸 해시와 비교해 어긋남을 알아챈다.
    /// </summary>
    public static class SnapshotChanges
    {
        /// <summary>목록 차이에서 새 길이를 담는 키. 위치 키는 숫자라 겹치지 않는다.</summary>
        public const string CountKey = "Count";

        /// <summary>객체 차이에서 없어진 속성의 이름 목록을 담는 키. 스냅샷의 속성 이름과 딕셔너리 키로 쓰지 않는 글자다.</summary>
        public const string RemovedKey = "-";

        /// <summary>before 에서 after 로 바뀐 부분. 같으면 빈 객체.</summary>
        public static JObject Diff(JObject before, JObject after) => DiffObject(before, after) ?? new JObject();

        /// <summary>before 에 changes 를 적용한 새 트리(before 는 바꾸지 않는다). changes 가 before 의 모양과 맞지 않으면 null.</summary>
        public static JObject Apply(JObject before, JObject changes)
        {
            if (before == null || changes == null)
                return null;

            var result = (JObject)before.DeepClone();
            return ApplyObject(result, changes) ? result : null;
        }

        /// <summary>
        /// 트리의 지문: 속성을 이름 순으로 정렬해 쓴 JSON 의 SHA-256 앞 8바이트(16진수).
        /// 실행 환경(서버의 .NET, Unity 의 Mono)마다 반사로 얻는 속성 순서가 다를 수 있어 정렬한다.
        /// </summary>
        public static string Hash(JToken tree)
        {
            var text = new StringWriter(CultureInfo.InvariantCulture);
            using (var writer = new JsonTextWriter(text))
                WriteSorted(writer, tree);

            using (SHA256 sha = SHA256.Create())
                return string.Concat(sha.ComputeHash(Encoding.UTF8.GetBytes(text.ToString())).Take(8).Select(b => b.ToString("x2")));
        }

        /// <summary>바뀌지 않았으면 null.</summary>
        private static JToken DiffValue(JToken before, JToken after)
        {
            if (before is JObject beforeObject && after is JObject afterObject)
                return DiffObject(beforeObject, afterObject);
            if (before is JArray beforeArray && after is JArray afterArray)
                return DiffArray(beforeArray, afterArray);

            return JToken.DeepEquals(before, after) ? null : after.DeepClone();
        }

        private static JObject DiffObject(JObject before, JObject after)
        {
            JObject changes = null;
            foreach (JProperty property in after.Properties())
            {
                JToken change = DiffValue(before[property.Name], property.Value);
                if (change != null)
                    (changes ??= new JObject()).Add(property.Name, change);
            }

            string[] removed = before.Properties().Select(property => property.Name).Where(name => after.Property(name) == null).ToArray();
            if (removed.Length > 0)
                (changes ??= new JObject()).Add(RemovedKey, new JArray(removed));

            return changes;
        }

        private static JObject DiffArray(JArray before, JArray after)
        {
            JObject changes = null;
            if (before.Count != after.Count)
                (changes ??= new JObject()).Add(CountKey, after.Count);

            for (int i = 0; i < after.Count; i++)
            {
                JToken change = i < before.Count ? DiffValue(before[i], after[i]) : after[i].DeepClone();
                if (change != null)
                    (changes ??= new JObject()).Add(i.ToString(CultureInfo.InvariantCulture), change);
            }

            return changes;
        }

        private static bool ApplyObject(JObject target, JObject changes)
        {
            foreach (JProperty change in changes.Properties())
            {
                if (change.Name == RemovedKey)
                {
                    if (!(change.Value is JArray names))
                        return false;
                    foreach (JToken name in names)
                    {
                        if (name.Type != JTokenType.String || !target.Remove((string)name))
                            return false;
                    }

                    continue;
                }

                JToken current = target[change.Name];
                if (current == null)
                {
                    target.Add(change.Name, change.Value.DeepClone());
                    continue;
                }

                JToken updated = ApplyValue(current, change.Value);
                if (updated == null)
                    return false;
                if (updated != current)
                    target[change.Name] = updated;
            }

            return true;
        }

        private static bool ApplyArray(JArray target, JObject changes)
        {
            JToken count = changes[CountKey];
            if (count != null)
            {
                // 목록 길이는 메시지 크기를 넘을 수 없다(잘못된 값으로 큰 목록을 만들지 않게).
                if (count.Type != JTokenType.Integer || (long)count < 0 || (long)count > ProtocolInfo.MaxMessageBytes)
                    return false;

                int length = (int)count;
                while (target.Count > length)
                    target.RemoveAt(target.Count - 1);
                while (target.Count < length)
                    target.Add(JValue.CreateNull());
            }

            foreach (JProperty change in changes.Properties().Where(property => property.Name != CountKey))
            {
                if (!int.TryParse(change.Name, NumberStyles.None, CultureInfo.InvariantCulture, out int index) || index >= target.Count)
                    return false;

                JToken current = target[index];
                JToken updated = ApplyValue(current, change.Value);
                if (updated == null)
                    return false;
                if (updated != current)
                    target[index] = updated;
            }

            return true;
        }

        /// <summary>current 를 바꾼 결과(그 안을 고쳤으면 current 그대로, 아니면 새 값). 맞지 않으면 null.</summary>
        private static JToken ApplyValue(JToken current, JToken change)
        {
            if (change is JObject nested)
            {
                if (current is JObject currentObject)
                    return ApplyObject(currentObject, nested) ? currentObject : null;
                if (current is JArray currentArray)
                    return ApplyArray(currentArray, nested) ? currentArray : null;
            }

            return change.DeepClone();
        }

        private static void WriteSorted(JsonWriter writer, JToken token)
        {
            switch (token)
            {
                case JObject obj:
                    writer.WriteStartObject();
                    foreach (JProperty property in obj.Properties().OrderBy(property => property.Name, System.StringComparer.Ordinal))
                    {
                        writer.WritePropertyName(property.Name);
                        WriteSorted(writer, property.Value);
                    }

                    writer.WriteEndObject();
                    break;
                case JArray array:
                    writer.WriteStartArray();
                    foreach (JToken item in array)
                        WriteSorted(writer, item);
                    writer.WriteEndArray();
                    break;
                default:
                    token.WriteTo(writer);
                    break;
            }
        }
    }

    /// <summary>
    /// 서버 쪽: 한 연결에 마지막으로 보낸 스냅샷을 기억해 두고, 다음 상태 갱신에 차이와 해시를 담는다.
    /// 앞에 보낸 것이 없으면(Reset 뒤) 전체를 담는다.
    /// </summary>
    public sealed class SnapshotSender
    {
        private JObject _last;

        /// <summary>전체 스냅샷을 보냈다(경기 시작, 다시 입장). 이후 차이는 이 상태에서 잰다.</summary>
        public void SentFull(GameSnapshot snapshot) => _last = ProtocolJson.ToTree(snapshot);

        /// <summary>다음 상태 갱신에 전체를 담게 한다(재동기화 요청).</summary>
        public void Reset() => _last = null;

        /// <summary>상태 갱신에 지금 상태를 담는다. 앞에 보낸 것이 있으면 Changes 와 SnapshotHash, 없으면 Snapshot.</summary>
        public void Fill(StateUpdateMessage update, GameSnapshot snapshot)
        {
            JObject current = ProtocolJson.ToTree(snapshot);
            if (_last == null)
            {
                update.Snapshot = snapshot;
            }
            else
            {
                update.Changes = SnapshotChanges.Diff(_last, current);
                update.SnapshotHash = SnapshotChanges.Hash(current);
            }

            _last = current;
        }
    }

    /// <summary>
    /// 클라이언트 쪽: 마지막으로 받은 스냅샷을 들고 있다가 상태 갱신의 차이를 적용해 지금 상태를 만든다.
    /// 적용할 수 없거나 해시가 다르면 어긋난 것이다. 그때부터 전체 스냅샷이 올 때까지 차이는 버린다(받는 쪽은 ResyncMessage 를 한 번 보낸다).
    /// </summary>
    public sealed class SnapshotReceiver
    {
        private JObject _last;

        /// <summary>어긋나서 전체 스냅샷을 기다리는 중.</summary>
        public bool IsOutOfSync { get; private set; }

        /// <summary>전체 스냅샷을 받았다(경기 시작, 다시 입장). 이후 차이는 이 상태에 적용한다. null 이면 처음 상태로.</summary>
        public void Reset(GameSnapshot snapshot)
        {
            _last = snapshot == null ? null : ProtocolJson.ToTree(snapshot);
            IsOutOfSync = false;
        }

        /// <summary>
        /// 상태 갱신이 알려 준 지금 상태. 전체가 왔으면 그것, 차이가 왔으면 적용한 결과.
        /// 만들 수 없으면 null 이고, 이번에 처음 어긋났으면 resync 가 true 다(전체를 다시 요청한다).
        /// </summary>
        public GameSnapshot Receive(StateUpdateMessage update, out bool resync)
        {
            resync = false;
            if (update.Snapshot != null)
            {
                Reset(update.Snapshot);
                return update.Snapshot;
            }

            if (IsOutOfSync)
                return null;

            JObject next = SnapshotChanges.Apply(_last, update.Changes);
            GameSnapshot snapshot = next != null && SnapshotChanges.Hash(next) == update.SnapshotHash ? ProtocolJson.ReadSnapshot(next) : null;
            if (snapshot == null)
            {
                IsOutOfSync = true;
                resync = true;
                return null;
            }

            _last = next;
            return snapshot;
        }
    }
}
