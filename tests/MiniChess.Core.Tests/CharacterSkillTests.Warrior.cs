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
        #region Smash

        [Fact]
        public void WarriorSmash_HitsAdjacentEnemyOnly()
        {
            var (state, u) = Game()
                .Place(Team.Player1, 2, 2, With(WarriorPiece.SmashId))
                .Place(Team.Player2, 3, 3)
                .Place(Team.Player2, 4, 2)
                .Start();

            Assert.Equal(SkillFailReason.InvalidTarget, Check(state, u[0], WarriorPiece.SmashId, 4, 2));

            Use(state, u[0], WarriorPiece.SmashId, 3, 3);

            Assert.Equal(5, u[1].Stats.CurrentHp);
        }

        #endregion

        #region Dash

        [Fact]
        public void Dash_MovesStraight_ThenHitsOnlyTheEnemyDirectlyAhead_AndBasicAttackStaysAvailable()
        {
            var (state, u) = Game()
                .WithRules(r => { r.Ap.MaxAp = 12; r.Ap.StartAp = 12; })
                .Place(Team.Player1, 0, 0, With(WarriorPiece.DashId))
                .Place(Team.Player2, 0, 4) // 전방
                .Place(Team.Player2, 1, 4) // 대각선 앞
                .Start();

            Use(state, u[0], WarriorPiece.DashId, 0, 3);

            Assert.Equal(new Position(0, 3), u[0].Position);
            Assert.Equal(7, u[1].Stats.CurrentHp);
            Assert.Equal(10, u[2].Stats.CurrentHp);
            Assert.Equal(AttackFailReason.None, new AttackAction(u[0], u[1]).Validate(state));
        }

        [Fact]
        public void Dash_WithoutEnemyAhead_JustMoves()
        {
            var (state, u) = Game()
                .Place(Team.Player1, 0, 0, With(WarriorPiece.DashId))
                .Place(Team.Player2, 6, 6)
                .Start();

            SkillResult result = Use(state, u[0], WarriorPiece.DashId, 0, 2);

            Assert.Equal(new Position(0, 2), u[0].Position);
            Assert.DoesNotContain(result.Events, e => e is UnitDamagedEvent);
        }

        [Fact]
        public void Dash_TargetsOnlyStraightClearCellsInRange()
        {
            var (state, u) = Game()
                .Place(Team.Player1, 0, 0, With(WarriorPiece.DashId))
                .Place(Team.Player1, 0, 2)
                .Place(Team.Player2, 6, 6)
                .Start();

            Assert.Equal(SkillFailReason.None, Check(state, u[0], WarriorPiece.DashId, 0, 1));
            Assert.Equal(SkillFailReason.InvalidTarget, Check(state, u[0], WarriorPiece.DashId, 0, 3)); // 유닛에 막힘
            Assert.Equal(SkillFailReason.InvalidTarget, Check(state, u[0], WarriorPiece.DashId, 1, 1)); // 대각선
            Assert.Equal(SkillFailReason.InvalidTarget, Check(state, u[0], WarriorPiece.DashId, 4, 0)); // 사거리 초과
        }

        // 돌진 중 제어기에 걸려도 피해/상태는 받되 도착 지점까지 간다
        [Fact]
        public void Dash_ThroughRootTrap_TakesDamageAndRoot_ButReachesDestination()
        {
            var (state, u) = Game()
                .Place(Team.Player1, 0, 0, With(WarriorPiece.DashId))
                .Place(Team.Player2, 2, 2, With(ChemistPiece.RootTrapId))
                .Place(Team.Player2, 0, 4)
                .Start();
            EndTurn(state);
            Use(state, u[1], ChemistPiece.RootTrapId, 0, 2);
            EndTurn(state);

            Use(state, u[0], WarriorPiece.DashId, 0, 3);

            Assert.Equal(new Position(0, 3), u[0].Position);
            Assert.Equal(6, u[0].Stats.CurrentHp);
            Assert.NotNull(u[0].FindStatus(StatusLibrary.RootId));
            Assert.Equal(7, u[2].Stats.CurrentHp);
            Assert.Equal(MoveFailReason.Rooted, new MoveAction(u[0], new Position(1, 3)).Validate(state)); // 돌진 중 걸린 속박은 이후 행동에 적용
        }

        [Fact]
        public void Dash_DyingOnTheWay_StopsThere_WithoutAttacking()
        {
            var (state, u) = Game()
                .Place(Team.Player1, 0, 0, With(WarriorPiece.DashId, hp: 1))
                .Place(Team.Player1, 6, 0)
                .Place(Team.Player2, 2, 2, With(ChemistPiece.RootTrapId))
                .Place(Team.Player2, 0, 4)
                .Start();
            EndTurn(state);
            Use(state, u[2], ChemistPiece.RootTrapId, 0, 2);
            EndTurn(state);

            Use(state, u[0], WarriorPiece.DashId, 0, 3);

            Assert.False(u[0].IsAlive);
            Assert.Equal(10, u[3].Stats.CurrentHp);
        }

        // 돌진은 이동 제약(속박, 이동 거리 제한)을 무시하고 이동한다. 걸린 속박은 그대로 남는다.
        [Fact]
        public void Dash_IgnoresRootAndDistanceLimit()
        {
            var (state, u) = Game()
                .Place(Team.Player1, 0, 0, With(WarriorPiece.DashId))
                .Place(Team.Player2, 6, 6)
                .Start();

            Statuses.StatusSystem.Apply(state, StatusLibrary.DistanceLimit(maxCells: 1, targetTurns: 1), u[0], u[1]);
            Statuses.StatusSystem.Apply(state, StatusLibrary.Root(targetTurns: 1, blocksExternalMoves: true), u[0], u[1]);
            Assert.Equal(SkillFailReason.None, Check(state, u[0], WarriorPiece.DashId, 0, 3));

            Use(state, u[0], WarriorPiece.DashId, 0, 3);

            Assert.Equal(new Position(0, 3), u[0].Position);
            Assert.NotNull(u[0].FindStatus(StatusLibrary.RootId));
        }

        // 행동 자체를 막는 상태(봉인, 기절)에서는 돌진도 쓸 수 없다
        [Fact]
        public void Dash_BlockedBySealOrStun()
        {
            foreach (Statuses.StatusDefinition blocker in new[] { StatusLibrary.Sealed(), StatusLibrary.Stunned(1) })
            {
                var (state, u) = Game()
                    .Place(Team.Player1, 0, 0, With(WarriorPiece.DashId))
                    .Place(Team.Player2, 6, 6)
                    .Start();

                Statuses.StatusSystem.Apply(state, blocker, u[0], u[1]);

                Assert.Equal(SkillFailReason.BlockedByStatus, Check(state, u[0], WarriorPiece.DashId, 0, 3));
            }
        }

        // 길에 벽이 있으면 그 너머로 돌진할 수 없다. 전방이 아군이나 벽이면 공격 없이 이동만 한다
        [Fact]
        public void Dash_CannotPassWall_AndAllyOrWallAheadIsNotHit()
        {
            var (state, u) = Game()
                .WithMap(".......", ".......", ".......", "......#", ".......", "#......", ".......")
                .WithRules(r => { r.Ap.MaxAp = 12; r.Ap.StartAp = 12; })
                .Place(Team.Player1, 0, 0, With(WarriorPiece.DashId))
                .Place(Team.Player1, 3, 0, With(WarriorPiece.DashId))
                .Place(Team.Player1, 3, 3)
                .Place(Team.Player1, 6, 0, With(WarriorPiece.DashId))
                .Place(Team.Player2, 5, 5)
                .Start();

            Assert.Equal(SkillFailReason.InvalidTarget, Check(state, u[0], WarriorPiece.DashId, 0, 2)); // (0,1) 벽

            SkillResult towardAlly = Use(state, u[1], WarriorPiece.DashId, 3, 2); // 전방 (3,3) 아군
            SkillResult towardWall = Use(state, u[3], WarriorPiece.DashId, 6, 2); // 전방 (6,3) 벽

            Assert.Equal(new Position(3, 2), u[1].Position);
            Assert.Equal(new Position(6, 2), u[3].Position);
            Assert.Equal(10, u[2].Stats.CurrentHp);
            Assert.DoesNotContain(towardAlly.Events, e => e is UnitDamagedEvent);
            Assert.DoesNotContain(towardWall.Events, e => e is UnitDamagedEvent);
        }

        #endregion
    }
}
