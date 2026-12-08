using System.Text;
using MiniChess.Core.Common;
using MiniChess.Core.Controller;
using MiniChess.Core.Events;
using MiniChess.Core.Snapshots;
using MiniChess.Protocol;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Xunit;
using Xunit.Abstractions;
using static MiniChess.Core.Tests.Support.RandomPlay;

namespace MiniChess.Core.Tests
{
    /// <summary>
    /// 스냅샷 차이(SnapshotChanges): 서버가 보낸 차이를 클라이언트가 적용하면 서버의 상태와 같아지는지, 어긋나면 알아채고 전체를 다시 받는지.
    /// </summary>
    public class SnapshotChangesTests
    {
        private static readonly Team[] Teams = { Team.Player1, Team.Player2 };

        private readonly ITestOutputHelper _output;

        public SnapshotChangesTests(ITestOutputHelper output)
        {
            _output = output;
        }

        // 무작위 경기의 매 수마다 두 팀 시점으로, 서버처럼 차이를 만들어 JSON 으로 보내고 클라이언트처럼 받아 적용한 상태가 서버의 스냅샷과 같다.
        // 기준은 경기 시작 메시지로 받은 스냅샷이다(JSON 을 거쳐 읽은 스냅샷을 다시 트리로 만들어도 서버의 트리와 같아야 한다).
        [Theory]
        [InlineData(1)]
        [InlineData(2)]
        [InlineData(3)]
        [InlineData(4)]
        [InlineData(5)]
        [InlineData(6)]
        [InlineData(7)]
        [InlineData(8)]
        public void Changes_RebuildEveryStateOfARandomMatch(int seed)
        {
            GameController game = CreateGame(seed);
            var random = new Random(seed);
            var senders = Teams.ToDictionary(team => team, _ => new SnapshotSender());
            var receivers = Teams.ToDictionary(team => team, _ => new SnapshotReceiver());
            long fullBytes = 0, changeBytes = 0, updates = 0;

            foreach (Team team in Teams)
            {
                var started = new MatchStartedMessage { YourTeam = team, Snapshot = game.GetSnapshot(team) };
                senders[team].SentFull(started.Snapshot);
                receivers[team].Reset(((MatchStartedMessage)ProtocolJson.DecodeServer(ProtocolJson.Encode(started))).Snapshot);
            }

            for (int stepIndex = 0; stepIndex < 600 && !game.State.IsGameOver; stepIndex++)
            {
                Step step = RandomStep(game, random);
                int before = game.State.Events.Count;
                Assert.True(step.Apply(game), $"거부된 행동: {step}");
                IReadOnlyList<GameEvent> events = game.State.Events.Since(before);

                foreach (Team team in Teams)
                {
                    GameSnapshot snapshot = game.GetSnapshot(team);
                    List<EventEnvelope> visible = game.GetVisibleEvents(team, events).Select(ProtocolJson.Wrap).ToList();
                    var update = new StateUpdateMessage { Events = visible };
                    senders[team].Fill(update, snapshot);
                    string json = ProtocolJson.Encode(update);

                    GameSnapshot received = receivers[team].Receive((StateUpdateMessage)ProtocolJson.DecodeServer(json), out bool resync);

                    string context = $"시드 {seed}, {stepIndex} 번째 수 뒤, {team} 시점";
                    Assert.False(resync, context);
                    Assert.True(JToken.DeepEquals(ProtocolJson.ToTree(snapshot), ProtocolJson.ToTree(received)), context);

                    fullBytes += Encoding.UTF8.GetByteCount(ProtocolJson.Encode(new StateUpdateMessage { Events = visible, Snapshot = snapshot }));
                    changeBytes += Encoding.UTF8.GetByteCount(json);
                    updates++;
                }
            }

            _output.WriteLine($"시드 {seed}: 상태 갱신 {updates}번, 평균 전체 {fullBytes / updates}B → 차이 {changeBytes / updates}B ({100 * changeBytes / fullBytes}%)");
            Assert.True(changeBytes * 2 < fullBytes, $"차이({changeBytes}B)가 전체({fullBytes}B)의 절반을 넘는다");
        }

        // 숨김 규칙: 상대에게 숨긴 덫(설치 칸)과 예약 포격(조준 칸)은 그 팀에게 가는 차이에 실리지 않는다.
        // 같은 검사로 주인에게 가는 차이에서는 그 덫과 포격을 찾아내야 검사가 제대로 동작하는 것이다.
        [Fact]
        public void HiddenTrapsAndStrikes_NeverReachTheOpponentsChanges()
        {
            int hiddenSeen = 0, foundInOwnersChanges = 0;
            for (int seed = 1; seed <= 8; seed++)
            {
                GameController game = CreateGame(seed);
                var random = new Random(seed);
                var senders = Teams.ToDictionary(team => team, team =>
                {
                    var sender = new SnapshotSender();
                    sender.SentFull(game.GetSnapshot(team));
                    return sender;
                });

                for (int stepIndex = 0; stepIndex < 600 && !game.State.IsGameOver; stepIndex++)
                {
                    Assert.True(RandomStep(game, random).Apply(game));
                    Dictionary<Team, string> sent = Teams.ToDictionary(team => team, team =>
                    {
                        var update = new StateUpdateMessage();
                        senders[team].Fill(update, game.GetSnapshot(team));
                        return ProtocolJson.Encode(update);
                    });

                    foreach (Team owner in Teams)
                    {
                        Team viewer = owner == Team.Player1 ? Team.Player2 : Team.Player1;
                        foreach (string hidden in HiddenFrom(game, viewer, owner))
                        {
                            hiddenSeen++;
                            Assert.False(sent[viewer].Contains(hidden), $"시드 {seed}, {stepIndex} 번째 수 뒤, {viewer} 에게 숨긴 {hidden} 이 차이에 실림");
                            if (sent[owner].Contains(hidden))
                                foundInOwnersChanges++;
                        }
                    }
                }
            }

            _output.WriteLine($"숨긴 덫/포격 {hiddenSeen}건, 주인에게 가는 차이에서 찾은 것 {foundInOwnersChanges}건");
            Assert.True(hiddenSeen > 0, "무작위 경기에 숨긴 덫이나 포격이 없다");
            Assert.True(foundInOwnersChanges > 0, "주인에게 가는 차이에서도 덫과 포격을 찾지 못한다(검사가 동작하지 않음)");
        }

        /// <summary>owner 팀의 덫과 예약 포격 중 viewer 의 스냅샷에 없는 것(항목마다 한 줄 JSON).</summary>
        private static IEnumerable<string> HiddenFrom(GameController game, Team viewer, Team owner)
        {
            JObject theirs = ProtocolJson.ToTree(game.GetSnapshot(owner));
            JObject mine = ProtocolJson.ToTree(game.GetSnapshot(viewer));
            IEnumerable<string> Items(JObject tree, string list, Func<JObject, bool> pick) =>
                ((JArray)tree[list]).OfType<JObject>().Where(pick).Select(item => item.ToString(Formatting.None));

            IEnumerable<string> visible = Items(mine, "CellEffects", _ => true).Concat(Items(mine, "Strikes", _ => true));
            return Items(theirs, "CellEffects", effect => (string)effect["Layer"] == "Trap" && (string)effect["OwnerTeam"] == owner.ToString())
                .Concat(Items(theirs, "Strikes", strike => (string)strike["SourceTeam"] == owner.ToString()))
                .Except(visible)
                .ToList();
        }

        // 객체는 바뀐 속성만, 목록은 바뀐 위치만 남는다. 목록 길이가 바뀌면 새 길이가 오고, null 과 객체 사이는 새 값으로 바뀐다.
        // 속성 목록이 바뀌는 객체(상태이상의 Parameters 같은 딕셔너리)는 생긴 속성을 새 값으로, 없어진 속성을 이름 목록으로 싣는다.
        [Fact]
        public void Diff_KeepsOnlyWhatChanged_AndApplyRebuildsTheAfterTree()
        {
            JObject before = JObject.Parse("{'A':1,'B':'x','L':[{'x':1},{'x':2},{'x':3}],'N':null,'O':{'P':[1,2]},'Q':{'R':1},'D':{'a':1,'b':2}}");
            JObject after = JObject.Parse("{'A':2,'B':'x','L':[{'x':1},{'x':5}],'N':{'R':1},'O':{'P':[1,2,3]},'Q':null,'D':{'b':3,'c':{'d':4}}}");
            string original = before.ToString();

            JObject changes = SnapshotChanges.Diff(before, after);

            Assert.True(JToken.DeepEquals(
                JObject.Parse("{'A':2,'L':{'Count':2,'1':{'x':5}},'N':{'R':1},'O':{'P':{'Count':3,'2':3}},'Q':null,'D':{'b':3,'c':{'d':4},'-':['a']}}"),
                changes), changes.ToString());
            Assert.True(JToken.DeepEquals(after, SnapshotChanges.Apply(before, changes)));
            Assert.Equal(original, before.ToString());
            Assert.Empty(SnapshotChanges.Diff(after, (JObject)after.DeepClone()));
        }

        // before 의 모양과 맞지 않는 차이는 적용하지 않는다(네트워크 입력은 믿지 않는다).
        [Theory]
        [InlineData("{'L':{'3':1}}")]
        [InlineData("{'L':{'x':1}}")]
        [InlineData("{'L':{'-1':1}}")]
        [InlineData("{'L':{'Count':-1}}")]
        [InlineData("{'L':{'Count':'2'}}")]
        [InlineData("{'L':{'Count':999999999}}")]
        [InlineData("{'-':['Z']}")]
        [InlineData("{'-':'A'}")]
        [InlineData("{'O':{'-':[1]}}")]
        public void Apply_RejectsChangesThatDoNotFit(string changes)
        {
            JObject before = JObject.Parse("{'A':1,'L':[1,2,3],'O':{'P':1}}");

            Assert.Null(SnapshotChanges.Apply(before, JObject.Parse(changes)));
            Assert.Null(SnapshotChanges.Apply(null, new JObject()));
            Assert.Null(SnapshotChanges.Apply(before, null));
        }

        // 해시는 속성 순서와 상관없고 값이 다르면 달라진다.
        [Fact]
        public void Hash_IgnoresPropertyOrder_ButNotValues()
        {
            string hash = SnapshotChanges.Hash(JObject.Parse("{'A':1,'B':{'C':[1,'두'],'D':null}}"));

            Assert.Equal(hash, SnapshotChanges.Hash(JObject.Parse("{'B':{'D':null,'C':[1,'두']},'A':1}")));
            Assert.NotEqual(hash, SnapshotChanges.Hash(JObject.Parse("{'A':1,'B':{'C':['두',1],'D':null}}")));
            Assert.NotEqual(hash, SnapshotChanges.Hash(JObject.Parse("{'A':2,'B':{'C':[1,'두'],'D':null}}")));
            Assert.Equal(16, hash.Length);
        }

        // 해시가 다르면 한 번만 재동기화를 요청하고, 전체 스냅샷이 올 때까지 차이를 버린다. 전체를 받은 뒤에는 다시 차이를 적용한다.
        [Fact]
        public void Receiver_AsksForResyncOnce_AndWaitsForTheFullSnapshot()
        {
            GameController game = CreateGame(1);
            var random = new Random(1);
            var sender = new SnapshotSender();
            var receiver = new SnapshotReceiver();
            sender.SentFull(game.GetSnapshot(Team.Player1));
            receiver.Reset(game.GetSnapshot(Team.Player1));

            StateUpdateMessage Next()
            {
                Assert.True(RandomStep(game, random).Apply(game));
                var update = new StateUpdateMessage();
                sender.Fill(update, game.GetSnapshot(Team.Player1));
                return update;
            }

            StateUpdateMessage broken = Next();
            broken.SnapshotHash = "0000000000000000";
            Assert.Null(receiver.Receive(broken, out bool first));
            Assert.True(first);
            Assert.True(receiver.IsOutOfSync);
            Assert.Null(receiver.Receive(Next(), out bool again));
            Assert.False(again);

            sender.Reset();
            StateUpdateMessage full = Next();
            Assert.Null(full.Changes);
            Assert.Same(full.Snapshot, receiver.Receive(full, out bool afterFull));
            Assert.False(afterFull);
            Assert.False(receiver.IsOutOfSync);

            GameSnapshot resumed = receiver.Receive(Next(), out _);
            Assert.True(JToken.DeepEquals(ProtocolJson.ToTree(game.GetSnapshot(Team.Player1)), ProtocolJson.ToTree(resumed)));
        }

        // 기준 스냅샷 없이 온 차이나, 상태가 빠진 갱신은 어긋난 것으로 본다.
        [Fact]
        public void Receiver_WithoutABase_AsksForResync()
        {
            Assert.Null(new SnapshotReceiver().Receive(new StateUpdateMessage { Changes = new JObject(), SnapshotHash = "x" }, out bool noBase));
            Assert.True(noBase);

            var receiver = new SnapshotReceiver();
            receiver.Reset(CreateGame(1).GetSnapshot(Team.Player1));
            Assert.Null(receiver.Receive(new StateUpdateMessage(), out bool empty));
            Assert.True(empty);
        }
    }
}
