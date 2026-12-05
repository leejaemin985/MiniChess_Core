using System.Collections.Generic;
using System.Linq;
using MiniChess.Core.Actions;
using MiniChess.Core.Capture;
using MiniChess.Core.Characters;
using MiniChess.Core.Characters.Pieces;
using MiniChess.Core.Combat;
using MiniChess.Core.Common;
using MiniChess.Core.Data;
using MiniChess.Core.Effects;
using MiniChess.Core.Effects.Zones;
using MiniChess.Core.Events;
using MiniChess.Core.Movement;
using MiniChess.Core.Presets;
using MiniChess.Core.Skills;
using MiniChess.Core.Skills.Areas;
using MiniChess.Core.State;
using MiniChess.Core.Statuses.Library;
using MiniChess.Core.Tests.Support;
using Xunit;

namespace MiniChess.Core.Tests
{
    public partial class CharacterSkillTests
    {
        #region Sculptor

        private static UnitBaseStats Sculptor() =>
            TestGame.Stats("sculptor", skills: new[] { SculptorPiece.SealId, SculptorPiece.CorrectionId });

        private static void Seal(GameState state, Unit target, Unit source) =>
            Statuses.StatusSystem.Apply(state, StatusLibrary.Sealed(), target, source);

        private static UseSkillAction Correction(Unit caster, Position target, Position direction) =>
            new UseSkillAction(caster, SculptorPiece.CorrectionId, new[] { target, direction });

        // 봉인 중 이동/기본 공격/스킬 불가, 아군·적 모두 대상으로 지정 불가
        [Fact]
        public void Seal_BlocksActions_AndMakesUntargetable()
        {
            var (state, u) = Game()
                .WithRules(r => { r.Ap.MaxAp = 12; r.Ap.StartAp = 12; })
                .Place(Team.Player1, 3, 3, Sculptor())
                .Place(Team.Player1, 2, 4, Sculptor())
                .Place(Team.Player2, 3, 4, Sculptor())
                .Start();

            Use(state, u[0], SculptorPiece.SealId, 3, 4);

            Assert.NotNull(u[2].FindStatus(StatusLibrary.SealedId));
            Assert.Equal(AttackFailReason.InvalidTarget, new AttackAction(u[1], u[2]).Validate(state));
            Assert.Equal(SkillFailReason.InvalidTarget, Check(state, u[1], SculptorPiece.SealId, 3, 4));
            Assert.Equal(SkillFailReason.InvalidTarget, Correction(u[1], new Position(3, 4), new Position(4, 4)).Validate(state));

            EndTurn(state);

            Assert.Equal(MoveFailReason.Sealed, new MoveAction(u[2], new Position(3, 5)).Validate(state));
            Assert.Equal(AttackFailReason.BlockedByStatus, new AttackAction(u[2], u[0]).Validate(state));
            Assert.Equal(SkillFailReason.BlockedByStatus, Check(state, u[2], SculptorPiece.SealId, 3, 3));
        }

        // 장판/지속 피해를 포함한 모든 피해 무효. 회복도 받지 않는다
        [Fact]
        public void Seal_BlocksAllDamageAndHealing()
        {
            var (state, u) = Game()
                .Place(Team.Player1, 3, 3, Sculptor())
                .Place(Team.Player2, 3, 4, TestGame.Stats(hp: 10))
                .Start();
            DamageSystem.Apply(state, new DamageRequest(u[0], u[1], 3, DamageType.Direct));
            Statuses.StatusSystem.Apply(state, StatusLibrary.Burn(damagePerTrigger: 2, triggers: 2), u[1], u[0]);
            Seal(state, u[1], u[0]);

            DamageSystem.Apply(state, new DamageRequest(u[0], u[1], 5, DamageType.Direct));
            DamageSystem.Heal(state, u[0], u[1], 3);
            EndTurn(state);
            EndTurn(state); // 대상(P2) 턴 종료: 화상 발동은 무효
            EndTurn(state); // 건 쪽(P1) 턴 종료: 봉인 해제

            Assert.Equal(7, u[1].Stats.CurrentHp);
            Assert.Null(u[1].FindStatus(StatusLibrary.SealedId));
            Assert.NotNull(u[1].FindStatus(StatusLibrary.BurnId)); // 다른 상태의 지속시간은 정상 감소
        }

        // 건 쪽 팀의 다음 턴 종료에 해제. 적이든 자신/아군이든 상대 턴을 지나 건 쪽의 다음 턴 끝까지 유지된다.
        // 그래서 적을 봉인하면 다음 내 턴에는 다시 봉인할 수 없고(대상 지정 불가), 적은 그다음 자기 턴에 행동한다
        [Fact]
        public void Seal_ReleasesAtEndOfCastersNextTurn_ForAnyTarget()
        {
            var (state, u) = Game()
                .WithRules(r => { r.Ap.MaxAp = 12; r.Ap.StartAp = 12; })
                .Place(Team.Player1, 3, 3, Sculptor())
                .Place(Team.Player1, 0, 0, Sculptor())
                .Place(Team.Player2, 3, 4)
                .Start();
            Use(state, u[0], SculptorPiece.SealId, 3, 4);
            Use(state, u[1], SculptorPiece.SealId, 0, 0);

            EndTurn(state); // P1 종료: 건 턴은 세지 않는다
            EndTurn(state); // P2 종료: 봉인된 적은 행동하지 못하고 턴을 넘겼다
            Assert.NotNull(u[2].FindStatus(StatusLibrary.SealedId));
            Assert.NotNull(u[1].FindStatus(StatusLibrary.SealedId));
            Assert.Equal(SkillFailReason.InvalidTarget, Check(state, u[0], SculptorPiece.SealId, 3, 4));

            EndTurn(state); // P1 종료: 둘 다 풀린다
            Assert.Null(u[2].FindStatus(StatusLibrary.SealedId));
            Assert.Null(u[1].FindStatus(StatusLibrary.SealedId));
            Assert.Equal(MoveFailReason.None, new MoveAction(u[2], new Position(3, 5)).Validate(state));
        }

        // 봉인된 호위자는 호위하지 못한다(피해는 원래 대상이 받음)
        [Fact]
        public void Seal_SealedGuardianDoesNotGuard()
        {
            var (state, u) = Game()
                .Place(Team.Player1, 3, 3, TestGame.Stats(hp: 10))
                .Place(Team.Player1, 3, 2, TestGame.Stats(hp: 10))
                .Place(Team.Player2, 3, 4, TestGame.Stats(attack: 3))
                .Start();
            Statuses.StatusSystem.Apply(state, StatusLibrary.Guard(maxDistance: 2), u[0], u[1]);
            Seal(state, u[1], u[2]);

            DamageSystem.Apply(state, new DamageRequest(u[2], u[0], 3, DamageType.Direct));

            Assert.Equal(7, u[0].Stats.CurrentHp);
            Assert.Equal(10, u[1].Stats.CurrentHp);
        }

        // 점령 칸 위에서 봉인되면 점령하지 않은 것으로 보고 진행도가 0 이 된다
        [Fact]
        public void Seal_OnCaptureTile_ResetsCaptureProgress()
        {
            var (state, u) = Game()
                .WithMap(".......", ".......", ".......", "...C...", ".......", ".......", ".......")
                .Place(Team.Player1, 3, 0, Sculptor())
                .Place(Team.Player2, 3, 3)
                .Start();
            EndTurn(state);
            Assert.Equal(1, state.Capture.GetProgress(Team.Player2));
            EndTurn(state);

            Use(state, u[0], SculptorPiece.SealId, 3, 3);
            EndTurn(state);

            Assert.Equal(0, state.Capture.GetProgress(Team.Player2));
            Assert.True(state.Capture.IsActive);
        }

        // 봉인된 점령자의 진행도는 그 팀의 다음 턴 시작에 0 이 된다. 그 전에 다른 유닛이 움직여도 바뀌지 않는다
        [Fact]
        public void Seal_OnCaptureTile_ResetsProgressAtThatTeamsNextTurnStart_NotEarlier()
        {
            var (state, u) = Game()
                .WithMap(".......", ".......", ".......", "...C...", ".......", ".......", ".......")
                .Place(Team.Player1, 3, 0, Sculptor())
                .Place(Team.Player2, 3, 3)
                .Place(Team.Player1, 0, 0)
                .Start();
            EndTurn(state);
            Assert.Equal(1, state.Capture.GetProgress(Team.Player2));
            EndTurn(state);

            Use(state, u[0], SculptorPiece.SealId, 3, 3);
            new MoveAction(u[2], new Position(0, 1)).Execute(state);
            Assert.Equal(1, state.Capture.GetProgress(Team.Player2));

            EndTurn(state);
            Assert.Equal(0, state.Capture.GetProgress(Team.Player2));
        }

        // 상하좌우로 2칸 안의 칸을 골라 그 칸까지(1칸 또는 2칸) 강제 이동. 결과 예측 지원
        [Theory]
        [InlineData(4, 5)] // 1칸
        [InlineData(5, 5)] // 2칸
        public void Correction_PushesEnemyToChosenCell_OneOrTwoCells_WithPreview(int x, int y)
        {
            var (state, u) = Game()
                .Place(Team.Player1, 3, 3, Sculptor())
                .Place(Team.Player2, 3, 5, TestGame.Stats(hp: 10))
                .Start();
            Position target = new Position(3, 5), chosen = new Position(x, y);

            // 위 1칸(보드 끝), 오른쪽/아래/왼쪽 각 2칸
            Assert.Equal(7, SkillQueries.GetValidTargets(state, u[0], SculptorPiece.CorrectionId, new[] { target }).Count);
            Assert.Equal(chosen, SkillQueries.PredictPush(state, u[0], SculptorPiece.CorrectionId, new[] { target, chosen }));

            SkillResult result = Correction(u[0], target, chosen).Execute(state);

            Assert.Equal(chosen, u[1].Position);
            Assert.Equal(8, u[1].Stats.CurrentHp);
            Assert.All(result.Events.OfType<UnitMovedEvent>(), moved => Assert.Equal(MoveKind.Knockback, moved.Kind));
        }

        // 2칸을 골라도 도중에 막히면 그 앞에서 멈춘다
        [Fact]
        public void Correction_TwoCells_StopsBeforeBlocker()
        {
            var (state, u) = Game()
                .WithMap(".......", ".....#.", ".......", ".......", ".......", ".......", ".......")
                .Place(Team.Player1, 3, 3, Sculptor())
                .Place(Team.Player2, 3, 5, TestGame.Stats(hp: 10))
                .Start();
            Position target = new Position(3, 5), wall = new Position(5, 5), stop = new Position(4, 5);

            Assert.Equal(stop, SkillQueries.PredictPush(state, u[0], SculptorPiece.CorrectionId, new[] { target, wall }));
            Correction(u[0], target, wall).Execute(state);

            Assert.Equal(stop, u[1].Position);
        }

        // 막힌 방향도 고를 수 있다(밀기 시도). 밀리지 않고 피해만, 다른 방향으로 바꾸지 않음
        [Fact]
        public void Correction_TowardBlockedCell_OnlyDamages()
        {
            var (state, u) = Game()
                .WithMap(".......", "..#....", ".......", ".......", ".......", ".......", ".......")
                .Place(Team.Player1, 3, 3, Sculptor())
                .Place(Team.Player2, 3, 5, TestGame.Stats(hp: 10))
                .Start();
            Position target = new Position(3, 5), wall = new Position(2, 5);
            int apBefore = state.GetPlayer(Team.Player1).Ap.Current;

            Assert.Equal(target, SkillQueries.PredictPush(state, u[0], SculptorPiece.CorrectionId, new[] { target, wall }));
            SkillResult result = Correction(u[0], target, wall).Execute(state);

            Assert.Equal(target, u[1].Position);
            Assert.Equal(8, u[1].Stats.CurrentHp);
            Assert.Empty(result.Events.OfType<UnitMovedEvent>());
            Assert.True(state.GetPlayer(Team.Player1).Ap.Current < apBefore);
        }

        // 봉인된 유닛은 외부 이동도 받지 않고, 범위 효과(독가스의 중독)에서 빠지며, 칸은 계속 차지해 이동을 막는다. 아군에게도 걸 수 있다
        [Fact]
        public void Sealed_IgnoresExternalMovesAndAreaEffects_ButStillBlocksMovement()
        {
            var (state, u) = Game()
                .WithRules(r => { r.Ap.MaxAp = 12; r.Ap.StartAp = 12; })
                .Place(Team.Player1, 0, 0, With(ChemistPiece.PoisonGasId))
                .Place(Team.Player1, 2, 0, Sculptor())
                .Place(Team.Player2, 2, 2)
                .Place(Team.Player1, 4, 0)
                .Start();
            Assert.Equal(SkillFailReason.None, Check(state, u[1], SculptorPiece.SealId, 4, 0)); // 아군
            Seal(state, u[2], u[1]);

            Use(state, u[0], ChemistPiece.PoisonGasId, 2, 2); // (2..3, 2..3)

            Assert.Null(u[2].FindStatus(StatusLibrary.PoisonId));
            Assert.Null(Knockback.PushToward(state, u[2], u[1], (0, 1), 1));
            Assert.Equal(new Position(2, 2), u[2].Position);
            Assert.Equal(MoveFailReason.PathBlocked, new MoveAction(u[1], new Position(2, 3)).Validate(state));
        }

        // 봉인 중에는 예약 포격 피해도 받지 않는다(자기 턴에 아군을 봉인하면 상대 포격이 떨어지는 다음 상대 턴 시작까지 이어진다)
        [Fact]
        public void Sealed_TakesNoStrikeDamage()
        {
            var (state, u) = Game()
                .Place(Team.Player1, 3, 0, Mortar())
                .Place(Team.Player2, 3, 4, TestGame.Stats(hp: 20))
                .Place(Team.Player2, 6, 6)
                .Start();
            Use(state, u[0], MortarPiece.BombardId, 3, 4);
            EndTurn(state);
            Seal(state, u[1], u[2]);

            EndTurn(state); // P1 턴 시작: 착탄

            Assert.Contains(state.Events.All, e => e is StrikeLandedEvent);
            Assert.Equal(20, u[1].Stats.CurrentHp);
        }

        // 봉인된 유닛이 이미 쏜 포격은 그대로 떨어진다. 다른 상태의 지속시간은 그대로 줄어든다
        [Fact]
        public void Sealed_UnitsStrikeStillLands_AndOtherStatusesCountDown()
        {
            var (state, u) = Game()
                .Place(Team.Player1, 3, 0, Mortar())
                .Place(Team.Player2, 3, 4, TestGame.Stats(hp: 20))
                .Start();
            Use(state, u[0], MortarPiece.BombardId, 3, 4);
            Seal(state, u[0], u[0]); // 내 턴에 아군(자신) 봉인: 내 다음 턴 종료에 풀린다
            Statuses.StatusSystem.Apply(state, StatusLibrary.Burn(1, 2), u[0], u[1]);

            EndTurn(state);
            EndTurn(state); // P1 턴 시작: 봉인 중인 박격포의 포격이 떨어진다
            Assert.Equal(20 - 5, u[1].Stats.CurrentHp);
            Assert.NotNull(u[0].FindStatus(StatusLibrary.SealedId));

            EndTurn(state); // P1 턴 종료: 화상 2 → 1, 봉인 해제
            Assert.Equal(1, u[0].FindStatus(StatusLibrary.BurnId).Remaining);
            Assert.Null(u[0].FindStatus(StatusLibrary.SealedId));
        }

        // 밀리며 지나는 칸의 덫이 발동한다. 유닛 쪽 방향을 고르면 밀리지 않고 피해만 들어간다
        [Fact]
        public void Correction_TriggersTrapOnTheWay_AndTowardUnitOnlyDamages()
        {
            var (state, u) = Game()
                .WithRules(r => { r.Ap.MaxAp = 12; r.Ap.StartAp = 12; })
                .Place(Team.Player1, 3, 3, Sculptor())
                .Place(Team.Player2, 3, 5)
                .Place(Team.Player1, 0, 0, Sculptor())
                .Place(Team.Player2, 1, 1)
                .Place(Team.Player2, 2, 1)
                .Start();
            var zone = new FieldZone(ChemistPiece.RootTrapId, u[0], 99, state.TurnNumber);
            CellEffectSystem.Place(state, new Position(4, 5), new RootTrap(zone, 2, StatusLibrary.Root(1, false), singleUse: true));

            Correction(u[0], new Position(3, 5), new Position(5, 5)).Execute(state);
            Correction(u[2], new Position(1, 1), new Position(2, 1)).Execute(state);

            Assert.Equal(new Position(4, 5), u[1].Position);
            Assert.Equal(10 - 2 - 2, u[1].Stats.CurrentHp);
            Assert.NotNull(u[1].FindStatus(StatusLibrary.RootId));
            Assert.Equal(new Position(1, 1), u[3].Position);
            Assert.Equal(8, u[3].Stats.CurrentHp);
        }

        #endregion
    }
}
