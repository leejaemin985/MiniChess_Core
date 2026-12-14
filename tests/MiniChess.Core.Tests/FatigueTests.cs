using System;
using System.Linq;
using MiniChess.Core.Actions;
using MiniChess.Core.Combat;
using MiniChess.Core.Common;
using MiniChess.Core.Controller;
using MiniChess.Core.Data;
using MiniChess.Core.Effects;
using MiniChess.Core.Effects.Zones;
using MiniChess.Core.Events;
using MiniChess.Core.Presets;
using MiniChess.Core.Snapshots;
using MiniChess.Core.State;
using MiniChess.Core.Statuses;
using MiniChess.Core.Statuses.Library;
using MiniChess.Core.Summons;
using MiniChess.Core.Tests.Support;
using MiniChess.Core.Turns;
using MiniChess.Protocol;
using Xunit;

namespace MiniChess.Core.Tests
{
    public class FatigueTests
    {
        private static readonly string[] Square = { "###", "#@#", "###" };
        private static readonly string[] Cross = { ".#.", "#@#", ".#." };

        private static TestGame Game(int hp1 = 100, int hp2 = 100) => new TestGame()
            .WithRules(rules => rules.Fatigue = new FatigueRuleData())
            .Place(Team.Player1, 0, 0, TestGame.Stats(hp: hp1))
            .Place(Team.Player2, 6, 6, TestGame.Stats(hp: hp2));

        private static SafeZoneStageData Stage(int fromFatigueRound, int count, string[] shape = null) =>
            new SafeZoneStageData { FromFatigueRound = fromFatigueRound, Count = count, Shape = shape };

        private static EndTurnResult End(GameState state) => new EndTurnAction(state.CurrentTeam).Execute(state);

        private static void AdvanceTo(GameState state, int turn)
        {
            while (state.TurnNumber < turn)
                End(state);
        }

        private static string Describe(IEnumerable<SafeZone> zones) =>
            string.Join(" | ", zones.Select(zone => zone.Center + ":" + string.Join(",", zone.Cells)));

        private static string Describe(IEnumerable<SafeZoneSnapshot> zones) =>
            string.Join(" | ", zones.Select(zone => zone.Center + ":" + string.Join(",", zone.Cells)));

        [Theory]
        [InlineData(Team.Player1)]
        [InlineData(Team.Player2)]
        public void OnlyTheEndingTeam_TakesFatigue_WithIncreasingDamage(Team first)
        {
            var (state, units) = Game().WithRules(rules => rules.Match.FirstTeam = first).Start();
            AdvanceTo(state, 15);
            Assert.All(units, unit => Assert.Equal(100, unit.Stats.CurrentHp));
            Assert.DoesNotContain(state.Events.All.OfType<UnitDamagedEvent>(), e => e.Type == DamageType.Fatigue);

            var hp = new Dictionary<Team, int> { { Team.Player1, 100 }, { Team.Player2, 100 } };
            foreach (int damage in new[] { 1, 1, 2, 2, 3, 3 })
            {
                Team ending = state.CurrentTeam;
                EndTurnResult result = End(state);
                hp[ending] -= damage;
                Assert.All(units, unit => Assert.Equal(hp[unit.Team], unit.Stats.CurrentHp));
                UnitDamagedEvent hit = Assert.Single(result.Events.OfType<UnitDamagedEvent>());
                Assert.Equal(DamageType.Fatigue, hit.Type);
                Assert.Null(hit.SourceId);
                Assert.Equal(damage, hit.RequestedAmount);
                Assert.Equal(ending, state.FindUnit(hit.TargetId).Team);
            }
        }

        [Fact]
        public void NullRule_DisablesFatigue()
        {
            var (state, units) = Game().WithRules(rules => rules.Fatigue = null).WithSafeZones(Stage(1, 2)).Start();
            AdvanceTo(state, 25);
            Assert.All(units, unit => Assert.Equal(100, unit.Stats.CurrentHp));
            Assert.Empty(state.Events.All.OfType<UnitDamagedEvent>());
            Assert.Empty(state.SafeZones);
            Assert.Empty(state.Events.All.OfType<SafeZonesChangedEvent>());
        }

        [Fact]
        public void CustomRule_ChangesStartDamageAndIncrease()
        {
            var (state, units) = Game().WithRules(rules => rules.Fatigue = new FatigueRuleData
            {
                StartRound = 2, InitialDamage = 3, DamageIncreasePerRound = 2,
            }).Start();
            AdvanceTo(state, 3);
            End(state); // 2 라운드 선공 3
            End(state); // 2 라운드 후공 3
            End(state); // 3 라운드 선공 5
            Assert.Equal(92, units[0].Stats.CurrentHp);
            Assert.Equal(97, units[1].Stats.CurrentHp);
        }

        [Fact]
        public void ShieldsAbsorbFatigue_AndGuardDoesNotRedirectIt()
        {
            var (state, units) = Game().Place(Team.Player1, 1, 0).Start();
            AdvanceTo(state, 15);
            DamageSystem.AddShield(state, units[0], "test", 2, units[0]);
            StatusSystem.Apply(state, StatusLibrary.Guard(3), units[0], units[2]);

            EndTurnResult result = End(state);

            Assert.Equal(100, units[0].Stats.CurrentHp);
            Assert.Equal(1, units[0].Stats.Shield);
            Assert.Equal(9, units[2].Stats.CurrentHp);
            Assert.Equal(100, units[1].Stats.CurrentHp);
            var hit = result.Events.OfType<UnitDamagedEvent>().Single(e => e.TargetId == units[0].Id);
            Assert.Equal(1, hit.ShieldAbsorbed);
            Assert.DoesNotContain(result.Events.OfType<UnitDamagedEvent>(), e => e.Type == DamageType.Redirected);
        }

        [Fact]
        public void SealedUnit_IsImmuneThroughItsFinalTurn_ThenTakesFatigue()
        {
            var (state, units) = Game().Start();
            AdvanceTo(state, 13);
            StatusSystem.Apply(state, StatusLibrary.Sealed(), units[0], units[0]); // 자기 턴에 자신 봉인: 자기 다음 턴 종료에 풀린다
            AdvanceTo(state, 15);

            End(state);
            Assert.Equal(100, units[0].Stats.CurrentHp);
            Assert.DoesNotContain(units[0].Statuses, s => s.Definition.Id == StatusLibrary.SealedId);
            End(state); // 상대 턴 종료에는 맞지 않는다
            Assert.Equal(100, units[0].Stats.CurrentHp);
            End(state);
            Assert.Equal(98, units[0].Stats.CurrentHp);
        }

        [Theory]
        [InlineData(Team.Player1, Team.Player2)]
        [InlineData(Team.Player2, Team.Player1)]
        public void EndingTeamEliminatedByFatigue_LosesAtItsOwnTurnEnd(Team first, Team winner)
        {
            var (state, units) = Game(1, 1).WithRules(rules => rules.Match.FirstTeam = first).Start();
            AdvanceTo(state, 15);
            EndTurnResult result = End(state);

            Assert.True(state.IsGameOver);
            Assert.Equal(winner, state.Winner);
            Assert.Single(result.Events.OfType<UnitDamagedEvent>());
            Assert.Equal(1, units.Single(u => u.Team == winner).Stats.CurrentHp);
            Assert.Single(result.Events.OfType<GameEndedEvent>());
            Assert.DoesNotContain(result.Events, e => e is TurnStartedEvent);
        }

        [Fact]
        public void SummonsTakeFatigue_AndOwnerDeathDoesNotEndBatchEarly()
        {
            var (state, units) = Game(2, 2).Start();
            Unit summon = SummonSystem.Summon(state, units[0], TestGame.Stats(hp: 5), new Position(1, 0), Array.Empty<StatusDefinition>());
            AdvanceTo(state, 15);
            End(state); // 8 라운드 선공 1
            Assert.Equal(4, summon.Stats.CurrentHp);
            Assert.Equal(1, units[0].Stats.CurrentHp);
            End(state); // 8 라운드 후공 1
            End(state); // 9 라운드 선공 2: 본체가 죽어 분신도 사라진다
            Assert.False(summon.IsOnBoard);
            Assert.True(state.IsGameOver);
            Assert.Equal(Team.Player2, state.Winner);
            Assert.Equal(0, state.DamageBatchDepth);
        }

        [Fact]
        public void Fork_PredictsFatigueWithoutChangingOriginal()
        {
            var (state, units) = Game().WithSafeZones(Stage(1, 2)).Start();
            AdvanceTo(state, 17);
            state.SafeZones = Array.Empty<SafeZone>();
            GameController fork = new GameController(state).Fork(Team.Player1);
            Assert.True(fork.EndTurn(new EndTurnRequest(fork.State.CurrentTeam)).Success);
            Assert.Equal(units[0].Stats.CurrentHp - 2, fork.State.FindUnit(units[0].Id).Stats.CurrentHp);
            Assert.Equal(17, state.TurnNumber);

            state.SafeZones = new[] { new SafeZone(new Position(0, 0), new[] { new Position(0, 0) }) };
            int hp = units[0].Stats.CurrentHp;
            GameController safeFork = new GameController(state).Fork(Team.Player1);
            Assert.Equal(Describe(state.SafeZones), Describe(safeFork.State.SafeZones));
            Assert.True(safeFork.EndTurn(new EndTurnRequest(safeFork.State.CurrentTeam)).Success);
            Assert.Equal(hp, safeFork.State.FindUnit(units[0].Id).Stats.CurrentHp);
        }

        [Fact]
        public void Fork_CannotSeeTheNextTurnsSafeZones()
        {
            var (state, _) = Game().WithSafeZones(Stage(1, 6)).Start();
            AdvanceTo(state, 17);
            GameController fork = new GameController(state).Fork(Team.Player1);

            Assert.True(fork.EndTurn(new EndTurnRequest(fork.State.CurrentTeam)).Success);
            End(state);

            Assert.Equal(18, fork.State.TurnNumber);
            Assert.Equal(6, fork.State.SafeZones.Count);
            Assert.NotEqual(Describe(state.SafeZones), Describe(fork.State.SafeZones));
        }

        [Theory]
        [InlineData(Team.Player1)]
        [InlineData(Team.Player2)]
        public void SafeZones_AreDrawnEveryFatigueTurn_ForTheTeamWhoseTurnItIs(Team first)
        {
            var (state, _) = Game().WithRules(rules => rules.Match.FirstTeam = first).WithSafeZones(Stage(1, 6)).Start();
            AdvanceTo(state, 14);
            Assert.Empty(state.SafeZones);
            Assert.Empty(state.Events.All.OfType<SafeZonesChangedEvent>());

            string previous = null;
            for (int turn = 15; turn <= 18; turn++)
            {
                EndTurnResult toTurn = End(state);
                Assert.Equal(turn, state.TurnNumber);
                SafeZonesChangedEvent changed = Assert.Single(toTurn.Events.OfType<SafeZonesChangedEvent>());
                Assert.Equal((turn - 1) / 2 + 1, changed.Round);
                Assert.Equal(state.CurrentTeam, changed.Team);
                Assert.Equal(Describe(state.SafeZones), Describe(changed.Zones));

                // 모양이 없으면 중심 한 칸. 중심은 겹치지 않는다.
                Assert.Equal(6, state.SafeZones.Count);
                Assert.Equal(6, state.SafeZones.Select(zone => zone.Center).Distinct().Count());
                Assert.All(state.SafeZones, zone => Assert.Equal(new[] { zone.Center }, zone.Cells));

                Assert.NotEqual(previous, Describe(state.SafeZones));
                previous = Describe(state.SafeZones);
            }
        }

        [Fact]
        public void UnitsInsideASafeZone_AvoidFatigue_OthersOfTheEndingTeamTakeIt()
        {
            var (state, units) = Game().Place(Team.Player1, 1, 0).WithSafeZones(Stage(1, 2)).Start();
            AdvanceTo(state, 15);
            state.SafeZones = new[] { new SafeZone(new Position(0, 0), new[] { new Position(0, 0) }) };

            EndTurnResult result = End(state);

            Assert.Equal(100, units[0].Stats.CurrentHp);
            Assert.Equal(9, units[2].Stats.CurrentHp);
            Assert.Equal(100, units[1].Stats.CurrentHp);
            Assert.Equal(units[2].Id, Assert.Single(result.Events.OfType<UnitDamagedEvent>()).TargetId);
        }

        [Fact]
        public void Stages_ShrinkByCountAndShape_ThenEndWithNoSafeZone()
        {
            var (state, units) = Game().WithSafeZones(Stage(1, 3), Stage(2, 1, Cross), Stage(3, 0)).Start();

            AdvanceTo(state, 15); // 피로도 1 라운드
            Assert.Equal(3, state.SafeZones.Count);
            AdvanceTo(state, 16);
            Assert.Equal(3, state.SafeZones.Count);

            AdvanceTo(state, 17); // 2 라운드
            Assert.InRange(Assert.Single(state.SafeZones).Cells.Count, 3, 5);
            AdvanceTo(state, 18);
            Assert.InRange(Assert.Single(state.SafeZones).Cells.Count, 3, 5);

            EndTurnResult toNone = End(state); // 3 라운드 시작: 안전지대가 사라진다
            Assert.Empty(state.SafeZones);
            Assert.Empty(Assert.Single(toNone.Events.OfType<SafeZonesChangedEvent>()).Zones);

            int hp = units[0].Stats.CurrentHp;
            EndTurnResult toSecondTurn = End(state);
            Assert.Equal(hp - 3, units[0].Stats.CurrentHp);
            Assert.Empty(toSecondTurn.Events.OfType<SafeZonesChangedEvent>()); // 없던 것이 계속 없으면 이벤트를 남기지 않는다
        }

        [Fact]
        public void ZoneCenters_SkipWalls_AndShapeCellsSkipWalls()
        {
            TestGame Line(SafeZoneStageData stage) => new TestGame()
                .WithMap("#...#")
                .WithRules(rules => rules.Fatigue = new FatigueRuleData { StartRound = 1 })
                .WithSafeZones(stage)
                .Place(Team.Player1, 1, 0)
                .Place(Team.Player2, 3, 0);

            // 벽이 아닌 칸은 셋뿐이라(가운데 칸 포함) 다섯 개를 다 만들지 못한다.
            var (single, _) = Line(Stage(1, 5)).Start();
            Assert.Equal(new[] { new Position(1, 0), new Position(2, 0), new Position(3, 0) },
                single.SafeZones.Select(zone => zone.Center).OrderBy(c => c.X).ToArray());

            var (shaped, _) = Line(Stage(1, 2, Square)).Start();
            Assert.Equal(2, shaped.SafeZones.Count);
            Assert.All(shaped.SafeZones, zone => Assert.DoesNotContain(zone.Cells, cell => shaped.Board.GetCell(cell).IsWall));
            Assert.All(shaped.SafeZones, zone => Assert.Contains(new Position(2, 0), zone.Cells)); // 범위는 겹칠 수 있다
        }

        [Fact]
        public void ZonePlacement_IgnoresUnitsAndCellEffects_SoItLeaksNoHiddenInformation()
        {
            var (plain, _) = Game().WithSafeZones(Stage(1, 2)).WithSeed(7).Start();
            var (busy, units) = Game()
                .Place(Team.Player1, 3, 3)
                .Place(Team.Player2, 2, 4)
                .WithSafeZones(Stage(1, 2))
                .WithSeed(7)
                .Start();
            CellEffectSystem.Place(busy, new Position(4, 2), new Obstacle(new FieldZone("test", units[1], 99, busy.TurnNumber), 4));

            AdvanceTo(plain, 15);
            AdvanceTo(busy, 15);

            Assert.Equal(Describe(plain.SafeZones), Describe(busy.SafeZones));
        }

        [Fact]
        public void SafeZoneSeed_MovesOnlyTheZones_AndDrawingZonesLeavesTheRuleRandomUntouched()
        {
            var (a, _) = Game().WithSafeZones(Stage(1, 6)).WithSeed(7).Start();
            var (sameZoneSeed, _) = Game().WithSafeZones(Stage(1, 6)).WithSeed(8).WithSafeZoneSeed(a.SafeZoneSeed).Start();
            var (otherZoneSeed, _) = Game().WithSafeZones(Stage(1, 6)).WithSeed(7).WithSafeZoneSeed(a.SafeZoneSeed + 1).Start();
            var (noZones, _) = Game().WithSeed(7).Start();
            foreach (GameState state in new[] { a, sameZoneSeed, otherZoneSeed, noZones })
                AdvanceTo(state, 18);

            Assert.Equal(Describe(a.SafeZones), Describe(sameZoneSeed.SafeZones));
            Assert.NotEqual(Describe(a.SafeZones), Describe(otherZoneSeed.SafeZones));
            for (int i = 0; i < 5; i++)
            {
                int next = a.Random.Next(1_000_000);
                Assert.Equal(next, otherZoneSeed.Random.Next(1_000_000));
                Assert.Equal(next, noZones.Random.Next(1_000_000));
            }
        }

        [Fact]
        public void Obstacles_TakeFatigueAtTheirTeamsTurnEnd_UnlessInsideASafeZone()
        {
            var (state, units) = Game().WithSafeZones(Stage(1, 2)).Start();
            CellEffectSystem.Place(state, new Position(3, 3), new Obstacle(new FieldZone("test", units[0], 99, state.TurnNumber), 4));
            CellEffectSystem.Place(state, new Position(2, 2), new Obstacle(new FieldZone("test", units[0], 99, state.TurnNumber), 4));
            CellEffectSystem.Place(state, new Position(4, 4), new Obstacle(new FieldZone("test", units[1], 99, state.TurnNumber), 4));
            AdvanceTo(state, 15);
            state.SafeZones = new[] { new SafeZone(new Position(2, 2), new[] { new Position(2, 2) }) };

            End(state); // 선공 턴 종료: 선공이 세운 장애물 중 안전지대 밖만
            Assert.Equal(3, ObstacleDamage.Find(state, new Position(3, 3)).Hp);
            Assert.Equal(4, ObstacleDamage.Find(state, new Position(2, 2)).Hp);
            Assert.Equal(4, ObstacleDamage.Find(state, new Position(4, 4)).Hp);

            End(state); // 후공 턴 종료
            Assert.Equal(3, ObstacleDamage.Find(state, new Position(3, 3)).Hp);
            Assert.Equal(3, ObstacleDamage.Find(state, new Position(4, 4)).Hp);
        }

        [Fact]
        public void MapValidation_RejectsBadSafeZoneStages()
        {
            void Rejects(params SafeZoneStageData[] stages) =>
                Assert.Throws<InvalidOperationException>(() => new MapData { Name = "m", Rows = new[] { "..." }, SafeZoneStages = stages.ToList() }.Validate());

            Rejects(Stage(0, 1));
            Rejects(Stage(2, 1), Stage(2, 1));
            Rejects(Stage(3, 1), Stage(1, 1));
            Rejects(Stage(1, -1));
            Rejects(Stage(1, 1, Array.Empty<string>()));
            Rejects(Stage(1, 1, new[] { "##" }));
            new MapData { Name = "m", Rows = new[] { "..." }, SafeZoneStages = new() { Stage(1, 2), new SafeZoneStageData { FromFatigueRound = 4 } } }.Validate();
        }

        [Fact]
        public void OnlineMessages_RoundTripSafeZonesAndFatigueEvents()
        {
            GameController game = OnlineMatch.Create(42);
            foreach (Team team in new[] { Team.Player1, Team.Player2 })
                Assert.True(game.PlaceUnits(OnlineMatch.RandomPlacement(game, team, new SeededRandomSource((int)team + 42))).Success);

            int firstFatigueTurn = (game.State.Rules.Fatigue.StartRound - 1) * 2 + 1; // 피로도 첫 라운드의 선공 턴
            IReadOnlyList<GameEvent> toFirstFatigueTurn = null;
            while (game.State.TurnNumber < firstFatigueTurn)
            {
                var ended = game.EndTurn(new EndTurnRequest(game.State.CurrentTeam));
                Assert.True(ended.Success);
                toFirstFatigueTurn = ended.Events;
            }

            Assert.NotEmpty(game.State.SafeZones);
            int outside = game.State.GetPlayer(Team.Player1).Units.Count(unit => unit.IsOnBoard && !FatigueSystem.IsSafe(game.State, unit.Position.Value));
            var result = game.EndTurn(new EndTurnRequest(game.State.CurrentTeam));
            var update = new StateUpdateMessage
            {
                Events = toFirstFatigueTurn.Concat(result.Events).Select(ProtocolJson.Wrap).ToList(),
                Snapshot = game.GetSnapshot(Team.Player2),
            };

            var decoded = Assert.IsType<StateUpdateMessage>(ProtocolJson.DecodeServer(ProtocolJson.Encode(update)));
            GameEvent[] events = decoded.Events.Select(ProtocolJson.ReadEvent).ToArray();
            Assert.Equal(outside, events.OfType<UnitDamagedEvent>().Count(e => e.Type == DamageType.Fatigue));
            SafeZonesChangedEvent[] changes = events.OfType<SafeZonesChangedEvent>().ToArray();
            Assert.Equal(new[] { Team.Player1, Team.Player2 }, changes.Select(e => e.Team));
            Assert.Equal(Describe(game.State.SafeZones), Describe(changes[1].Zones));

            GameController view = OnlineMatch.Restore(OnlineMatch.CreateConfig(), decoded.Snapshot);
            Assert.Equal(Describe(game.State.SafeZones), Describe(view.State.SafeZones));
            foreach (Unit unit in game.State.AllUnits().Where(unit => unit.IsAlive))
                Assert.Equal(unit.Stats.CurrentHp, view.State.FindUnit(unit.Id).Stats.CurrentHp);
            Assert.NotEmpty(PrototypeTestPreset.CreateTestMap().SafeZoneStages);
        }
    }
}
