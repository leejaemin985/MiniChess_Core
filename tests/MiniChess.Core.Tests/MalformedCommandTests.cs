using MiniChess.Core.Common;
using MiniChess.Core.Controller;
using MiniChess.Core.Skills.Areas;
using MiniChess.Core.State;
using MiniChess.Protocol;
using Newtonsoft.Json;
using Xunit;
using static MiniChess.Core.Tests.Support.RandomPlay;

namespace MiniChess.Core.Tests
{
    /// <summary>
    /// 서버가 받는 명령은 믿을 수 없다. 무작위 경기의 매 수 사이에 잘못되었을 수 있는 명령을 CommandExecutor 로 넣어,
    /// 예외 없이 처리되고, 실패한 명령은 상태를 바꾸지 않고, 성공한 명령은 결과를 프로토콜 메시지로 보낼 수 있는지 본다. 명령은 두 가지로 만든다.
    ///   - 아무렇게나 만든 명령: 범위 밖 좌표, 남의 유닛, 없는 스킬, 지난 턴 번호, 정의되지 않은 팀, 빠진 값 등. 앞쪽 검사를 본다.
    ///   - 지금 할 수 있는 행동에서 한 값만 망가뜨린 명령: 회전, 지정 칸 하나, 지정 칸 수, 팀 등. 앞쪽 검사를 통과해 깊은 검사까지 간다.
    /// 명령 처리 중 예외가 나면 서버가 경기를 무효 처리하므로, 예외를 낼 수 있는 입력은 지고 있는 쪽이 판을 무효로 만드는 수단이 된다.
    /// </summary>
    public class MalformedCommandTests
    {
        [Theory]
        [InlineData(1)]
        [InlineData(2)]
        [InlineData(3)]
        [InlineData(4)]
        [InlineData(5)]
        [InlineData(6)]
        [InlineData(7)]
        [InlineData(8)]
        public void Malformed_commands_never_throw_and_failures_leave_the_game_unchanged(int seed)
        {
            GameController game = CreateGame(seed);
            var random = new Random(seed);
            var commands = new CommandSource(game, random);

            for (int stepIndex = 0; stepIndex < 300 && !game.State.IsGameOver; stepIndex++)
            {
                string context = $"시드 {seed}, {stepIndex} 번째 수 전";
                for (int i = 0; i < 2 && !game.State.IsGameOver; i++)
                    AssertHandled(game, commands.Arbitrary(), context);
                for (int i = 0; i < 2 && !game.State.IsGameOver; i++)
                    AssertHandled(game, commands.Corrupt(RandomStep(game, random)), context);

                if (!game.State.IsGameOver)
                    RandomStep(game, random).Apply(game);
            }
        }

        private static void AssertHandled(GameController game, (Team Team, CommandMessage Command) sent, string context)
        {
            string before1 = View(game, Team.Player1);
            string before2 = View(game, Team.Player2);
            int eventCount = game.State.Events.Count;
            // ProtocolJson 은 정의되지 않은 enum 값을 쓰지 못하므로(그런 값은 수신 단계에서 해석 실패로 걸러진다) 기본 직렬화로 적는다.
            string at = $"{context}: {sent.Team} {sent.Command.GetType().Name} {JsonConvert.SerializeObject(sent.Command)}";

            CommandOutcome outcome;
            try
            {
                outcome = CommandExecutor.Execute(game, sent.Team, sent.Command);
                if (outcome.Success)
                {
                    // 서버처럼 결과를 양쪽 시점으로 걸러 보낼 수 있어야 한다(보내다 실패해도 경기가 무효 처리된다).
                    foreach (Team viewer in new[] { Team.Player1, Team.Player2 })
                    {
                        ProtocolJson.Encode(new StateUpdateMessage
                        {
                            Events = game.GetVisibleEvents(viewer, outcome.Events).Select(ProtocolJson.Wrap).ToList(),
                            Snapshot = game.GetSnapshot(viewer),
                        });
                    }
                }
            }
            catch (Exception exception)
            {
                Assert.Fail($"{at} 에서 예외: {exception}");
                return;
            }

            if (outcome.Success)
                return;

            Assert.True(eventCount == game.State.Events.Count, $"{at} 가 {outcome.Reason} 로 실패했는데 이벤트가 생김");
            Assert.True(before1 == View(game, Team.Player1) && before2 == View(game, Team.Player2), $"{at} 가 {outcome.Reason} 로 실패했는데 상태가 바뀜");
        }

        private static string View(GameController game, Team viewer)
        {
            return ProtocolJson.Encode(new StateUpdateMessage { Snapshot = game.GetSnapshot(viewer) });
        }

        /// <summary>잘못되었을 수 있는 명령을 만든다. 가끔은 맞는 명령이 나와 성공해도 된다.</summary>
        private sealed class CommandSource
        {
            private readonly GameController _game;
            private readonly Random _random;
            private readonly List<string> _skillIds;
            private readonly List<string> _characterIds;
            private readonly int _maxUnitId;

            public CommandSource(GameController game, Random random)
            {
                _game = game;
                _random = random;
                _skillIds = game.State.AllUnits().SelectMany(unit => unit.Stats.Base.SkillIds).Distinct().ToList();
                _skillIds.Add("no_such_skill");
                _skillIds.Add(string.Empty);
                _characterIds = game.GetCharacters().Select(character => character.Id).ToList();
                _characterIds.Add("no_such_character");
                _maxUnitId = game.State.AllUnits().Max(unit => unit.Id);
            }

            public (Team, CommandMessage) Arbitrary()
            {
                CommandMessage command = _random.Next(8) switch
                {
                    0 => new MoveMessage { UnitId = MaybeUnitId(), Destination = MaybeCell() },
                    1 => new AttackMessage { UnitId = MaybeUnitId(), TargetUnitId = MaybeUnitId() },
                    2 => new AttackObstacleMessage { UnitId = MaybeUnitId(), Target = MaybeCell() },
                    3 => new PlaceUnitsMessage { Placements = Placements() },
                    4 => new EndTurnMessage(),
                    5 => new CastSpellMessage { Targets = Chance(10) ? null : Cells(_random.Next(0, 4)) },
                    6 => new SelectLineupMessage
                    {
                        CharacterIds = Chance(10) ? null : Enumerable.Range(0, _random.Next(0, 6)).Select(_ => Chance(10) ? null : OneOf(_characterIds)).ToList(),
                        SpellId = Chance(50) ? "no_such_spell" : null,
                    },
                    _ => new UseSkillMessage
                    {
                        UnitId = MaybeUnitId(),
                        SkillId = OneOf(_skillIds),
                        Targets = Chance(10) ? null : Cells(_random.Next(0, 6)),
                        Rotation = UndefinedOrAnyRotation(),
                    },
                };
                command.TurnNumber = _game.State.TurnNumber + (Chance(10) ? _random.Next(-1, 2) : 0);
                return (Chance(10) ? (Team)_random.Next(-1, 4) : AnyTeam(), command);
            }

            /// <summary>지금 할 수 있는 행동 step 에서 한 값만 바꾼 명령.</summary>
            public (Team, CommandMessage) Corrupt(Step step)
            {
                Team team = Chance(15) ? Opponent(step.Team) : step.Team;
                CommandMessage command = step.Kind switch
                {
                    "Move" => new MoveMessage { UnitId = step.UnitId, Destination = Cell() },
                    "Attack" => new AttackMessage { UnitId = step.UnitId, TargetUnitId = UnitId() },
                    "Obstacle" => new AttackObstacleMessage { UnitId = step.UnitId, Target = Cell() },
                    "Skill" => CorruptSkill(step),
                    "Spell" => new CastSpellMessage { Targets = step.Targets.Append(Cell()).ToList() },
                    _ => new EndTurnMessage(),
                };
                if (command is EndTurnMessage)
                    team = Opponent(step.Team);

                command.TurnNumber = _game.State.TurnNumber;
                return (team, command);
            }

            private UseSkillMessage CorruptSkill(Step step)
            {
                List<Position> targets = step.Targets.ToList();
                if (targets.Count == 0)
                    targets.Add(Cell());

                AreaRotation rotation = step.Rotation;
                switch (_random.Next(5))
                {
                    case 0:
                        rotation = UndefinedOrAnyRotation(always: true);
                        break;
                    case 1:
                        targets[_random.Next(targets.Count)] = Cell();
                        break;
                    case 2:
                        targets.Add(Chance(50) ? Cell() : targets[0]);
                        break;
                    case 3:
                        if (targets.Count > 1)
                            targets.RemoveAt(_random.Next(targets.Count));
                        else
                            targets[0] = Cell();
                        break;
                    default:
                        targets.Insert(0, targets[0]);
                        break;
                }

                return new UseSkillMessage { UnitId = step.UnitId, SkillId = step.SkillId, Targets = targets, Rotation = rotation };
            }

            private AreaRotation UndefinedOrAnyRotation(bool always = false)
            {
                if (always || Chance(30))
                    return (AreaRotation)(Chance(50) ? -1 : _random.Next(4, 100));
                return (AreaRotation)_random.Next(4);
            }

            private Team AnyTeam() => _random.Next(2) == 0 ? Team.Player1 : Team.Player2;

            private static Team Opponent(Team team) => team == Team.Player1 ? Team.Player2 : Team.Player1;

            private int UnitId() => _random.Next(-1, _maxUnitId + 3);

            private int? MaybeUnitId() => Chance(15) ? (int?)null : UnitId();

            private Position Cell()
            {
                Board board = _game.State.Board;
                return new Position(_random.Next(-2, board.Width + 2), _random.Next(-2, board.Height + 2));
            }

            private Position? MaybeCell() => Chance(15) ? (Position?)null : Cell();

            private List<Position> Cells(int count) => Enumerable.Range(0, count).Select(_ => Cell()).ToList();

            private List<PlacementEntry> Placements()
            {
                if (Chance(10))
                    return null;

                return Enumerable.Range(0, _random.Next(0, 5))
                    .Select(_ => Chance(10) ? null : new PlacementEntry { CharacterId = OneOf(_characterIds), Position = MaybeCell() })
                    .ToList();
            }

            private T OneOf<T>(IReadOnlyList<T> items) => items[_random.Next(items.Count)];

            private bool Chance(int percent) => _random.Next(100) < percent;
        }
    }
}
