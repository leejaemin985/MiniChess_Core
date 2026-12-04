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
        #region Guard

        private static readonly Statuses.StatusDefinition GuardStatus = StatusLibrary.Guard(maxDistance: 2);

        private static void Hit(GameState state, Unit target, int amount, DamageType type = DamageType.Direct) =>
            DamageSystem.Apply(state, new DamageRequest(null, target, amount, type));

        // 비율 분담 없이 대상이 받을 직접 피해를 호위자가 전부 대신 받는다. 호위자는 프리셋 감소량(1)만큼 덜 받는다
        [Fact]
        public void Guard_GuardianTakesAllDirectDamageInsteadOfAlly()
        {
            var (state, u) = Game()
                .Place(Team.Player1, 0, 0, With(ChainGuardPiece.GuardId))
                .Place(Team.Player1, 1, 1)
                .Place(Team.Player2, 2, 2)
                .Start();

            Use(state, u[0], ChainGuardPiece.GuardId, 1, 1);
            EndTurn(state);
            new AttackAction(u[2], u[1]).Execute(state);

            Assert.Equal(10, u[1].Stats.CurrentHp);
            Assert.Equal(8, u[0].Stats.CurrentHp); // 공격 3 - 감소 1
            Assert.Contains(state.Events.Since(0), e => e is UnitDamagedEvent d && d.TargetId == u[0].Id && d.Type == DamageType.Redirected);
        }

        // 호위자는 대신 받는 피해를 감소량만큼 덜 받고, 0 까지 줄어든다(보호 대상은 그대로 0)
        [Theory]
        [InlineData(3, 1, 2)]
        [InlineData(1, 1, 0)]
        [InlineData(1, 2, 0)]
        public void Guard_GuardianTakesReducedDamage_DownToZero(int amount, int reduction, int expectedTaken)
        {
            var (state, u) = Game()
                .Place(Team.Player1, 0, 0)
                .Place(Team.Player1, 1, 0)
                .Place(Team.Player2, 6, 6)
                .Start();
            Statuses.StatusSystem.Apply(state, StatusLibrary.Guard(maxDistance: 2, damageReduction: reduction), u[1], u[0]);

            Hit(state, u[1], amount);

            Assert.Equal(10, u[1].Stats.CurrentHp);
            Assert.Equal(10 - expectedTaken, u[0].Stats.CurrentHp);
            var redirected = Assert.Single(state.Events.All.OfType<UnitDamagedEvent>(), d => d.Type == DamageType.Redirected);
            Assert.Equal(u[0].Id, redirected.TargetId);
            Assert.Equal(expectedTaken, redirected.AppliedAmount);
        }

        [Fact]
        public void Guard_CannotTargetSelfOrEnemy()
        {
            var (state, u) = Game()
                .Place(Team.Player1, 0, 0, With(ChainGuardPiece.GuardId))
                .Place(Team.Player2, 1, 1)
                .Start();

            Assert.Equal(SkillFailReason.InvalidTarget, Check(state, u[0], ChainGuardPiece.GuardId, 0, 0));
            Assert.Equal(SkillFailReason.InvalidTarget, Check(state, u[0], ChainGuardPiece.GuardId, 1, 1));
        }

        [Fact]
        public void Guard_OnlyRedirectsWhileWithinMaxDistanceAtHitTime()
        {
            var (state, u) = Game()
                .Place(Team.Player1, 0, 0)
                .Place(Team.Player1, 2, 0)
                .Place(Team.Player2, 6, 6)
                .Start();
            Statuses.StatusSystem.Apply(state, GuardStatus, u[1], u[0]);

            new MoveAction(u[1], new Position(3, 0)).Execute(state); // 거리 3
            Hit(state, u[1], 2);
            Assert.Equal(8, u[1].Stats.CurrentHp);

            new MoveAction(u[1], new Position(2, 0)).Execute(state); // 다시 거리 2
            Hit(state, u[1], 2);
            Assert.Equal(8, u[1].Stats.CurrentHp);
            Assert.Equal(8, u[0].Stats.CurrentHp);
        }

        [Theory]
        [InlineData(DamageType.DoT)]
        [InlineData(DamageType.Area)]
        [InlineData(DamageType.MarkBonus)]
        public void Guard_DoesNotRedirectNonDirectDamage(DamageType type)
        {
            var (state, u) = Game()
                .Place(Team.Player1, 0, 0)
                .Place(Team.Player1, 1, 0)
                .Place(Team.Player2, 6, 6)
                .Start();
            Statuses.StatusSystem.Apply(state, GuardStatus, u[1], u[0]);

            Hit(state, u[1], 2, type);

            Assert.Equal(8, u[1].Stats.CurrentHp);
            Assert.Equal(10, u[0].Stats.CurrentHp);
        }

        // 호위가 보호막보다 먼저 처리된다: 넘어간 피해는 호위자의 보호막이 흡수하고, 보호 대상의 보호막은 그대로이며 피해 0 의 피격이 남는다
        [Fact]
        public void Guard_RedirectedDamage_IsAbsorbedByGuardiansShield_TargetKeepsItsShield()
        {
            var (state, u) = Game()
                .Place(Team.Player1, 0, 0)
                .Place(Team.Player1, 1, 0)
                .Place(Team.Player2, 6, 6)
                .Start();
            Statuses.StatusSystem.Apply(state, GuardStatus, u[1], u[0]);
            DamageSystem.AddShield(state, u[0], "GUARDIAN", 5, source: null);
            DamageSystem.AddShield(state, u[1], "TARGET", 5, source: null);

            Hit(state, u[1], 3);

            Assert.Equal(5, u[1].Stats.Shield);
            Assert.Equal(10, u[1].Stats.CurrentHp);
            Assert.Equal(2, u[0].Stats.Shield); // GuardStatus 는 감소량 0
            Assert.Equal(10, u[0].Stats.CurrentHp);
            Assert.Contains(state.Events.All, e => e is UnitDamagedEvent d && d.TargetId == u[1].Id && d.Type == DamageType.Direct && d.AppliedAmount == 0);
        }

        [Fact]
        public void Guard_LastsThroughEnemyTurn_AndEndsAtGuardiansNextTurnStart()
        {
            var (state, u) = Game()
                .Place(Team.Player1, 0, 0, With(ChainGuardPiece.GuardId))
                .Place(Team.Player1, 1, 1)
                .Place(Team.Player2, 6, 6)
                .Start();

            Use(state, u[0], ChainGuardPiece.GuardId, 1, 1);
            EndTurn(state); // P2 턴: 유지
            Assert.NotNull(u[1].FindStatus(StatusLibrary.GuardId));

            EndTurn(state); // P1 턴 시작: 해제
            Assert.Null(u[1].FindStatus(StatusLibrary.GuardId));
            Assert.Empty(state.DamageInterceptors);
        }

        [Fact]
        public void Guard_EndsImmediatelyWhenGuardianDies()
        {
            var (state, u) = Game()
                .Place(Team.Player1, 0, 0, TestGame.Stats(hp: 2))
                .Place(Team.Player1, 1, 0)
                .Place(Team.Player1, 6, 0)
                .Place(Team.Player2, 6, 6)
                .Start();
            Statuses.StatusSystem.Apply(state, GuardStatus, u[1], u[0]);

            Hit(state, u[1], 5); // 호위자가 대신 받고 사망

            Assert.False(u[0].IsAlive);
            Assert.Equal(10, u[1].Stats.CurrentHp);
            Assert.Null(u[1].FindStatus(StatusLibrary.GuardId));
            Assert.Empty(state.DamageInterceptors);

            Hit(state, u[1], 2);
            Assert.Equal(8, u[1].Stats.CurrentHp);
        }

        // 호위자당 1명, 대상당 1명
        [Fact]
        public void Guard_OneTargetPerGuardian_AndOneGuardianPerTarget()
        {
            var (state, u) = Game()
                .Place(Team.Player1, 0, 0)
                .Place(Team.Player1, 1, 0)
                .Place(Team.Player1, 2, 0)
                .Place(Team.Player2, 6, 6)
                .Start();

            Statuses.StatusSystem.Apply(state, GuardStatus, u[1], u[0]);
            Statuses.StatusSystem.Apply(state, GuardStatus, u[2], u[0]); // 같은 호위자가 다른 대상에게
            Assert.Null(u[1].FindStatus(StatusLibrary.GuardId));
            Assert.Single(state.DamageInterceptors);

            Statuses.StatusSystem.Apply(state, GuardStatus, u[2], u[1]); // 다른 호위자가 같은 대상에게
            Assert.Same(u[1], u[2].FindStatus(StatusLibrary.GuardId).Source);
            Assert.Single(state.DamageInterceptors);
        }

        // 전가된 피해는 다시 다른 호위에 전가하지 않는다
        [Fact]
        public void Guard_RedirectedDamageIsNotRedirectedAgain()
        {
            var (state, u) = Game()
                .Place(Team.Player1, 0, 0)
                .Place(Team.Player1, 1, 0)
                .Place(Team.Player1, 2, 0)
                .Place(Team.Player2, 6, 6)
                .Start();
            Statuses.StatusSystem.Apply(state, GuardStatus, u[1], u[0]); // u0 가 u1 호위
            Statuses.StatusSystem.Apply(state, GuardStatus, u[0], u[2]); // u2 가 u0 호위

            Hit(state, u[1], 3);

            Assert.Equal(10, u[1].Stats.CurrentHp);
            Assert.Equal(7, u[0].Stats.CurrentHp);
            Assert.Equal(10, u[2].Stats.CurrentHp);
        }

        #endregion

        #region Chain bind

        [Fact]
        public void ChainBind_RootsTargetForItsNextTurn_ButAllowsAttack()
        {
            var (state, u) = Game()
                .Place(Team.Player1, 0, 0, With(ChainGuardPiece.ChainBindId))
                .Place(Team.Player2, 1, 1, TestGame.Stats(hp: 20))
                .Start();

            Use(state, u[0], ChainGuardPiece.ChainBindId, 1, 1);
            Assert.Equal(20, u[1].Stats.CurrentHp); // 피해 없음
            EndTurn(state);

            Assert.Equal(MoveFailReason.Rooted, new MoveAction(u[1], new Position(1, 2)).Validate(state));
            Assert.Equal(AttackFailReason.None, new AttackAction(u[1], u[0]).Validate(state));

            EndTurn(state);
            EndTurn(state);
            Assert.Equal(MoveFailReason.None, new MoveAction(u[1], new Position(1, 2)).Validate(state));
        }

        #endregion
    }
}
