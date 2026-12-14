using MiniChess.Core.Actions;
using MiniChess.Core.Combat;
using MiniChess.Core.Common;
using MiniChess.Core.Data;
using MiniChess.Core.Effects;
using MiniChess.Core.Events;
using MiniChess.Core.State;
using MiniChess.Core.Statuses;
using MiniChess.Core.Tests.Support;
using MiniChess.Core.Tokens;
using MiniChess.Core.Turns;
using Xunit;

namespace MiniChess.Core.Tests
{
    /// <summary>
    /// 턴 시작과 종료의 처리 순서(GAME_DESIGN 2장). 단계마다 효과를 하나씩 두고, 그 효과가 남긴 이벤트의 순서로 확인한다.
    /// </summary>
    public class TurnOrderTests
    {
        private static StatusDefinition Hook(string id, TurnStep step, Action<StatusContext> triggered, StatusTiming decrement = null, int duration = 1)
        {
            return new StatusDefinition(id, duration, StatusStackPolicy.Refresh, decrement,
                new StatusTiming(step, TimingOwner.TargetOwner, includeApplicationTurn: true), new TestStatusBehavior { Triggered = triggered });
        }

        private static void Damage(StatusContext context, DamageType type) =>
            DamageSystem.Apply(context.State, new DamageRequest(null, context.Target, 1, type));

        private static void AssertInOrder(IReadOnlyList<GameEvent> events, params (string Name, Func<GameEvent, bool> Match)[] steps)
        {
            List<GameEvent> list = events.ToList();
            var found = steps.Select(step => (step.Name, Index: list.FindIndex(e => step.Match(e)))).ToList();
            string order = string.Join(", ", found.Select(f => $"{f.Name}@{f.Index}"));

            Assert.True(found.All(f => f.Index >= 0), "빠진 단계: " + order);
            Assert.True(found.Zip(found.Skip(1), (a, b) => a.Index < b.Index).All(ok => ok), "순서가 다름: " + order);
        }

        // 종료: 토큰 소멸 → 회복 → 지속 피해 → 장판 → 피로도 → 지속시간 감소
        [Fact]
        public void TurnEnd_RunsTokenHealDotAreaFatigueThenDurationTick()
        {
            var (state, u) = new TestGame()
                .WithRules(r =>
                {
                    r.Fatigue = new FatigueRuleData { StartRound = 1 };
                    r.Token = new TokenRuleData { StartRound = 1, PeriodRounds = 1, Sequence = new List<TokenKind> { TokenKind.Heal }, HealAmount = 1 };
                })
                .Place(Team.Player1, 0, 0, TestGame.Stats(hp: 20))
                .Place(Team.Player2, 6, 6, TestGame.Stats(hp: 20))
                .Start();
            Unit unit = u[0];
            Position cell = unit.Position.Value;
            DamageSystem.Apply(state, new DamageRequest(null, unit, 5, DamageType.Direct));

            CellEffectSystem.Place(state, cell, new TestTurnCellEffect
            {
                Layer = CellEffectLayer.Trap,
                Step = TurnStep.EndHeal,
                OnStep = c => DamageSystem.Heal(c.State, null, c.Cell.Occupant, 1),
            });
            CellEffectSystem.Place(state, cell, new TestTurnCellEffect
            {
                Step = TurnStep.EndAreaEffects,
                OnStep = c => DamageSystem.Apply(c.State, new DamageRequest(null, c.Cell.Occupant, 1, DamageType.Area)),
            });
            var tick = new StatusTiming(TurnStep.EndDurationTick, TimingOwner.TargetOwner, includeApplicationTurn: true);
            StatusSystem.Apply(state, Hook("dot", TurnStep.EndDamageOverTime, c => Damage(c, DamageType.DoT), tick), unit, u[1]);

            IReadOnlyList<GameEvent> events = new EndTurnAction(Team.Player1).Execute(state).Events;

            AssertInOrder(events,
                ("토큰 소멸", e => e is TokenExpiredEvent),
                ("회복", e => e is UnitHealedEvent),
                ("지속 피해", e => e is UnitDamagedEvent d && d.Type == DamageType.DoT),
                ("장판", e => e is UnitDamagedEvent d && d.Type == DamageType.Area),
                ("피로도", e => e is UnitDamagedEvent d && d.Type == DamageType.Fatigue),
                ("지속시간 감소", e => e is StatusRemovedEvent),
                ("턴 종료", e => e is TurnEndedEvent));
        }

        // 시작: AP 회복 → 긍정 효과 → 제한 확인 → 예약 효과 → 안전지대(라운드 첫 턴) → 토큰 생성 → 점령 판정
        [Fact]
        public void TurnStart_RecoversAp_ThenRunsPositiveRestrictionScheduled_ThenSafeZonesTokenCapture()
        {
            var (state, u) = new TestGame()
                .WithMap(".......", ".......", ".......", "...C...", ".......", ".......", ".......")
                .WithRules(r =>
                {
                    r.Token = new TokenRuleData { StartRound = 1, PeriodRounds = 1, Sequence = new List<TokenKind> { TokenKind.Heal }, HealAmount = 1 };
                    r.Fatigue = new FatigueRuleData { StartRound = 1 };
                })
                .WithSafeZones(new SafeZoneStageData { FromFatigueRound = 1, PairCount = 1, Shape = new[] { "@" } })
                .Place(Team.Player1, 3, 3, TestGame.Stats(hp: 20))
                .Place(Team.Player2, 6, 6, TestGame.Stats(hp: 20))
                .Start();
            Unit unit = u[0];
            ApPool ap = state.GetPlayer(Team.Player1).Ap;
            int apBefore = ap.Current;
            int apAtPositive = -1;
            DamageSystem.Apply(state, new DamageRequest(null, unit, 5, DamageType.Direct));

            StatusSystem.Apply(state, Hook("positive", TurnStep.StartPositiveEffects, c =>
            {
                apAtPositive = ap.Current;
                DamageSystem.Heal(c.State, null, c.Target, 1);
            }), unit, u[1]);
            StatusSystem.Apply(state, Hook("restriction", TurnStep.StartRestrictionCheck, c => Damage(c, DamageType.Direct)), unit, u[1]);
            StatusSystem.Apply(state, Hook("scheduled", TurnStep.StartScheduledEffects, c => Damage(c, DamageType.Area)), unit, u[1]);
            new EndTurnAction(Team.Player1).Execute(state);

            IReadOnlyList<GameEvent> events = new EndTurnAction(Team.Player2).Execute(state).Events;
            List<GameEvent> player1Start = events.SkipWhile(e => !(e is TurnStartedEvent started && started.Team == Team.Player1)).ToList();

            Assert.Equal(Math.Min(ap.Max, apBefore + state.Rules.Ap.TurnRecoveryAp), apAtPositive);
            AssertInOrder(player1Start,
                ("턴 시작", e => e is TurnStartedEvent),
                ("긍정 효과", e => e is UnitHealedEvent),
                ("제한 확인", e => e is UnitDamagedEvent d && d.Type == DamageType.Direct),
                ("예약 효과", e => e is UnitDamagedEvent d && d.Type == DamageType.Area),
                ("안전지대", e => e is SafeZonesChangedEvent),
                ("토큰 생성", e => e is TokenSpawnedEvent),
                ("점령 판정", e => e is CaptureProgressChangedEvent));
        }

        // 같은 단계 안: 상태 → 칸 효과. 상태는 유닛 Id 순, 같은 유닛은 건 순서. 칸 효과는 칸 (y, x) 순, 같은 칸은 레이어 순.
        [Fact]
        public void WithinAStep_StatusesByUnitThenAppliedOrder_ThenCellsByRowColumnThenLayer()
        {
            var (state, u) = new TestGame()
                .Place(Team.Player1, 1, 0)
                .Place(Team.Player1, 0, 1)
                .Place(Team.Player2, 6, 6)
                .Start();
            Unit first = u[0], second = u[1];
            Assert.True(first.Id < second.Id);
            var log = new List<string>();

            StatusSystem.Apply(state, Hook("b1", TurnStep.EndDamageOverTime, _ => log.Add("상태 b1")), second, u[2]);
            StatusSystem.Apply(state, Hook("a1", TurnStep.EndDamageOverTime, _ => log.Add("상태 a1")), first, u[2]);
            StatusSystem.Apply(state, Hook("a2", TurnStep.EndDamageOverTime, _ => log.Add("상태 a2")), first, u[2]);

            void Cell(Position at, CellEffectLayer layer) => CellEffectSystem.Place(state, at, new TestTurnCellEffect
            {
                Layer = layer,
                Step = TurnStep.EndDamageOverTime,
                OnStep = _ => log.Add($"칸 {at} {layer}"),
            });
            Cell(second.Position.Value, CellEffectLayer.Trap);
            Cell(first.Position.Value, CellEffectLayer.AreaEffect);
            Cell(first.Position.Value, CellEffectLayer.Trap);

            new EndTurnAction(Team.Player1).Execute(state);

            Assert.Equal(new[]
            {
                "상태 a1", "상태 a2", "상태 b1",
                $"칸 {first.Position.Value} {CellEffectLayer.Trap}",
                $"칸 {first.Position.Value} {CellEffectLayer.AreaEffect}",
                $"칸 {second.Position.Value} {CellEffectLayer.Trap}",
            }, log);
        }

        // 같은 단계에서 발동과 횟수 감소가 겹치면 발동한 뒤 줄인다
        [Fact]
        public void TriggerAndDurationTickInSameStep_TriggersBeforeCountingDown()
        {
            var (state, u) = new TestGame().Place(Team.Player1, 0, 0, TestGame.Stats(hp: 20)).Place(Team.Player2, 6, 6).Start();
            var tick = new StatusTiming(TurnStep.EndDurationTick, TimingOwner.TargetOwner, includeApplicationTurn: true);
            StatusSystem.Apply(state, Hook("last", TurnStep.EndDurationTick, c => Damage(c, DamageType.DoT), tick), u[0], u[1]);

            IReadOnlyList<GameEvent> events = new EndTurnAction(Team.Player1).Execute(state).Events;

            AssertInOrder(events,
                ("발동", e => e is UnitDamagedEvent d && d.Type == DamageType.DoT),
                ("제거", e => e is StatusRemovedEvent));
        }
    }
}
