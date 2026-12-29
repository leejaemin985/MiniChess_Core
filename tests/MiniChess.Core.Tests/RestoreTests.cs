using MiniChess.Core.Common;
using MiniChess.Core.Controller;
using MiniChess.Core.Snapshots;
using MiniChess.Core.State;
using MiniChess.Protocol;
using Newtonsoft.Json;
using Newtonsoft.Json.Converters;
using Newtonsoft.Json.Linq;
using Xunit;
using static MiniChess.Core.Tests.Support.RandomPlay;

namespace MiniChess.Core.Tests
{
    /// <summary>
    /// 스냅샷 복원(클라이언트가 화면과 조회에 쓰는 경기): 무작위 경기의 매 수마다, 서버가 보낸 것처럼 ProtocolJson 을 거친 스냅샷으로
    /// 복원한 경기가 같은 스냅샷을 다시 만들고, 그 팀 유닛에 대한 조회에 서버와 같은 답을 내는지 본다.
    /// 복원에서 빠뜨린 값이 있으면 스냅샷이나 조회 결과가 갈라진다.
    /// </summary>
    public class RestoreTests
    {
        private static readonly Team[] Teams = { Team.Player1, Team.Player2 };

        private static readonly JsonSerializer Serializer = JsonSerializer.Create(new JsonSerializerSettings
        {
            Converters = { new StringEnumConverter() },
        });

        [Theory]
        [InlineData(1)]
        [InlineData(2)]
        [InlineData(3)]
        [InlineData(4)]
        [InlineData(5)]
        [InlineData(6)]
        [InlineData(7)]
        [InlineData(8)]
        public void Restored_game_matches_the_server_after_every_step(int seed)
        {
            GameController game = CreateGame(seed);
            GameConfig config = CreateConfig();
            var random = new Random(seed);

            for (int stepIndex = 0; stepIndex < 600 && !game.State.IsGameOver; stepIndex++)
            {
                Step step = RandomStep(game, random);
                foreach (Team viewer in Teams)
                    AssertRestoredMatches(game, config, viewer, step, $"시드 {seed}, {stepIndex} 번째 수 전, {viewer} 시점");

                Assert.True(step.Apply(game), $"거부된 행동: {step}");
            }

            foreach (Team viewer in Teams)
                AssertRestoredMatches(game, config, viewer, null, $"시드 {seed}, 마지막, {viewer} 시점");
        }

        /// <summary>next 가 viewer 팀의 스킬이면 그 지정 순서대로 다중 지정, 범위, 사용 가능 여부, 밀기 미리보기도 비교한다.</summary>
        private static void AssertRestoredMatches(GameController server, GameConfig config, Team viewer, Step next, string context)
        {
            GameSnapshot sent = server.GetSnapshot(viewer);
            GameController client = GameController.Restore(config, OverTheWire(sent));

            Same(context, "스냅샷", Comparable(sent), Comparable(client.GetSnapshot(viewer)));

            foreach (Team team in Teams)
            {
                Same(context, $"{team} 스펠", Summary(server.GetSpell(team)), Summary(client.GetSpell(team)));
                Same(context, $"{team} 스펠 지정 칸", server.GetSpellTargets(team), client.GetSpellTargets(team));
            }

            foreach (Unit unit in server.State.AllUnits().Where(unit => unit.Team == viewer && unit.IsOnBoard))
            {
                int id = unit.Id;
                string at = $"{context}, 유닛 {id}({unit.Stats.Base.Id})";

                List<Position> destinations = server.GetMoveDestinations(id);
                Same(at, "이동 칸", destinations, client.GetMoveDestinations(id));
                foreach (Position destination in destinations)
                    Same(at, $"이동 미리보기 {destination}", server.GetMovePreview(id, destination), client.GetMovePreview(id, destination));

                Same(at, "공격 대상", server.GetAttackTargets(id).Select(target => target.Id), client.GetAttackTargets(id).Select(target => target.Id));
                Same(at, "공격 사거리", server.GetAttackReach(id), client.GetAttackReach(id));
                Same(at, "공격할 장애물", server.GetAttackableObstacles(id), client.GetAttackableObstacles(id));
                Same(at, "기본 공격 가능", server.GetBasicAttackFailReason(id), client.GetBasicAttackFailReason(id));

                List<SkillInfo> skills = server.GetSkills(id);
                Same(at, "스킬", skills.Select(Summary), client.GetSkills(id).Select(Summary));
                foreach (SkillInfo skill in skills)
                {
                    Same(at, $"{skill.Id} 사거리", server.GetSkillReach(id, skill.Id), client.GetSkillReach(id, skill.Id));
                    Same(at, $"{skill.Id} 지정 칸", server.GetSkillTargets(id, skill.Id), client.GetSkillTargets(id, skill.Id));
                }
            }

            if (next == null || next.Kind != "Skill" || next.Team != viewer)
                return;

            string action = $"{context}, 다음 행동 {next.SkillId}";
            for (int count = 0; count <= next.Targets.Count; count++)
            {
                List<Position> chosen = next.Targets.Take(count).ToList();
                Same(action, $"{count}칸 지정 후 지정 칸", server.GetSkillTargets(next.UnitId, next.SkillId, chosen), client.GetSkillTargets(next.UnitId, next.SkillId, chosen));
                Same(action, $"{count}칸 지정 후 착지 칸", server.GetSkillLandingCells(next.UnitId, next.SkillId, chosen), client.GetSkillLandingCells(next.UnitId, next.SkillId, chosen));
                Same(action, $"{count}칸 지정 후 지정 완료", server.IsSkillTargetingComplete(next.UnitId, next.SkillId, chosen), client.IsSkillTargetingComplete(next.UnitId, next.SkillId, chosen));
            }

            Same(action, "범위", server.GetSkillArea(next.UnitId, next.SkillId, next.Targets[0], next.Rotation), client.GetSkillArea(next.UnitId, next.SkillId, next.Targets[0], next.Rotation));
            Same(action, "사용 가능", server.GetSkillFailReason(next.UnitId, next.SkillId, next.Targets, next.Rotation), client.GetSkillFailReason(next.UnitId, next.SkillId, next.Targets, next.Rotation));
            Same(action, "밀기 미리보기", server.GetPushPreview(next.UnitId, next.SkillId, next.Targets), client.GetPushPreview(next.UnitId, next.SkillId, next.Targets));
        }

        /// <summary>서버가 상태 갱신 메시지로 보내고 클라이언트가 읽은 스냅샷.</summary>
        private static GameSnapshot OverTheWire(GameSnapshot snapshot)
        {
            string json = ProtocolJson.Encode(new StateUpdateMessage { Events = new List<EventEnvelope>(), Snapshot = snapshot });
            return Assert.IsType<StateUpdateMessage>(ProtocolJson.DecodeServer(json)).Snapshot;
        }

        /// <summary>
        /// 비교용 스냅샷.
        /// 상태와 장판의 SourceId 가 스냅샷에 없는 유닛(죽은 유닛)을 가리키거나 비어 있으면 뺀다. 스냅샷에는 살아 있는 유닛만 있어
        /// 복원하면 건 유닛이 비고, 클라이언트는 이때 팀 기준으로 표시한다. 살아 있는 유닛을 가리키는 SourceId 는 비교한다.
        /// </summary>
        private static JObject Comparable(GameSnapshot snapshot)
        {
            JObject json = JObject.FromObject(snapshot, Serializer);

            var living = new HashSet<int>(snapshot.Units.Select(unit => unit.Id));
            foreach (JObject value in json.SelectTokens("Units[*].Statuses[*]").Concat(json.SelectTokens("CellEffects[*]")).OfType<JObject>())
            {
                JToken sourceId = value["SourceId"];
                if (sourceId != null && (sourceId.Type != JTokenType.Integer || !living.Contains(sourceId.Value<int>())))
                    value.Remove("SourceId");
            }

            return json;
        }

        private static object Summary(SpellInfo spell) => new { spell.Definition.Id, spell.Usable, spell.CooldownLeft, spell.ApCost };

        private static object Summary(SkillInfo skill) => new { skill.Id, skill.IsExtra, skill.Usable, skill.CanRotate };

        private static void Same(string context, string what, object server, object client)
        {
            string difference = FirstDifference(ToJson(server), ToJson(client), what);
            Assert.True(difference == null, $"{context}: {difference}");
        }

        private static JToken ToJson(object value) => value as JToken ?? (value == null ? JValue.CreateNull() : JToken.FromObject(value, Serializer));

        /// <summary>처음 다른 곳의 경로와 두 값. 같으면 null.</summary>
        private static string FirstDifference(JToken server, JToken client, string path)
        {
            if (JToken.DeepEquals(server, client))
                return null;

            if (server is JObject serverObject && client is JObject clientObject)
            {
                IEnumerable<string> names = serverObject.Properties().Select(p => p.Name).Union(clientObject.Properties().Select(p => p.Name));
                foreach (string name in names)
                {
                    string difference = FirstDifference(serverObject[name], clientObject[name], $"{path}.{name}");
                    if (difference != null)
                        return difference;
                }
            }
            else if (server is JArray serverArray && client is JArray clientArray && serverArray.Count == clientArray.Count)
            {
                for (int i = 0; i < serverArray.Count; i++)
                {
                    string difference = FirstDifference(serverArray[i], clientArray[i], $"{path}[{i}]");
                    if (difference != null)
                        return difference;
                }
            }

            return $"{path} 서버 {server?.ToString(Formatting.None) ?? "없음"} / 복원 {client?.ToString(Formatting.None) ?? "없음"}";
        }
    }
}
