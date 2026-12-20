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
        #region Mortar - Bombard

        private static UnitBaseStats Mortar() =>
            TestGame.Stats("mortar", skills: new[] { MortarPiece.BombardId, MortarPiece.ShockShellId, MortarPiece.UninstallId });

        /// <summary>박격포를 설치 중으로 만든다(보호막 없이 값만).</summary>
        private static void InstallMortar(Unit mortar) => mortar.IsInstalled = true;

        // 해체 상태에서 포격하면 설치 + 보호막, 다음 내 턴 시작에 착탄
        [Fact]
        public void Bombard_WhenNotInstalled_InstallsWithShield_AndLandsAtNextTurnStart()
        {
            var (state, u) = Game()
                .Place(Team.Player1, 0, 0, Mortar())
                .Place(Team.Player2, 3, 3)
                .Place(Team.Player2, 3, 4) // 범위 안 (십자 위)
                .Place(Team.Player2, 4, 4) // 범위 밖 (대각선)
                .Place(Team.Player1, 2, 3) // 범위 안 아군
                .Start();

            SkillResult result = Use(state, u[0], MortarPiece.BombardId, 3, 3);

            // 설치는 상태효과가 아니다: 상태 목록에 없고 설치 이벤트만 남는다
            Assert.True(u[0].IsInstalled);
            Assert.Empty(u[0].Statuses);
            Assert.Equal(u[0].Id, Assert.Single(result.Events.OfType<UnitInstallChangedEvent>(), e => e.IsInstalled).UnitId);
            Assert.Equal(2, u[0].Stats.Shield);
            Assert.Equal(10, u[1].Stats.CurrentHp);
            Assert.Single(state.ScheduledStrikes);

            EndTurn(state); // P2 턴: 아직 착탄 안 함
            Assert.Equal(10, u[1].Stats.CurrentHp);

            EndTurn(state); // P1 턴 시작: 착탄
            Assert.Equal(5, u[1].Stats.CurrentHp);
            Assert.Equal(5, u[2].Stats.CurrentHp);
            Assert.Equal(10, u[3].Stats.CurrentHp);
            Assert.Equal(10, u[4].Stats.CurrentHp);
            Assert.Empty(state.ScheduledStrikes);
            Assert.Contains(state.Events.Since(0), e => e is UnitDamagedEvent d && d.TargetId == u[1].Id && d.Type == DamageType.Area);
        }

        // 착탄한 턴에는 다시 포격 또는 해체만 남는다. 다시 포격해도 보호막은 재충전되지 않는다
        [Fact]
        public void Bombard_LandingTurn_LeavesOnlyBombardOrUninstall()
        {
            var (state, u) = Game()
                .Place(Team.Player1, 0, 0, Mortar())
                .Place(Team.Player2, 1, 1)
                .Start();
            Use(state, u[0], MortarPiece.BombardId, 4, 4);
            EndTurn(state);
            Hit(state, u[0], 1); // 보호막 2 → 1
            EndTurn(state); // 착탄

            Assert.Empty(u[0].TurnState.UsedSkillIds); // 착탄은 행동이 아니다
            Assert.Equal(SkillFailReason.None, Check(state, u[0], MortarPiece.BombardId, 4, 4));
            Assert.Equal(SkillFailReason.None, Check(state, u[0], MortarPiece.UninstallId, 0, 0));
            Assert.Equal(SkillFailReason.ConditionNotMet, Check(state, u[0], MortarPiece.ShockShellId, 1, 1));
            Assert.Equal(MoveFailReason.Installed, new MoveAction(u[0], new Position(0, 1)).Validate(state));
            Assert.Equal(AttackFailReason.Installed, new AttackAction(u[0], u[1]).Validate(state));

            SkillResult again = Use(state, u[0], MortarPiece.BombardId, 4, 4);
            Assert.Equal(1, u[0].Stats.Shield);
            Assert.Empty(again.Events.OfType<UnitInstallChangedEvent>()); // 이미 설치 중이면 바뀌지 않는다
        }

        // 해체 상태에서는 설치까지 하는 비용(ApCost)을 낸다. 모자라면 쓸 수 없다
        [Fact]
        public void Bombard_WhenNotInstalled_CostsApCost()
        {
            var (state, u) = Game().Place(Team.Player1, 0, 0, Mortar()).Start();
            ApPool ap = state.GetPlayer(Team.Player1).Ap;
            SkillDefinition bombard = state.Skills.Find(MortarPiece.BombardId);

            Assert.Equal(4, state.Rules.GetSkillCost(state, u[0], bombard));
            ap.Restore(3);
            Assert.Equal(SkillFailReason.NotEnoughAp, Check(state, u[0], MortarPiece.BombardId, 4, 4));

            ap.Restore(5);
            Use(state, u[0], MortarPiece.BombardId, 4, 4);
            Assert.Equal(1, ap.Current);
            Assert.True(u[0].IsInstalled);
        }

        // 이미 설치 중이면 설치 과정이 없어 InstalledApCost 를 낸다. 시전자를 모르는 표시용 비용은 ApCost 그대로다
        [Fact]
        public void Bombard_WhenInstalled_CostsInstalledApCost()
        {
            var (state, u) = Game().Place(Team.Player1, 0, 0, Mortar()).Start();
            ApPool ap = state.GetPlayer(Team.Player1).Ap;
            SkillDefinition bombard = state.Skills.Find(MortarPiece.BombardId);
            InstallMortar(u[0]);

            Assert.Equal(3, state.Rules.GetSkillCost(state, u[0], bombard));
            Assert.Equal(4, state.Rules.GetSkillCost(Team.Player1, bombard));
            ap.Restore(3);
            Assert.Equal(SkillFailReason.None, Check(state, u[0], MortarPiece.BombardId, 4, 4));

            Use(state, u[0], MortarPiece.BombardId, 4, 4);
            Assert.Equal(0, ap.Current);
        }

        // 착탄 위치는 조준한 칸에 고정, 예상하고 움직이면 피할 수 있다
        [Fact]
        public void Bombard_EnemyMovingOutOfAimedArea_Dodges()
        {
            var (state, u) = Game()
                .Place(Team.Player1, 0, 0, Mortar())
                .Place(Team.Player2, 3, 3)
                .Start();

            Use(state, u[0], MortarPiece.BombardId, 3, 3);
            EndTurn(state);
            new MoveAction(u[1], new Position(3, 6)).Execute(state);
            EndTurn(state);

            Assert.Equal(10, u[1].Stats.CurrentHp);
        }

        // 착탄 전에 시전자가 죽어도 예약은 취소되지 않고 그대로 착탄한다
        [Fact]
        public void Bombard_StillLandsWhenCasterDiesBeforeImpact()
        {
            var (state, u) = Game()
                .Place(Team.Player1, 0, 0, Mortar())
                .Place(Team.Player1, 6, 0)
                .Place(Team.Player2, 3, 3)
                .Start();

            Use(state, u[0], MortarPiece.BombardId, 3, 3);
            EndTurn(state);
            DamageSystem.Apply(state, new DamageRequest(u[2], u[0], 99, DamageType.Direct));

            Assert.False(u[0].IsAlive);
            Assert.Single(state.ScheduledStrikes);

            EndTurn(state);
            Assert.Empty(state.ScheduledStrikes);
            Assert.Equal(5, u[2].Stats.CurrentHp);
        }

        [Fact]
        public void Bombard_AllowsOneActiveStrikePerCaster()
        {
            var (state, u) = Game()
                .Place(Team.Player1, 0, 0, Mortar())
                .Place(Team.Player2, 6, 6)
                .Start();
            var condition = new Skills.Conditions.MaxActiveStrikesCondition(MortarPiece.BombardId, 1);

            Assert.True(condition.IsMet(state, u[0]));
            Use(state, u[0], MortarPiece.BombardId, 3, 3);
            Assert.False(condition.IsMet(state, u[0]));
        }

        // 착탄은 같은 칸의 장판을 덮어쓰지 않는다
        [Fact]
        public void Bombard_LandingDoesNotOverwriteFieldOnTheCell()
        {
            var (state, u) = Game()
                .Place(Team.Player1, 3, 0, Mortar())
                .Place(Team.Player2, 6, 6)
                .Start();
            var field = new TestTurnCellEffect();
            CellEffectSystem.Place(state, new Position(3, 3), field);
            Use(state, u[0], MortarPiece.BombardId, 3, 3);

            EndTurn(state);
            EndTurn(state); // P1 턴 시작: 착탄

            Assert.Contains(state.Events.All, e => e is StrikeLandedEvent);
            Assert.Same(field, state.Board.GetCell(new Position(3, 3)).GetEffect(CellEffectLayer.AreaEffect));
        }

        #endregion

        #region Mortar - Uninstall

        // 해체는 설치 중에만 가능. 설치와 보호막이 사라지고, 해체한 턴에도 이동/충격탄 가능
        [Fact]
        public void Uninstall_RemovesInstallAndShield_ThenMoveAndShockShellAreAllowed()
        {
            var (state, u) = Game()
                .WithRules(r => { r.Ap.MaxAp = 12; r.Ap.StartAp = 12; })
                .Place(Team.Player1, 0, 0, Mortar())
                .Place(Team.Player2, 1, 2)
                .Start();
            Assert.Equal(SkillFailReason.ConditionNotMet, Check(state, u[0], MortarPiece.UninstallId, 0, 0));

            Use(state, u[0], MortarPiece.BombardId, 4, 4);
            EndTurn(state);
            EndTurn(state);

            SkillResult result = Use(state, u[0], MortarPiece.UninstallId, 0, 0);
            Assert.False(u[0].IsInstalled);
            Assert.False(Assert.Single(result.Events.OfType<UnitInstallChangedEvent>()).IsInstalled);
            Assert.Equal(0, u[0].Stats.Shield);
            Assert.Equal(SkillFailReason.None, Check(state, u[0], MortarPiece.ShockShellId, 1, 2));
            Assert.Equal(MoveFailReason.None, new MoveAction(u[0], new Position(0, 1)).Validate(state));

            EndTurn(state);
            EndTurn(state);
            Assert.Equal(SkillFailReason.None, Check(state, u[0], MortarPiece.ShockShellId, 1, 2));
            Assert.Equal(MoveFailReason.None, new MoveAction(u[0], new Position(0, 1)).Validate(state));
        }

        // 설치 중에도 외부 강제 이동(실 관문 등)은 허용
        [Fact]
        public void Installed_MortarCanStillBeWarpedByAlly()
        {
            var (state, u) = Game()
                .Place(Team.Player1, 0, 0, With(SeamstressPiece.WarpId))
                .Place(Team.Player1, 1, 0, Mortar())
                .Place(Team.Player2, 6, 6)
                .Start();
            InstallMortar(u[1]);

            Warp(u[0], (1, 0), (2, 0)).Execute(state);

            Assert.Equal(new Position(2, 0), u[1].Position);
        }

        #endregion

        #region Mortar - Shock shell / Knockback

        // 세로 차이 >= 가로 차이면 상하, 가로 차이가 더 크면 좌우. 미는 쪽에서 멀어지는 방향
        [Theory]
        [InlineData(5, 4, 1, 0)]   // 가로 2 > 세로 1 → 오른쪽
        [InlineData(4, 5, 0, 1)]   // 세로 2 > 가로 1 → 위
        [InlineData(5, 5, 0, 1)]   // 같으면 상하 → 위
        [InlineData(1, 1, 0, -1)]  // 같으면 상하 → 아래
        [InlineData(0, 4, -1, 0)]  // 가로 3 > 세로 1 → 왼쪽
        public void Knockback_Direction_FollowsAxisWithLargerGap_TiesGoVertical(int targetX, int targetY, int expectedX, int expectedY)
        {
            Assert.Equal((expectedX, expectedY), Knockback.GetDirection(new Position(3, 3), new Position(targetX, targetY)));
        }

        [Fact]
        public void ShockShell_DamagesAndPushesEnemyAway()
        {
            var (state, u) = Game()
                .Place(Team.Player1, 3, 1, Mortar())
                .Place(Team.Player2, 4, 2)
                .Start();

            SkillResult result = Use(state, u[0], MortarPiece.ShockShellId, 4, 2);

            Assert.Equal(9, u[1].Stats.CurrentHp);
            Assert.Equal(new Position(4, 4), u[1].Position); // 가로 1 = 세로 1 → 위로 2칸
            Assert.All(result.Events.OfType<UnitMovedEvent>(), e => Assert.Equal(MoveKind.Knockback, e.Kind));
        }

        // 밀어낸 뒤 이동 거리 제한(누적 2칸)을 건다. 지속은 대상의 다음 턴(볼라와 같음)
        [Fact]
        public void ShockShell_LimitsTargetMoveDistanceAfterPush()
        {
            var (state, u) = Game()
                .Place(Team.Player1, 3, 1, Mortar())
                .Place(Team.Player2, 4, 2)
                .Start();

            Use(state, u[0], MortarPiece.ShockShellId, 4, 2);
            Assert.NotNull(u[1].FindStatus(StatusLibrary.DistanceLimitId));

            EndTurn(state); // 대상의 턴
            Assert.Equal(MoveFailReason.DistanceLimited, new MoveAction(u[1], new Position(1, 4)).Validate(state)); // 3칸
            Assert.Equal(MoveFailReason.None, new MoveAction(u[1], new Position(2, 4)).Validate(state));            // 2칸

            EndTurn(state); // 대상의 턴 종료: 해제
            Assert.Null(u[1].FindStatus(StatusLibrary.DistanceLimitId));
        }

        // 벽/유닛/장애물/보드 끝에 막히면 그 앞에서 멈추고 추가 피해 없음
        [Fact]
        public void ShockShell_StopsBeforeBlocker_WithoutExtraDamage()
        {
            var (state, u) = Game()
                .WithMap(".......", ".......", "...#...", ".......", ".......", ".......", ".......")
                .WithRules(r => r.Ap.StartAp = 6)
                .Place(Team.Player1, 3, 1, Mortar())
                .Place(Team.Player2, 3, 2)
                .Place(Team.Player1, 0, 4, Mortar())
                .Place(Team.Player2, 0, 5)
                .Start();

            Use(state, u[0], MortarPiece.ShockShellId, 3, 2); // 벽 (3,4) 앞
            Use(state, u[2], MortarPiece.ShockShellId, 0, 5); // 보드 끝 (0,6)

            Assert.Equal(new Position(3, 3), u[1].Position);
            Assert.Equal(new Position(0, 6), u[3].Position);
            Assert.Equal(9, u[1].Stats.CurrentHp);
            Assert.Equal(9, u[3].Stats.CurrentHp);
        }

        // 설치 중에는 장애물 공격도 못 한다. 설치는 상태효과가 아니라 정화로 풀리지 않는다
        [Fact]
        public void Installed_BlocksObstacleAttack_AndIsNotPurified()
        {
            var (state, u) = Game()
                .Place(Team.Player1, 0, 0, Mortar())
                .Place(Team.Player1, 1, 1, With(InquisitorPiece.PurifyId))
                .Place(Team.Player2, 6, 6)
                .Start();
            InstallMortar(u[0]);
            CellEffectSystem.Place(state, new Position(0, 1), new Obstacle(new FieldZone(SeamstressPiece.ObstacleId, u[2], 99, state.TurnNumber), 4));

            Assert.Equal(AttackFailReason.Installed, new AttackObstacleAction(u[0], new Position(0, 1)).Validate(state));
            Use(state, u[1], InquisitorPiece.PurifyId, 0, 0);
            Assert.True(u[0].IsInstalled);
        }

        // 밀려나며 지나는 칸의 효과가 발동한다: 적의 덫을 밟으면 피해와 속박을 받고 그 칸에서 멈춘다
        [Fact]
        public void ShockShell_PushThroughEnemyTrap_TriggersItAndStopsThere()
        {
            var (state, u) = Game()
                .Place(Team.Player1, 3, 1, Mortar())
                .Place(Team.Player2, 3, 2)
                .Start();
            var zone = new FieldZone(ChemistPiece.RootTrapId, u[0], 99, state.TurnNumber);
            CellEffectSystem.Place(state, new Position(3, 3), new RootTrap(zone, 2, StatusLibrary.Root(1, false), singleUse: true));

            Use(state, u[0], MortarPiece.ShockShellId, 3, 2);

            Assert.Equal(new Position(3, 3), u[1].Position);
            Assert.Equal(7, u[1].Stats.CurrentHp); // 충격탄 1 + 덫 2
            Assert.NotNull(u[1].FindStatus(StatusLibrary.RootId));
        }

        // 밀리는 길이 유닛이나 장애물에 막히면 그 앞에서 멈춘다. 덜 밀리거나 못 밀려도 이동 거리 제한은 걸린다
        [Fact]
        public void ShockShell_BlockedByUnitOrObstacle_StopsBeforeIt_AndStillLimitsMovement()
        {
            var (state, u) = Game()
                .WithRules(r => r.Ap.StartAp = 6)
                .Place(Team.Player1, 3, 1, Mortar())
                .Place(Team.Player2, 3, 2)
                .Place(Team.Player2, 3, 4)
                .Place(Team.Player1, 5, 1, Mortar())
                .Place(Team.Player2, 5, 2)
                .Start();
            var zone = new FieldZone(SeamstressPiece.ObstacleId, u[0], 99, state.TurnNumber);
            CellEffectSystem.Place(state, new Position(5, 3), new Obstacle(zone, 4));

            Use(state, u[0], MortarPiece.ShockShellId, 3, 2); // 2칸째(3,4)에 유닛
            Use(state, u[3], MortarPiece.ShockShellId, 5, 2); // 1칸째(5,3)에 장애물

            Assert.Equal(new Position(3, 3), u[1].Position);
            Assert.Equal(new Position(5, 2), u[4].Position);
            Assert.Equal(9, u[1].Stats.CurrentHp);
            Assert.Equal(9, u[4].Stats.CurrentHp);
            Assert.NotNull(u[1].FindStatus(StatusLibrary.DistanceLimitId));
            Assert.NotNull(u[4].FindStatus(StatusLibrary.DistanceLimitId));
        }

        // 충격탄 피해로 죽으면 밀지 않고 이동 거리 제한도 걸지 않는다
        [Fact]
        public void ShockShell_KillingBlow_NoPushAndNoLimit()
        {
            var (state, u) = Game()
                .Place(Team.Player1, 3, 1, Mortar())
                .Place(Team.Player2, 3, 2, TestGame.Stats(hp: 1))
                .Place(Team.Player2, 6, 6)
                .Start();

            Use(state, u[0], MortarPiece.ShockShellId, 3, 2);

            Assert.False(u[1].IsAlive);
            Assert.DoesNotContain(state.Events.All, e => e is UnitMovedEvent);
            Assert.DoesNotContain(state.Events.All, e => e is StatusAppliedEvent applied && applied.Status.StatusId == StatusLibrary.DistanceLimitId);
        }

        // 밀어내기는 외부 이동이라 속박의 외부 이동 정책을 따른다(외부 이동까지 막는 속박이면 피해만 받고 밀리지 않는다)
        [Theory]
        [InlineData(false, 3, 4)]
        [InlineData(true, 3, 2)]
        public void ShockShell_FollowsRootsExternalMovePolicy(bool blocksExternalMoves, int x, int y)
        {
            var (state, u) = Game()
                .Place(Team.Player1, 3, 1, Mortar())
                .Place(Team.Player2, 3, 2)
                .Start();
            Statuses.StatusSystem.Apply(state, StatusLibrary.Root(1, blocksExternalMoves), u[1], u[0]);

            Use(state, u[0], MortarPiece.ShockShellId, 3, 2);

            Assert.Equal(new Position(x, y), u[1].Position);
            Assert.Equal(9, u[1].Stats.CurrentHp);
        }

        #endregion
    }
}
