using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using MiniChess.Core.Common;
using MiniChess.Protocol;
using MiniChess.Protocol.Accounts;
using MiniChess.Protocol.Connection;
using MiniChess.Protocol.Requests;
using Newtonsoft.Json.Serialization;
using Xunit;

namespace MiniChess.Core.Tests
{
    /// <summary>
    /// 프로토콜 모양이 바뀌면 ProtocolInfo.Version 도 올렸는지 확인한다. 모양은 메시지와 이벤트의 종류 이름,
    /// 각각이 JSON 으로 쓰는 속성 이름과 형식(중첩된 스냅샷 포함), enum 멤버 이름, 연결 오류와 요청 실패의 코드 목록,
    /// HTTP(방 목록, 켜진 콘텐츠와 수치, 계정 API)의 경로와 요청, 답, 실패 본문의 형식, 계정 실패 코드와 그 HTTP 상태다.
    /// 중첩 클래스의 이름은 JSON 에 나오지 않으므로 넣지 않는다.
    /// 모양은 그대로이고 규칙 코드만 바뀐 경우는 잡지 못한다(그때도 버전은 올린다. README 5장).
    /// </summary>
    public class ProtocolShapeTests
    {
        // ProtocolInfo.Version 을 올릴 때 두 값을 같이 고친다. 버전을 그대로 두고 모양 값만 고치지 않는다.
        private const int RecordedVersion = 33;
        private const string RecordedShape = "5f3bf68fd274a997";

        [Fact]
        public void ProtocolShape_ChangesOnlyWithAVersionBump()
        {
            string shape = ProtocolShape.Hash();
            int version = ProtocolInfo.Version; // 상수끼리 비교하면 한쪽 분기가 도달 불가 경고(CS0162)가 된다

            Assert.True(version >= RecordedVersion, $"ProtocolInfo.Version({version})이 기록한 버전({RecordedVersion})보다 낮다.");
            if (version == RecordedVersion)
            {
                Assert.True(shape == RecordedShape,
                    $"프로토콜 모양이 바뀌었는데 ProtocolInfo.Version 이 그대로다. 버전을 올리고 " +
                    $"RecordedVersion = {version + 1}, RecordedShape = \"{shape}\" 로 고친다.");
            }
            else
            {
                Assert.Fail($"ProtocolInfo.Version 을 올렸다. RecordedVersion = {version}, RecordedShape = \"{shape}\" 로 고친다.");
            }
        }

        // 모양 계산이 실제 변화를 잡는지: 속성 이름, 속성 형식, enum 멤버, 중첩 클래스의 속성이 바뀌면 달라지고 클래스 이름만 바뀌면 그대로다.
        [Fact]
        public void Shape_ChangesWithWireFormat_NotWithClassNames()
        {
            string original = ProtocolShape.Of(typeof(Sample));

            Assert.NotEqual(original, ProtocolShape.Of(typeof(RenamedProperty)));
            Assert.NotEqual(original, ProtocolShape.Of(typeof(ChangedType)));
            Assert.NotEqual(original, ProtocolShape.Of(typeof(ExtraEnumMember)));
            Assert.NotEqual(original, ProtocolShape.Of(typeof(ChangedNested)));
            Assert.Equal(original, ProtocolShape.Of(typeof(RenamedClass)));
        }

        private enum Color { Red, Blue }
        private enum MoreColor { Red, Blue, Green }
        private class Inner { public int Hp { get; set; } }
        private class OtherInner { public int Hp { get; set; } }
        private class InnerWithShield { public int Hp { get; set; } public int Shield { get; set; } }

        private class Sample { public int Id { get; set; } public Color Color { get; set; } public List<Inner> Items { get; set; } public Position? At { get; set; } }
        private class RenamedProperty { public int Key { get; set; } public Color Color { get; set; } public List<Inner> Items { get; set; } public Position? At { get; set; } }
        private class ChangedType { public long Id { get; set; } public Color Color { get; set; } public List<Inner> Items { get; set; } public Position? At { get; set; } }
        private class ExtraEnumMember { public int Id { get; set; } public MoreColor Color { get; set; } public List<Inner> Items { get; set; } public Position? At { get; set; } }
        private class ChangedNested { public int Id { get; set; } public Color Color { get; set; } public List<InnerWithShield> Items { get; set; } public Position? At { get; set; } }
        private class RenamedClass { public int Id { get; set; } public Color Color { get; set; } public List<OtherInner> Items { get; set; } public Position? At { get; set; } }

        /// <summary>ProtocolJson 과 같은 방식(Newtonsoft 기본 계약, Position 은 {X, Y}, enum 은 이름)으로 본 JSON 모양.</summary>
        private static class ProtocolShape
        {
            private static readonly DefaultContractResolver Resolver = new DefaultContractResolver();

            public static string Hash()
            {
                var lines = new List<string>();
                lines.AddRange(MessageTypes.Client.Select(type => $"client {MessageTypes.NameOf(type)} {Of(type)}"));
                lines.AddRange(MessageTypes.Server.Select(type => $"server {MessageTypes.NameOf(type)} {Of(type)}"));
                lines.AddRange(EventTypes.All.Select(type => $"event {type.Name} {Of(type)}"));
                lines.Add($"http {ProtocolInfo.RoomsPath} {Of(typeof(RoomListResponse))}");
                lines.Add($"http {ProtocolInfo.ContentPath} {Of(typeof(ContentRelease))}");
                lines.Add($"http {ProtocolInfo.BalancePath} {string.Join(",", GameBalance.Preset.Paths())}");
                lines.Add($"http POST {ProtocolInfo.GuestSignUpPath} {Of(typeof(GuestSignUpRequest))} -> {Of(typeof(GuestSignUpResponse))}");
                lines.Add($"http POST {ProtocolInfo.GuestLoginPath} {Of(typeof(GuestLoginRequest))} -> {Of(typeof(LoginResponse))}");
                lines.Add($"http POST {ProtocolInfo.PasswordSignUpPath} {Of(typeof(PasswordSignUpRequest))} -> {Of(typeof(LoginResponse))}");
                lines.Add($"http POST {ProtocolInfo.PasswordLoginPath} {Of(typeof(PasswordLoginRequest))} -> {Of(typeof(LoginResponse))}");
                lines.Add($"http GET {ProtocolInfo.ProfilePath} -> {Of(typeof(AccountProfile))}");
                lines.Add($"http PUT {ProtocolInfo.NicknamePath} {Of(typeof(NicknameChangeRequest))} -> {Of(typeof(AccountProfile))}");
                lines.Add($"http failure {Of(typeof(AccountFailure))}");
                lines.AddRange(AccountErrors.All.Select(code => $"account-error {code} status={AccountErrors.StatusOf(code)}"));
                lines.AddRange(ConnectionErrors.All.Select(code => $"connection-error {code} closes={ConnectionErrors.ClosesConnection(code)}"));
                lines.AddRange(RequestFailures.All.Select(code => $"request-failure {code}"));
                lines.Sort(StringComparer.Ordinal);

                using (SHA256 sha = SHA256.Create())
                {
                    byte[] hash = sha.ComputeHash(Encoding.UTF8.GetBytes(string.Join("\n", lines)));
                    return string.Concat(hash.Take(8).Select(b => b.ToString("x2")));
                }
            }

            public static string Of(Type type) => Of(type, new HashSet<Type>());

            private static string Of(Type type, HashSet<Type> path)
            {
                if (type == typeof(Position))
                    return "{X:Int32,Y:Int32}";

                Type underlying = Nullable.GetUnderlyingType(type);
                if (underlying != null)
                    return Of(underlying, path) + "?";

                if (type.IsEnum)
                    return "enum[" + string.Join(",", Enum.GetNames(type).OrderBy(name => name, StringComparer.Ordinal)) + "]";

                if (type == typeof(object))
                    return "any";

                JsonContract contract = Resolver.ResolveContract(type);
                switch (contract)
                {
                    case JsonPrimitiveContract _:
                        return type.Name;
                    case JsonDictionaryContract dictionary:
                        return "{" + Of(dictionary.DictionaryKeyType ?? typeof(object), path) + ":" + Of(dictionary.DictionaryValueType ?? typeof(object), path) + "}";
                    case JsonArrayContract array:
                        return "[" + Of(array.CollectionItemType ?? typeof(object), path) + "]";
                    case JsonObjectContract obj:
                        if (!path.Add(type))
                            return "<cycle>";

                        string properties = string.Join(",", obj.Properties
                            .Where(property => !property.Ignored && property.Readable)
                            .OrderBy(property => property.PropertyName, StringComparer.Ordinal)
                            .Select(property => property.PropertyName + ":" + Of(property.PropertyType, path)));
                        path.Remove(type);
                        return "{" + properties + "}";
                    default:
                        return contract.GetType().Name;
                }
            }
        }
    }
}
