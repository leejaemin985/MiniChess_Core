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
        #region Root trap

        [Fact]
        public void RootTrap_StopsEnemyMove_DamagesRoots_AndIsConsumed()
        {
            var (state, u) = Game()
                .Place(Team.Player1, 0, 0, With(ChemistPiece.RootTrapId))
                .Place(Team.Player2, 0, 4)
                .Start();

            Use(state, u[0], ChemistPiece.RootTrapId, 0, 2);
            EndTurn(state);

            MovementResult move = new MoveAction(u[1], new Position(0, 1)).Execute(state);

            Assert.Equal(new Position(0, 2), move.StoppedAt);
            Assert.Equal(6, u[1].Stats.CurrentHp);
            Assert.NotNull(u[1].FindStatus(StatusLibrary.RootId));
            Assert.Null(state.Board.GetCell(new Position(0, 2)).GetEffect(CellEffectLayer.Trap));
            Assert.Equal(MoveFailReason.Rooted, new MoveAction(u[1], new Position(1, 2)).Validate(state));
        }

        // 덫 피해는 장판 피해로 분류한다. 유닛이나 장애물이 있는 칸은 덫 대상으로 지정할 수 없다
        [Fact]
        public void RootTrap_DamageIsAreaType_AndCannotTargetOccupiedCells()
        {
            var (state, u) = Game()
                .Place(Team.Player1, 0, 0, With(ChemistPiece.RootTrapId))
                .Place(Team.Player2, 0, 4)
                .Place(Team.Player1, 1, 1)
                .Start();
            CellEffectSystem.Place(state, new Position(2, 0), new Obstacle(new FieldZone(SeamstressPiece.ObstacleId, u[0], 99, state.TurnNumber), 4));

            Assert.Equal(SkillFailReason.InvalidTarget, Check(state, u[0], ChemistPiece.RootTrapId, 1, 1)); // 유닛
            Assert.Equal(SkillFailReason.InvalidTarget, Check(state, u[0], ChemistPiece.RootTrapId, 2, 0)); // 장애물
            Use(state, u[0], ChemistPiece.RootTrapId, 0, 2);
            EndTurn(state);
            new MoveAction(u[1], new Position(0, 1)).Execute(state);

            Assert.Contains(state.Events.All, e => e is UnitDamagedEvent d && d.TargetId == u[1].Id && d.Type == DamageType.Area);
        }

        // 자기 턴에 덫을 밟으면 남은 턴 + 다음 자기 턴까지 속박 (부여 턴 종료는 세지 않음)
        [Fact]
        public void RootTrap_TriggeredOnOwnTurn_RootsThroughNextOwnTurn()
        {
            var (state, u) = Game()
                .Place(Team.Player1, 0, 0, With(ChemistPiece.RootTrapId))
                .Place(Team.Player2, 0, 4)
                .Start();
            Use(state, u[0], ChemistPiece.RootTrapId, 0, 2);
            EndTurn(state);
            new MoveAction(u[1], new Position(0, 1)).Execute(state);

            EndTurn(state); // P2 종료 (부여 턴, 세지 않음)
            EndTurn(state); // P1 종료
            Assert.Equal(MoveFailReason.Rooted, new MoveAction(u[1], new Position(1, 2)).Validate(state));

            EndTurn(state); // P2 종료: 만료
            EndTurn(state);
            Assert.Equal(MoveFailReason.None, new MoveAction(u[1], new Position(1, 2)).Validate(state));
        }

        [Fact]
        public void RootTrap_IsNotTriggeredByAllies()
        {
            var (state, u) = Game()
                .WithRules(r => r.Ap.StartAp = 6)
                .Place(Team.Player1, 0, 0, With(ChemistPiece.RootTrapId))
                .Place(Team.Player1, 1, 4)
                .Start();
            Use(state, u[0], ChemistPiece.RootTrapId, 1, 2);

            MovementResult move = new MoveAction(u[1], new Position(1, 1)).Execute(state);

            Assert.Equal(new Position(1, 1), move.StoppedAt);
            Assert.NotNull(state.Board.GetCell(new Position(1, 2)).GetEffect(CellEffectLayer.Trap));
        }

        // 점령 칸에는 덫을 놓을 수 없다(지정 단계에서 제외)
        [Fact]
        public void RootTrap_CannotTargetCaptureTile()
        {
            var (state, u) = Game()
                .WithMap(".......", ".......", ".......", ".......", "C......", ".......", ".......")
                .Place(Team.Player1, 0, 0, With(ChemistPiece.RootTrapId))
                .Start();

            Assert.Equal(SkillFailReason.InvalidTarget, Check(state, u[0], ChemistPiece.RootTrapId, 0, 2));
            Assert.DoesNotContain(new Position(0, 2), SkillQueries.GetValidTargets(state, u[0], ChemistPiece.RootTrapId));
        }

        [Fact]
        public void RootTrap_RespectsMaxActive_AndExpiresAfterLifetime()
        {
            var (state, u) = Game()
                .Place(Team.Player1, 3, 3, With(ChemistPiece.RootTrapId))
                .Place(Team.Player2, 6, 6)
                .Start();

            Use(state, u[0], ChemistPiece.RootTrapId, 3, 5); // 턴 1
            EndTurn(state); EndTurn(state);
            Use(state, u[0], ChemistPiece.RootTrapId, 3, 1); // 턴 3
            EndTurn(state); EndTurn(state);

            Assert.Equal(SkillFailReason.ConditionNotMet, Check(state, u[0], ChemistPiece.RootTrapId, 5, 3)); // 턴 5: 최대 2개

            // 첫 덫(수명 3): 턴 3, 5, 7 의 P1 종료에 감소 → 턴 7 종료에 만료
            EndTurn(state); EndTurn(state);
            Assert.NotNull(state.Board.GetCell(new Position(3, 5)).GetEffect(CellEffectLayer.Trap));
            EndTurn(state);
            Assert.Null(state.Board.GetCell(new Position(3, 5)).GetEffect(CellEffectLayer.Trap));
            Assert.Contains(state.Events.All, e => e is CellEffectRemovedEvent r && r.Reason == CellEffectRemoveReason.Expired);
        }

        #endregion

        #region Poison gas

        // 독 장판은 피해가 없고, 설치 순간 범위 안의 적을 중독시킨다. 중독은 화상과 같은 시점에 1 × 2턴
        [Fact]
        public void PoisonGas_PoisonsEnemiesInAreaOnPlacement_ZoneItselfDealsNoDamage()
        {
            var (state, u) = Game()
                .Place(Team.Player1, 0, 0, With(ChemistPiece.PoisonGasId))
                .Place(Team.Player2, 3, 3)
                .Start();

            SkillResult result = Use(state, u[0], ChemistPiece.PoisonGasId, 2, 2);
            Assert.Equal(
                new[] { new Position(2, 2), new Position(3, 2), new Position(2, 3), new Position(3, 3) }.ToHashSet(),
                result.AffectedCells.ToHashSet());
            Assert.NotNull(u[1].FindStatus(StatusLibrary.PoisonId));

            EndTurn(state); // P1 종료: 적 소유자 턴 아님
            Assert.Equal(10, u[1].Stats.CurrentHp);
            EndTurn(state); // P2 종료: 중독 1
            Assert.Equal(9, u[1].Stats.CurrentHp);
            Assert.Equal(SkillFailReason.ConditionNotMet, Check(state, u[0], ChemistPiece.PoisonGasId, 0, 2));
            EndTurn(state); // P1 종료: 장판 수명 2 → 1
            EndTurn(state); // P2 종료: 중독 2. 장판 위에 머물러 다시 걸림(남은 횟수 갱신)
            Assert.Equal(8, u[1].Stats.CurrentHp);
            Assert.Equal(2, u[1].FindStatus(StatusLibrary.PoisonId).Remaining);
            EndTurn(state); // P1 종료: 장판 수명 0, 전체 제거
            Assert.Null(state.Board.GetCell(new Position(2, 2)).GetEffect(CellEffectLayer.AreaEffect));
            EndTurn(state); // P2 종료: 마지막 갱신분 1회째
            EndTurn(state);
            EndTurn(state); // P2 종료: 2회째, 만료
            Assert.Equal(6, u[1].Stats.CurrentHp);
            Assert.Null(u[1].FindStatus(StatusLibrary.PoisonId));
            Assert.Equal(SkillFailReason.None, Check(state, u[0], ChemistPiece.PoisonGasId, 0, 2));
        }

        // 모든 범위기는 모양과 무관하게 회전 가능. 2×2 독가스는 기준점(모서리)을 중심으로 돈다.
        [Fact]
        public void PoisonGas_RotatesAroundAnchorCorner()
        {
            var (state, u) = Game()
                .Place(Team.Player1, 0, 0, With(ChemistPiece.PoisonGasId))
                .Place(Team.Player2, 6, 6)
                .Start();

            Assert.True(SkillQueries.CanRotate(state, ChemistPiece.PoisonGasId));

            SkillResult result = new UseSkillAction(u[0], ChemistPiece.PoisonGasId, new Position(2, 2), AreaRotation.R180).Execute(state);
            Assert.Equal(
                new[] { new Position(2, 2), new Position(1, 2), new Position(2, 1), new Position(1, 1) }.ToHashSet(),
                result.AffectedCells.ToHashSet());
        }

        // 독 장판을 지나가기만 해도 중독. 걸린 그 턴은 세지 않는다(화상과 동일)
        [Fact]
        public void PoisonGas_EnemyPassingThroughGetsPoisoned_AllyDoesNot()
        {
            var (state, u) = Game()
                .WithRules(r => r.Ap.StartAp = 6)
                .Place(Team.Player1, 0, 0, With(ChemistPiece.PoisonGasId))
                .Place(Team.Player1, 3, 4)
                .Place(Team.Player2, 2, 1)
                .Start();
            Use(state, u[0], ChemistPiece.PoisonGasId, 2, 2);
            new MoveAction(u[1], new Position(3, 1)).Execute(state);
            EndTurn(state);

            new MoveAction(u[2], new Position(2, 4)).Execute(state); // (2,2), (2,3) 통과
            EndTurn(state); // 걸린 턴의 종료: 피해 없음

            Assert.Null(u[1].FindStatus(StatusLibrary.PoisonId));
            Assert.NotNull(u[2].FindStatus(StatusLibrary.PoisonId));
            Assert.Equal(10, u[2].Stats.CurrentHp);

            EndTurn(state);
            EndTurn(state);
            Assert.Equal(9, u[2].Stats.CurrentHp);
        }

        // 독 장판 위에 머무는 적은 자기 턴 종료(장판 단계)마다 다시 중독된다. 정화로 지워져도 계속 서 있으면 다시 걸린다
        [Fact]
        public void PoisonGas_EnemyStayingAfterPurify_GetsPoisonedAgainAtTurnEnd()
        {
            var (state, u) = Game()
                .Place(Team.Player1, 0, 0, With(ChemistPiece.PoisonGasId))
                .Place(Team.Player2, 3, 3, Inquisitor())
                .Start();
            Use(state, u[0], ChemistPiece.PoisonGasId, 2, 2);
            EndTurn(state);

            Use(state, u[1], InquisitorPiece.PurifyId, 3, 3); // 자기 정화
            Assert.Null(u[1].FindStatus(StatusLibrary.PoisonId));

            EndTurn(state); // P2 종료: DoT 단계엔 중독 없음 → 장판 단계에 다시 걸림
            Assert.Equal(10, u[1].Stats.CurrentHp);
            Assert.Equal(2, u[1].FindStatus(StatusLibrary.PoisonId).Remaining);

            EndTurn(state);
            EndTurn(state); // P2 종료: 다시 걸린 중독 1회
            Assert.Equal(9, u[1].Stats.CurrentHp);
        }

        // 중독 상태로 독 장판 위에 머물면 매 턴 남은 횟수가 갱신되고, 떠나면 갱신이 멈춘다
        [Fact]
        public void PoisonGas_PoisonedEnemyStaying_RefreshesEachTurn_StopsAfterLeaving()
        {
            var (state, u) = Game()
                .WithRules(r => r.Ap.StartAp = 6)
                .Place(Team.Player1, 0, 0, With(ChemistPiece.PoisonGasId))
                .Place(Team.Player2, 3, 3)
                .Start();
            Use(state, u[0], ChemistPiece.PoisonGasId, 2, 2);
            EndTurn(state);

            EndTurn(state); // P2 종료: 중독 1 → 장판 단계 갱신(그 턴 감소 없음)
            Assert.Equal(9, u[1].Stats.CurrentHp);
            Assert.Equal(2, u[1].FindStatus(StatusLibrary.PoisonId).Remaining);

            EndTurn(state);
            new MoveAction(u[1], new Position(4, 3)).Execute(state); // 장판 밖으로
            EndTurn(state); // P2 종료: 중독 1, 갱신 없이 감소
            Assert.Equal(8, u[1].Stats.CurrentHp);
            Assert.Equal(1, u[1].FindStatus(StatusLibrary.PoisonId).Remaining);
        }

        // 이미 중독된 유닛이 장판 칸을 다시 밟아도 예정된 이번 턴 DoT가 밀리면 안 된다.
        [Theory]
        [InlineData(2, 2)] // 장판 안에서 이동: 턴 종료 장판 단계에서 남은 횟수 갱신
        [InlineData(1, 1)] // 장판을 지나 밖으로 이동: 이번 피해 후 남은 횟수 감소
        public void PoisonGas_AlreadyPoisoned_MovingThroughField_DoesNotPostponeDamage(int destinationX, int remaining)
        {
            var (state, u) = Game()
                .Place(Team.Player1, 0, 0, With(ChemistPiece.PoisonGasId))
                .Place(Team.Player2, 3, 3)
                .Start();
            Use(state, u[0], ChemistPiece.PoisonGasId, 2, 2);
            EndTurn(state);

            var move = new MoveAction(u[1], new Position(destinationX, 3));
            Assert.Equal(MoveFailReason.None, move.Validate(state));
            move.Execute(state);
            EndTurn(state);

            Assert.Equal(9, u[1].Stats.CurrentHp);
            Assert.Equal(remaining, u[1].FindStatus(StatusLibrary.PoisonId).Remaining);
            var damaged = Assert.Single(state.Events.All.OfType<UnitDamagedEvent>());
            Assert.Equal(u[1].Id, damaged.TargetId);
            Assert.Equal(DamageType.DoT, damaged.Type);
            Assert.Equal(1, damaged.AppliedAmount);
        }

        [Fact]
        public void PoisonGas_MovingInsideEveryTurn_StillTakesDamageEveryTurn()
        {
            var (state, u) = Game()
                .Place(Team.Player1, 0, 0, With(ChemistPiece.PoisonGasId))
                .Place(Team.Player2, 3, 3)
                .Start();
            Use(state, u[0], ChemistPiece.PoisonGasId, 2, 2);
            EndTurn(state);

            for (int turn = 0; turn < 2; turn++)
            {
                var move = new MoveAction(u[1], new Position(turn == 0 ? 2 : 3, 3));
                Assert.Equal(MoveFailReason.None, move.Validate(state));
                move.Execute(state);
                EndTurn(state);

                Assert.Equal(9 - turn, u[1].Stats.CurrentHp);
                Assert.Equal(2, u[1].FindStatus(StatusLibrary.PoisonId).Remaining);
                if (turn == 0) EndTurn(state);
            }
            Assert.Equal(2, state.Events.All.OfType<UnitDamagedEvent>().Count(e => e.Type == DamageType.DoT));
        }

        // 아군은 독 장판 위에 머물러도 중독되지 않는다
        [Fact]
        public void PoisonGas_AllyStaying_NeverPoisoned()
        {
            var (state, u) = Game()
                .Place(Team.Player1, 0, 0, With(ChemistPiece.PoisonGasId))
                .Place(Team.Player1, 2, 2)
                .Place(Team.Player2, 6, 6)
                .Start();
            Use(state, u[0], ChemistPiece.PoisonGasId, 2, 2);
            EndTurn(state);
            EndTurn(state);
            EndTurn(state);

            Assert.Null(u[1].FindStatus(StatusLibrary.PoisonId));
        }

        // 3×3 회복 초원 일부에 독가스를 깔면 겹치는 칸의 회복 초원만 교체된다
        [Fact]
        public void PoisonGas_OverwritesOverlappingMeadowTiles_RestExpireWithTheirZone()
        {
            var (state, u) = Game()
                .Place(Team.Player1, 1, 1, With(GardenerPiece.HealingMeadowId))
                .Place(Team.Player1, 5, 5, With(ChemistPiece.PoisonGasId))
                .Place(Team.Player2, 6, 0)
                .Start();
            Use(state, u[0], GardenerPiece.HealingMeadowId, 1, 1); // (0..2, 0..2)
            EndTurn(state); EndTurn(state);

            Use(state, u[1], ChemistPiece.PoisonGasId, 2, 2); // (2..3, 2..3)

            Assert.IsType<PoisonField>(state.Board.GetCell(new Position(2, 2)).GetEffect(CellEffectLayer.AreaEffect));
            Assert.IsType<HealField>(state.Board.GetCell(new Position(0, 0)).GetEffect(CellEffectLayer.AreaEffect));
            Assert.IsType<HealField>(state.Board.GetCell(new Position(2, 1)).GetEffect(CellEffectLayer.AreaEffect));

            // 남은 초원 칸은 처음 구역의 수명대로 함께 사라진다(턴 3, 5 의 P1 종료). 나중에 깐 독가스는 남는다
            EndTurn(state); EndTurn(state);
            Assert.IsType<HealField>(state.Board.GetCell(new Position(0, 0)).GetEffect(CellEffectLayer.AreaEffect));
            EndTurn(state);
            Assert.Null(state.Board.GetCell(new Position(0, 0)).GetEffect(CellEffectLayer.AreaEffect));
            Assert.Null(state.Board.GetCell(new Position(2, 1)).GetEffect(CellEffectLayer.AreaEffect));
            Assert.IsType<PoisonField>(state.Board.GetCell(new Position(2, 2)).GetEffect(CellEffectLayer.AreaEffect));
        }

        #endregion
    }
}
