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
        #region Warp (실 관문)

        private static UseSkillAction Warp(Unit caster, params (int X, int Y)[] targets) =>
            new UseSkillAction(caster, SeamstressPiece.WarpId, targets.Select(t => new Position(t.X, t.Y)).ToList());

        // 사거리 안의 아군 하나를 사거리 안의 빈 칸으로 순간이동시킨다
        [Fact]
        public void Warp_MovesAllyToEmptyCellInRange()
        {
            var (state, u) = Game()
                .Place(Team.Player1, 0, 0, With(SeamstressPiece.WarpId))
                .Place(Team.Player1, 1, 1)
                .Place(Team.Player2, 6, 6)
                .Start();

            SkillResult result = Warp(u[0], (1, 1), (3, 0)).Execute(state);

            Assert.Equal(new Position(3, 0), u[1].Position);
            Assert.Equal(new Position(0, 0), u[0].Position);
            UnitMovedEvent moved = result.Events.OfType<UnitMovedEvent>().Single();
            Assert.Equal((MoveKind.Warp, u[0].Id, false), (moved.Kind, moved.InitiatorId.Value, moved.IsVoluntary));

            // 지정 칸 전부가 결과와 시전 이벤트에 남는다
            var targets = new[] { new Position(1, 1), new Position(3, 0) };
            Assert.Equal(targets, result.Targets);
            Assert.Equal(targets, result.Events.OfType<SkillUsedEvent>().Single().Targets);
        }

        // 재봉사 자신도 옮길 수 있다(자발적 이동)
        [Fact]
        public void Warp_CanMoveCasterItself()
        {
            var (state, u) = Game()
                .Place(Team.Player1, 0, 0, With(SeamstressPiece.WarpId))
                .Place(Team.Player2, 6, 6)
                .Start();

            SkillResult result = Warp(u[0], (0, 0), (2, 2)).Execute(state);

            Assert.Equal(new Position(2, 2), u[0].Position);
            Assert.True(result.Events.OfType<UnitMovedEvent>().Single().IsVoluntary);
        }

        // 경로 없이 옮기므로 사이의 벽/유닛을 넘는다: (0,0) → (3,0), 사이에 벽 (1,0) 과 적 (2,0)
        [Fact]
        public void Warp_JumpsOverWallsAndUnits()
        {
            var (state, u) = Game()
                .WithMap(".......", ".......", ".......", ".......", ".......", ".......", ".#.....")
                .Place(Team.Player1, 0, 0, With(SeamstressPiece.WarpId))
                .Place(Team.Player2, 2, 0)
                .Start();
            Assert.True(state.Board.GetCell(new Position(1, 0)).IsWall);

            Warp(u[0], (0, 0), (3, 0)).Execute(state);

            Assert.Equal(new Position(3, 0), u[0].Position);
        }

        [Fact]
        public void Warp_RejectsEnemyOccupiedOrOutOfRangeCellOrWrongCount()
        {
            var (state, u) = Game()
                .Place(Team.Player1, 0, 0, With(SeamstressPiece.WarpId))
                .Place(Team.Player1, 1, 0)
                .Place(Team.Player1, 4, 0)
                .Place(Team.Player2, 2, 0)
                .Start();

            Assert.Equal(SkillFailReason.InvalidTarget, Warp(u[0], (2, 0), (0, 1)).Validate(state)); // 적
            Assert.Equal(SkillFailReason.InvalidTarget, Warp(u[0], (4, 0), (0, 1)).Validate(state)); // 사거리 밖 아군
            Assert.Equal(SkillFailReason.InvalidTarget, Warp(u[0], (1, 0), (4, 1)).Validate(state)); // 사거리 밖 칸
            Assert.Equal(SkillFailReason.InvalidTarget, Warp(u[0], (1, 0), (2, 0)).Validate(state)); // 유닛이 있는 칸
            Assert.Equal(SkillFailReason.InvalidTarget, Warp(u[0], (1, 0)).Validate(state));         // 하나만
            Assert.Equal(SkillFailReason.None, Warp(u[0], (1, 0), (0, 1)).Validate(state));
        }

        [Fact]
        public void Warp_StepwiseCandidates_UnitsThenEmptyCellsInRange()
        {
            var (state, u) = Game()
                .Place(Team.Player1, 0, 0, With(SeamstressPiece.WarpId))
                .Place(Team.Player1, 1, 0)
                .Place(Team.Player2, 2, 0)
                .Start();

            var first = SkillQueries.GetValidTargets(state, u[0], SeamstressPiece.WarpId);
            var second = SkillQueries.GetValidTargets(state, u[0], SeamstressPiece.WarpId, new[] { new Position(1, 0) });
            var done = SkillQueries.GetValidTargets(state, u[0], SeamstressPiece.WarpId, new[] { new Position(1, 0), new Position(0, 1) });

            Assert.Equal(new[] { new Position(0, 0), new Position(1, 0) }.ToHashSet(), first.ToHashSet());
            Assert.Contains(new Position(0, 1), second);
            Assert.Contains(new Position(3, 3), second);
            Assert.DoesNotContain(new Position(0, 0), second);
            Assert.DoesNotContain(new Position(1, 0), second);
            Assert.DoesNotContain(new Position(2, 0), second);
            Assert.DoesNotContain(new Position(4, 0), second);
            Assert.Empty(done);
        }

        // 이미 공격한 아군도 옮길 수 있고, 쓴 기본 공격은 회복되지 않는다
        [Fact]
        public void Warp_MovesAllyThatAlreadyAttacked_WithoutRestoringItsBasicAttack()
        {
            var (state, u) = Game()
                .Place(Team.Player1, 0, 0, With(SeamstressPiece.WarpId))
                .Place(Team.Player1, 1, 1)
                .Place(Team.Player2, 2, 2)
                .WithRules(r => r.Ap.StartAp = 6)
                .Start();
            new AttackAction(u[1], u[2]).Execute(state);

            Warp(u[0], (1, 1), (1, 2)).Execute(state);

            Assert.Equal(new Position(1, 2), u[1].Position);
            Assert.Equal(AttackFailReason.AlreadyUsedThisTurn, new AttackAction(u[1], u[2]).Validate(state));
        }

        [Fact]
        public void Warp_TriggersCellEffectAtDestination()
        {
            var (state, u) = Game()
                .Place(Team.Player1, 0, 0, With(SeamstressPiece.WarpId))
                .Place(Team.Player1, 1, 0)
                .Place(Team.Player2, 6, 6)
                .Start();
            var atDestination = new TestCellEffect();
            CellEffectSystem.Place(state, new Position(3, 0), atDestination);

            Warp(u[0], (1, 0), (3, 0)).Execute(state);

            Assert.Equal((1, 1), (atDestination.EnterCount, atDestination.StopCount));
        }

        [Fact]
        public void Warp_RootedCasterCannotMoveItself_ButRootedAllyCanBeMoved()
        {
            var (state, u) = Game()
                .Place(Team.Player1, 0, 0, With(SeamstressPiece.WarpId))
                .Place(Team.Player1, 1, 0)
                .Place(Team.Player2, 6, 6)
                .Start();
            Statuses.StatusDefinition root = StatusLibrary.Root(targetTurns: 1, blocksExternalMoves: false);
            Statuses.StatusSystem.Apply(state, root, u[0], u[2]);
            Statuses.StatusSystem.Apply(state, root, u[1], u[2]);

            Assert.Equal(SkillFailReason.InvalidTarget, Warp(u[0], (0, 0), (2, 0)).Validate(state));
            Assert.Equal(SkillFailReason.None, Warp(u[0], (1, 0), (2, 0)).Validate(state));
        }

        // 도착 칸으로 벽과 장애물은 고를 수 없다
        [Fact]
        public void Warp_DestinationCannotBeWallOrObstacle()
        {
            var (state, u) = Game()
                .WithMap(".......", ".......", ".......", ".......", ".......", "..#....", ".......")
                .Place(Team.Player1, 0, 0, With(SeamstressPiece.WarpId))
                .Place(Team.Player1, 1, 1)
                .Place(Team.Player2, 6, 6)
                .Start();
            CellEffectSystem.Place(state, new Position(1, 2), new Obstacle(new FieldZone(null, u[2], 99, state.TurnNumber), 4));

            Assert.Equal(SkillFailReason.InvalidTarget, Warp(u[0], (1, 1), (2, 1)).Validate(state));
            Assert.Equal(SkillFailReason.InvalidTarget, Warp(u[0], (1, 1), (1, 2)).Validate(state));
            Assert.Equal(SkillFailReason.None, Warp(u[0], (1, 1), (2, 2)).Validate(state));
        }

        // 이동 거리 제한이나 기절에 걸린 아군도 옮길 수 있다(외부 이동). 봉인된 아군은 고를 수 없다
        [Fact]
        public void Warp_MovesLimitedOrStunnedAlly_ButNotSealedAlly()
        {
            var (state, u) = Game()
                .Place(Team.Player1, 0, 0, With(SeamstressPiece.WarpId))
                .Place(Team.Player1, 1, 1)
                .Place(Team.Player1, 2, 0)
                .Place(Team.Player1, 0, 2)
                .Place(Team.Player2, 6, 6)
                .Start();
            Statuses.StatusSystem.Apply(state, StatusLibrary.DistanceLimit(1, 1), u[1], u[4]);
            Statuses.StatusSystem.Apply(state, StatusLibrary.Stunned(1), u[2], u[4]);
            Statuses.StatusSystem.Apply(state, StatusLibrary.Sealed(), u[3], u[4]);

            Assert.Equal(SkillFailReason.None, Warp(u[0], (1, 1), (3, 3)).Validate(state));
            Assert.Equal(SkillFailReason.None, Warp(u[0], (2, 0), (3, 3)).Validate(state));
            Assert.Equal(SkillFailReason.InvalidTarget, Warp(u[0], (0, 2), (3, 3)).Validate(state));
        }

        #endregion

        #region Obstacle

        // 장애물은 이동을 막지만 공격/스킬 사거리는 막지 않는다
        [Fact]
        public void Obstacle_BlocksMovementAndDash_ButNotAttackRange()
        {
            var (state, u) = Game()
                .Place(Team.Player1, 0, 0, With(SeamstressPiece.ObstacleId))
                .Place(Team.Player2, 0, 3, TestGame.Stats(range: 3))
                .Place(Team.Player2, 0, 5, With(WarriorPiece.DashId))
                .Start();

            Use(state, u[0], SeamstressPiece.ObstacleId, 0, 2);
            EndTurn(state);

            Assert.True(state.Board.GetCell(new Position(0, 2)).HasObstacle);
            Assert.Equal(MoveFailReason.PathBlocked, new MoveAction(u[1], new Position(0, 1)).Validate(state));
            Assert.Equal(AttackFailReason.None, new AttackAction(u[1], u[0]).Validate(state));

            new MoveAction(u[1], new Position(1, 3)).Execute(state); // 돌진 경로 비우기
            Assert.Equal(SkillFailReason.InvalidTarget, Check(state, u[2], WarriorPiece.DashId, 0, 2)); // 장애물 칸
            Assert.Equal(SkillFailReason.None, Check(state, u[2], WarriorPiece.DashId, 0, 3));
        }

        private static Obstacle ObstacleAt(GameState state, int x, int y) =>
            state.Board.GetCell(new Position(x, y)).GetEffect(CellEffectLayer.Obstacle) as Obstacle;

        // 장애물은 체력 4. 양 팀 모두 기본 공격으로 공격력만큼 깎고, 0 이 되면 부서진다. AP 와 그 턴의 기본 공격을 쓴다
        [Fact]
        public void Obstacle_BasicAttack_DealsAttackDamage_AndBreaksAtZeroHp_FromEitherTeam()
        {
            var (state, u) = Game()
                .Place(Team.Player1, 0, 0, With(SeamstressPiece.ObstacleId))
                .Place(Team.Player1, 1, 1)
                .Place(Team.Player2, 1, 3)
                .WithRules(r => r.Ap.StartAp = 6)
                .Start();
            Use(state, u[0], SeamstressPiece.ObstacleId, 0, 2);
            Assert.Equal(4, ObstacleAt(state, 0, 2).Hp);
            Assert.Equal(AttackFailReason.None, new AttackObstacleAction(u[1], new Position(0, 2)).Validate(state)); // 아군

            EndTurn(state);
            int apBefore = state.CurrentPlayer.Ap.Current;
            AttackObstacleResult result = new AttackObstacleAction(u[2], new Position(0, 2)).Execute(state); // 적, 공격력 3

            Assert.False(result.Destroyed);
            Assert.Equal(1, ObstacleAt(state, 0, 2).Hp);
            Assert.Equal(u[2].Id, Assert.Single(result.Events.OfType<ObstacleHitEvent>()).AttackerId);
            var damaged = Assert.Single(result.Events.OfType<ObstacleDamagedEvent>());
            Assert.Equal((3, 1, 4), (damaged.AppliedAmount, damaged.HpAfter, damaged.MaxHp));
            Assert.Equal(apBefore - 2, state.CurrentPlayer.Ap.Current);
            Assert.Equal(AttackFailReason.AlreadyUsedThisTurn, new AttackAction(u[2], u[1]).Validate(state)); // 장애물 공격도 기본 공격

            var snapshot = new MiniChess.Core.Controller.GameController(state).GetSnapshot(Team.Player1);
            var cell = snapshot.CellEffects.Single(e => e.Position == new Position(0, 2) && e.Kind == CellEffectKinds.Obstacle);
            Assert.Equal((1, 4), (cell.Hp, cell.MaxHp));

            EndTurn(state);
            EndTurn(state);
            result = new AttackObstacleAction(u[2], new Position(0, 2)).Execute(state);

            Assert.True(result.Destroyed);
            Assert.Equal(1, result.Events.OfType<ObstacleDamagedEvent>().Single().AppliedAmount); // 남은 체력까지만
            Assert.False(state.Board.GetCell(new Position(0, 2)).HasObstacle);
            Assert.Contains(result.Events, e => e is CellEffectRemovedEvent removed && removed.Reason == CellEffectRemoveReason.Destroyed);
        }

        // 장애물 = 체력만 있는 중립 유닛: 피해를 주는 단일 대상 스킬로 지정할 수 있고(양 팀 모두), 피해만 받는다
        [Fact]
        public void Obstacle_CanBeTargetedByDamagingSingleTargetSkill_OfEitherTeam_TakingOnlyDamage()
        {
            var (state, u) = Game()
                .Place(Team.Player1, 0, 0, With(SeamstressPiece.ObstacleId))
                .Place(Team.Player1, 0, 3, With(InquisitorPiece.JudgmentId))
                .Place(Team.Player2, 6, 6)
                .WithRules(r => r.Ap.StartAp = 6)
                .Start();
            Use(state, u[0], SeamstressPiece.ObstacleId, 0, 2);

            Assert.Equal(SkillFailReason.None, Check(state, u[1], InquisitorPiece.JudgmentId, 0, 2)); // 우리 팀 장애물
            SkillResult result = Use(state, u[1], InquisitorPiece.JudgmentId, 0, 2);

            Assert.Equal(1, ObstacleAt(state, 0, 2).Hp); // 심판 피해 3
            Assert.Single(result.Events.OfType<ObstacleDamagedEvent>());
            Assert.DoesNotContain(result.Events, e => e is UnitMovedEvent || e is StatusAppliedEvent);
            Assert.Equal(new Position(0, 3), u[1].Position);
        }

        // 피해가 없는 단일 대상 스킬(사슬 속박 피해 0, 봉인)은 장애물을 지정할 수 없다
        [Fact]
        public void Obstacle_CannotBeTargetedBySkillWithoutDamage()
        {
            var (state, u) = Game()
                .Place(Team.Player1, 0, 0, With(SeamstressPiece.ObstacleId))
                .Place(Team.Player1, 0, 3, With(ChainGuardPiece.ChainBindId))
                .Place(Team.Player1, 1, 3, Sculptor())
                .Place(Team.Player2, 6, 6)
                .WithRules(r => { r.Ap.MaxAp = 8; r.Ap.StartAp = 8; })
                .Start();
            Use(state, u[0], SeamstressPiece.ObstacleId, 0, 2);

            Assert.Equal(SkillFailReason.InvalidTarget, Check(state, u[1], ChainGuardPiece.ChainBindId, 0, 2));
            Assert.Equal(SkillFailReason.InvalidTarget, Check(state, u[2], SculptorPiece.SealId, 1, 2));
        }

        // 연속 베기도 예외 없이 장애물을 대상으로 고를 수 있다
        [Fact]
        public void Obstacle_CanBeChainSlashed()
        {
            var (state, u) = Game()
                .Place(Team.Player1, 0, 0, With(SeamstressPiece.ObstacleId))
                .Place(Team.Player1, 0, 3, Assassin())
                .Place(Team.Player2, 6, 6)
                .WithRules(r => { r.Ap.MaxAp = 8; r.Ap.StartAp = 8; })
                .Start();
            Use(state, u[0], SeamstressPiece.ObstacleId, 0, 2); // (0,2), (1,2)

            UseChain(state, u[1], new Position(0, 2), new Position(1, 2), new Position(2, 2)); // 두 칸 각 3

            Assert.Equal(1, ObstacleAt(state, 0, 2).Hp);
            Assert.Equal(1, ObstacleAt(state, 1, 2).Hp);
            Assert.Equal(new Position(2, 2), u[1].Position);
        }

        // 범위 스킬 피해와 장판 피해도 받는다(양 팀 모두). 장판은 적 유닛과 같은 박자(장판 주인의 상대 턴 종료)에 들어간다
        [Fact]
        public void Obstacle_TakesAreaSkillDamage_AndFieldDamage()
        {
            var (state, u) = Game()
                .Place(Team.Player1, 0, 0, With(SeamstressPiece.ObstacleId))
                .Place(Team.Player1, 3, 0, With(FlamePiece.FlameZoneId))
                .Place(Team.Player2, 6, 6)
                .WithRules(r => { r.Ap.MaxAp = 8; r.Ap.StartAp = 8; })
                .Start();
            Use(state, u[0], SeamstressPiece.ObstacleId, 0, 2); // (0,2), (1,2)

            Use(state, u[1], FlamePiece.FlameZoneId, 0, 2); // 우리 팀 화염지대: 십자 안 (0,2), (1,2)
            Assert.Equal(2, ObstacleAt(state, 0, 2).Hp); // 설치 즉시 피해 2
            Assert.Equal(2, ObstacleAt(state, 1, 2).Hp);

            EndTurn(state); // 장판 주인(P1) 턴 종료: 피해 없음
            Assert.Equal(2, ObstacleAt(state, 0, 2).Hp);

            EndTurn(state); // P2 턴 종료: 장판 피해 → 파괴
            Assert.Null(ObstacleAt(state, 0, 2));
            Assert.Null(ObstacleAt(state, 1, 2));
        }

        // 포격 착탄도 받는다
        [Fact]
        public void Obstacle_TakesScheduledStrikeDamage()
        {
            var (state, u) = Game()
                .Place(Team.Player1, 6, 0, With(SeamstressPiece.ObstacleId))
                .Place(Team.Player1, 0, 0, Mortar())
                .Place(Team.Player2, 6, 6)
                .WithRules(r => { r.Ap.MaxAp = 8; r.Ap.StartAp = 8; })
                .Start();
            Use(state, u[0], SeamstressPiece.ObstacleId, 3, 3); // (3,3), (4,3)
            Use(state, u[1], MortarPiece.BombardId, 3, 3);
            EndTurn(state);
            EndTurn(state); // P1 턴 시작: 착탄 5

            Assert.Null(ObstacleAt(state, 3, 3));
            Assert.Null(ObstacleAt(state, 4, 3));
            Assert.Contains(state.Events.Since(0), e => e is ObstacleDamagedEvent d && d.Type == DamageType.Area && d.Position == new Position(3, 3));
        }

        // 피로도와 돌진 전방 공격도 받는다
        [Fact]
        public void Obstacle_TakesFatigueAndDashFrontStrikeDamage()
        {
            var (state, u) = Game()
                .Place(Team.Player1, 1, 0, With(SeamstressPiece.ObstacleId))
                .Place(Team.Player1, 0, 0, With(WarriorPiece.DashId))
                .Place(Team.Player2, 6, 6)
                .WithRules(r =>
                {
                    r.Ap.StartAp = 6;
                    r.Fatigue = new FatigueRuleData { StartRound = 1, InitialDamage = 1, DamageIncreasePerRound = 0 };
                })
                .Start();
            Use(state, u[0], SeamstressPiece.ObstacleId, 0, 2); // (0,2), (1,2)

            Use(state, u[1], WarriorPiece.DashId, 0, 1); // 앞 칸 (0,2) 장애물에 3
            Assert.Equal(1, ObstacleAt(state, 0, 2).Hp);

            EndTurn(state); // 피로도 1
            Assert.Null(ObstacleAt(state, 0, 2));
            Assert.Equal(3, ObstacleAt(state, 1, 2).Hp);
        }

        // 공격력이 0 인 유닛도 장애물을 기본 공격할 수 있다. 비용(AP, 턴당 1회)만 쓰고 피해는 없다
        [Fact]
        public void Obstacle_ZeroAttackUnit_PaysCostButDealsNoDamage()
        {
            var (state, u) = Game()
                .Place(Team.Player1, 0, 0, TestGame.Stats(attack: 0))
                .Place(Team.Player2, 6, 6)
                .Start();
            CellEffectSystem.Place(state, new Position(1, 0), new Obstacle(new FieldZone(SeamstressPiece.ObstacleId, u[1], 99, state.TurnNumber), 4));
            int ap = state.GetPlayer(Team.Player1).Ap.Current;

            new AttackObstacleAction(u[0], new Position(1, 0)).Execute(state);

            Assert.Equal(4, ObstacleAt(state, 1, 0).Hp);
            Assert.Equal(ap - state.Rules.ActionCost.BasicAttackCost, state.GetPlayer(Team.Player1).Ap.Current);
            Assert.True(u[0].TurnState.BasicAttackUsed);
        }

        // 장애물은 같은 칸의 덫과 공존한다. 유닛이 그 칸에 들어갈 수 없으니 덫은 발동하지 않는다
        [Fact]
        public void Obstacle_CoexistsWithTrap_WhichNeverTriggers()
        {
            var (state, u) = Game()
                .Place(Team.Player1, 0, 0)
                .Place(Team.Player2, 0, 4)
                .Start();
            Position cell = new Position(0, 2);
            CellEffectSystem.Place(state, cell, new RootTrap(new FieldZone(ChemistPiece.RootTrapId, u[0], 99, state.TurnNumber), 2, StatusLibrary.Root(1, false), singleUse: true));
            Assert.Equal(CellEffectPlaceFailReason.None, CellEffectSystem.Place(state, cell, new Obstacle(new FieldZone(SeamstressPiece.ObstacleId, u[0], 99, state.TurnNumber), 4)));
            EndTurn(state);

            Assert.Equal(MoveFailReason.PathBlocked, new MoveAction(u[1], new Position(0, 1)).Validate(state));
            Assert.NotNull(state.Board.GetCell(cell).GetEffect(CellEffectLayer.Trap));
            Assert.NotNull(ObstacleAt(state, 0, 2));
        }

        // 장애물 공격과 기본 공격은 턴당 한 번을 함께 쓴다(기본 공격을 먼저 해도 막힌다)
        [Fact]
        public void Obstacle_AttackAfterBasicAttack_IsRejected()
        {
            var (state, u) = Game()
                .Place(Team.Player1, 0, 0)
                .Place(Team.Player2, 0, 1, TestGame.Stats(hp: 20))
                .Start();
            CellEffectSystem.Place(state, new Position(1, 0), new Obstacle(new FieldZone(SeamstressPiece.ObstacleId, u[1], 99, state.TurnNumber), 4));

            new AttackAction(u[0], u[1]).Execute(state);

            Assert.Equal(AttackFailReason.AlreadyUsedThisTurn, new AttackObstacleAction(u[0], new Position(1, 0)).Validate(state));
        }

        [Fact]
        public void Obstacle_AttackRequiresRangeAndAnObstacle()
        {
            var (state, u) = Game()
                .Place(Team.Player1, 0, 0, With(SeamstressPiece.ObstacleId))
                .Place(Team.Player1, 6, 0)
                .Place(Team.Player2, 6, 6)
                .WithRules(r => r.Ap.StartAp = 6)
                .Start();
            Use(state, u[0], SeamstressPiece.ObstacleId, 0, 2);

            Assert.Equal(AttackFailReason.OutOfRange, new AttackObstacleAction(u[1], new Position(0, 2)).Validate(state));
            Assert.Equal(AttackFailReason.InvalidTarget, new AttackObstacleAction(u[1], new Position(5, 0)).Validate(state));
        }

        // 점령 칸에는 생성 불가. 유닛이 있는 칸에도 불가
        [Fact]
        public void Obstacle_CannotBePlacedOnCaptureTileOrOccupiedCell()
        {
            var (state, u) = Game()
                .WithMap(".......", ".......", ".......", "...C...", ".......", ".......", ".......")
                .Place(Team.Player1, 3, 1, With(SeamstressPiece.ObstacleId))
                .Place(Team.Player2, 3, 2)
                .Start();

            Assert.Equal(SkillFailReason.InvalidTarget, Check(state, u[0], SeamstressPiece.ObstacleId, 3, 3)); // 점령 칸
            Assert.Equal(SkillFailReason.InvalidTarget, Check(state, u[0], SeamstressPiece.ObstacleId, 3, 2)); // 유닛
            Assert.Equal(SkillFailReason.None, Check(state, u[0], SeamstressPiece.ObstacleId, 2, 2));
        }

        [Fact]
        public void Obstacle_AllowsOneActive_AndExpiresAfterLifetime()
        {
            var (state, u) = Game()
                .Place(Team.Player1, 0, 0, With(SeamstressPiece.ObstacleId))
                .Place(Team.Player2, 6, 6)
                .Start();
            Use(state, u[0], SeamstressPiece.ObstacleId, 0, 2);
            EndTurn(state); // P1 종료: 설치 턴은 세지 않음
            EndTurn(state);

            Assert.Equal(SkillFailReason.ConditionNotMet, Check(state, u[0], SeamstressPiece.ObstacleId, 2, 0));

            EndTurn(state); // P1 종료: 수명 2 → 1
            EndTurn(state);
            EndTurn(state); // P1 종료: 수명 0, 제거
            Assert.False(state.Board.GetCell(new Position(0, 2)).HasObstacle);
            Assert.False(state.Board.GetCell(new Position(1, 2)).HasObstacle);
        }

        // 기준 칸 + 옆 1칸, 일자 베기처럼 회전
        [Theory]
        [InlineData(AreaRotation.R0, 3, 2)]
        [InlineData(AreaRotation.R90, 2, 1)]
        [InlineData(AreaRotation.R180, 1, 2)]
        [InlineData(AreaRotation.R270, 2, 3)]
        public void Obstacle_PlacesTwoCells_Rotated(AreaRotation rotation, int x, int y)
        {
            var (state, u) = Game()
                .Place(Team.Player1, 0, 0, With(SeamstressPiece.ObstacleId))
                .Place(Team.Player2, 6, 6)
                .Start();

            var action = new UseSkillAction(u[0], SeamstressPiece.ObstacleId, new Position(2, 2), rotation);
            Assert.Equal(SkillFailReason.None, action.Validate(state));
            action.Execute(state);

            var obstacles = state.Board.AllCells().Where(c => c.HasObstacle).Select(c => c.Position).ToList();
            Assert.Equal(new[] { new Position(2, 2), new Position(x, y) }.OrderBy(p => p.Y).ThenBy(p => p.X), obstacles.OrderBy(p => p.Y).ThenBy(p => p.X));
        }

        // 옆 칸이 벽/점령 칸/유닛/보드 밖이면 그 칸만 건너뛰고 기준 칸에는 세운다
        [Theory]
        [InlineData(2, 2, AreaRotation.R0)]   // (3,2) 벽
        [InlineData(2, 2, AreaRotation.R180)] // (1,2) 점령 칸
        [InlineData(2, 2, AreaRotation.R270)] // (2,3) 유닛
        [InlineData(6, 1, AreaRotation.R0)]   // (7,1) 보드 밖
        public void Obstacle_SkipsUnplaceableSecondCell(int x, int y, AreaRotation rotation)
        {
            var (state, u) = Game()
                .WithMap(".......", ".......", ".......", ".......", ".C.#...", ".......", ".......")
                .Place(Team.Player1, 4, 0, With(SeamstressPiece.ObstacleId))
                .Place(Team.Player2, 2, 3)
                .Start();

            var action = new UseSkillAction(u[0], SeamstressPiece.ObstacleId, new Position(x, y), rotation);
            Assert.Equal(SkillFailReason.None, action.Validate(state));
            action.Execute(state);

            Assert.Equal(new[] { new Position(x, y) }, state.Board.AllCells().Where(c => c.HasObstacle).Select(c => c.Position));
        }

        // 기준 칸으로 벽이나 장애물이 있는 칸은 고를 수 없다. 옆 칸에 다른 장애물이 있으면 그 칸만 건너뛴다
        [Fact]
        public void Obstacle_BaseCannotBeWallOrObstacle_SideSkipsExistingObstacle()
        {
            var (state, u) = Game()
                .WithMap(".......", ".......", ".......", ".......", ".#.....", ".......", ".......")
                .Place(Team.Player1, 0, 0, With(SeamstressPiece.ObstacleId))
                .Place(Team.Player2, 6, 6)
                .Start();
            var existing = new Obstacle(new FieldZone(null, u[1], 99, state.TurnNumber), 4);
            CellEffectSystem.Place(state, new Position(3, 2), existing);

            Assert.Equal(SkillFailReason.InvalidTarget, Check(state, u[0], SeamstressPiece.ObstacleId, 1, 2)); // 벽
            Assert.Equal(SkillFailReason.InvalidTarget, Check(state, u[0], SeamstressPiece.ObstacleId, 3, 2)); // 장애물

            Use(state, u[0], SeamstressPiece.ObstacleId, 2, 2); // 옆 칸 (3,2) 은 기존 장애물

            Assert.NotNull(ObstacleAt(state, 2, 2));
            Assert.Same(existing, ObstacleAt(state, 3, 2));
        }

        #endregion
    }
}
