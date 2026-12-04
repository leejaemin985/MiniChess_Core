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
        #region Inquisitor

        private static UnitBaseStats Inquisitor() =>
            TestGame.Stats("inquisitor", skills: new[] { InquisitorPiece.PurifyId, InquisitorPiece.JudgmentId });

        // 정화는 상대 팀이 건 상태를 모두 지운다. 우리 팀이 건 상태는 종류와 상관없이 남는다
        [Fact]
        public void Purify_RemovesEveryStatusAppliedByEnemyTeam_AndKeepsOwnTeams()
        {
            var (state, u) = Game()
                .Place(Team.Player1, 3, 3, Inquisitor())
                .Place(Team.Player1, 3, 4)
                .Place(Team.Player2, 6, 6)
                .Start();
            Statuses.StatusSystem.Apply(state, StatusLibrary.Root(1, blocksExternalMoves: false), u[1], u[2]);
            Statuses.StatusSystem.Apply(state, StatusLibrary.Burn(damagePerTrigger: 1, triggers: 2), u[1], u[2]);
            Statuses.StatusSystem.Apply(state, StatusLibrary.Stunned(1), u[1], u[2]);
            Statuses.StatusSystem.Apply(state, StatusLibrary.DistanceLimit(maxCells: 1, targetTurns: 1), u[1], u[0]);
            Statuses.StatusSystem.Apply(state, StatusLibrary.Guard(2), u[1], u[0]);

            SkillResult result = Use(state, u[0], InquisitorPiece.PurifyId, 3, 4);

            Assert.Equal(new[] { StatusLibrary.DistanceLimitId, StatusLibrary.GuardId }, u[1].Statuses.Select(s => s.Definition.Id));
            Assert.Equal(3, result.Events.OfType<StatusRemovedEvent>().Count(e => e.Reason == StatusRemoveReason.Removed));
        }

        // 대상은 자신을 포함한 아군. 적은 지정할 수 없다
        [Fact]
        public void Purify_TargetsSelfOrAlly_NotEnemy()
        {
            var (state, u) = Game()
                .Place(Team.Player1, 3, 3, Inquisitor())
                .Place(Team.Player2, 3, 4)
                .Start();
            Statuses.StatusSystem.Apply(state, StatusLibrary.Poison(damagePerTrigger: 1, triggers: 2), u[0], u[1]);

            Assert.Equal(SkillFailReason.InvalidTarget, Check(state, u[0], InquisitorPiece.PurifyId, 3, 4));
            Use(state, u[0], InquisitorPiece.PurifyId, 3, 3);
            Assert.Empty(u[0].Statuses);
        }

        // 가까운 적 하나를 뒤로 밀어낸다. 기절은 걸지 않는다
        [Fact]
        public void Judgment_PushesEnemyBack_WithoutStun()
        {
            var (state, u) = Game()
                .Place(Team.Player1, 3, 3, Inquisitor())
                .Place(Team.Player2, 3, 4)
                .Start();

            SkillResult result = Use(state, u[0], InquisitorPiece.JudgmentId, 3, 4);

            Assert.Equal(new Position(3, 6), u[1].Position); // 2칸
            Assert.Null(u[1].FindStatus(StatusLibrary.StunnedId));
            Assert.DoesNotContain(result.Events, e => e is StatusAppliedEvent);
        }

        // 심판은 피해 3 을 준 뒤 밀어낸다
        [Fact]
        public void Judgment_DealsDamage_ThenPushes()
        {
            var (state, u) = Game()
                .Place(Team.Player1, 3, 3, Inquisitor())
                .Place(Team.Player2, 3, 4)
                .Start();

            SkillResult result = Use(state, u[0], InquisitorPiece.JudgmentId, 3, 4);

            Assert.Equal(7, u[1].Stats.CurrentHp);
            Assert.Equal(new Position(3, 6), u[1].Position);
            List<GameEvent> events = result.Events.ToList();
            Assert.True(events.FindIndex(e => e is UnitDamagedEvent) < events.FindIndex(e => e is UnitMovedEvent));
        }

        // 피해로 죽으면 밀기는 일어나지 않는다
        [Fact]
        public void Judgment_KillingBlow_NoPush()
        {
            var (state, u) = Game()
                .Place(Team.Player1, 3, 3, Inquisitor())
                .Place(Team.Player2, 3, 4, TestGame.Stats(hp: 1))
                .Start();

            SkillResult result = Use(state, u[0], InquisitorPiece.JudgmentId, 3, 4);

            Assert.False(u[1].IsAlive);
            Assert.DoesNotContain(result.Events, e => e is UnitMovedEvent);
        }

        // "가까운 적" = 사거리 1(대각선 포함)
        [Fact]
        public void Judgment_OnlyReachesNearbyEnemy()
        {
            var (state, u) = Game()
                .Place(Team.Player1, 3, 3, Inquisitor())
                .Place(Team.Player2, 3, 5)
                .Place(Team.Player2, 4, 4)
                .Start();

            Assert.Equal(SkillFailReason.InvalidTarget, Check(state, u[0], InquisitorPiece.JudgmentId, 3, 5));
            Use(state, u[0], InquisitorPiece.JudgmentId, 4, 4);

            Assert.Equal(new Position(4, 6), u[2].Position); // 대각선은 세로 차이 >= 가로 차이 규칙으로 위쪽
        }

        // 봉인된 아군은 대상이 될 수 없어 정화할 수 없다. 나쁜 상태가 없어도 쓸 수 있다(효과 없음)
        [Fact]
        public void Purify_CannotTargetSealedAlly_AndWorksWithoutBadStatus()
        {
            var (state, u) = Game()
                .Place(Team.Player1, 3, 3, Inquisitor())
                .Place(Team.Player1, 3, 4)
                .Place(Team.Player1, 2, 3)
                .Place(Team.Player2, 6, 6)
                .Start();
            Statuses.StatusSystem.Apply(state, StatusLibrary.Sealed(), u[1], u[3]);

            Assert.Equal(SkillFailReason.InvalidTarget, Check(state, u[0], InquisitorPiece.PurifyId, 3, 4));
            SkillResult result = Use(state, u[0], InquisitorPiece.PurifyId, 2, 3);
            Assert.DoesNotContain(result.Events, e => e is StatusRemovedEvent);
        }

        // 장판이 건 상태는 설치한 쪽 팀이 건 것으로 보므로 정화된다
        [Fact]
        public void Purify_RemovesPoisonPickedUpFromEnemyField()
        {
            var (state, u) = Game()
                .Place(Team.Player1, 3, 3, Inquisitor())
                .Place(Team.Player1, 3, 4)
                .Place(Team.Player2, 6, 6, With(ChemistPiece.PoisonGasId))
                .WithRules(r => r.Ap.StartAp = 6)
                .Start();
            EndTurn(state);
            Use(state, u[2], ChemistPiece.PoisonGasId, 4, 4); // (4..5, 4..5)
            EndTurn(state);

            new MoveAction(u[1], new Position(4, 4)).Execute(state);
            Assert.Equal(Team.Player2, u[1].FindStatus(StatusLibrary.PoisonId).SourceTeam);

            Use(state, u[0], InquisitorPiece.PurifyId, 4, 4);
            Assert.Null(u[1].FindStatus(StatusLibrary.PoisonId));
        }

        #endregion
    }
}
