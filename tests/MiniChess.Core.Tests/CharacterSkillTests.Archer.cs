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
        #region Aimed shot

        [Fact]
        public void ArcherAimedShot_ReachesItsRange()
        {
            var (state, u) = Game()
                .Place(Team.Player1, 0, 0, With(ArcherPiece.AimedShotId))
                .Place(Team.Player2, 5, 5)
                .Place(Team.Player2, 6, 6)
                .Start();

            Assert.Equal(SkillFailReason.InvalidTarget, Check(state, u[0], ArcherPiece.AimedShotId, 6, 6));

            Use(state, u[0], ArcherPiece.AimedShotId, 5, 5);

            Assert.Equal(7, u[1].Stats.CurrentHp);
        }

        #endregion

        #region Bola

        // 볼라 대상이 이동 명령을 나눠 써도 칸 수가 누적 합산되어 우회할 수 없다
        [Fact]
        public void Bola_Damages_AndLimitsAccumulatedVoluntaryMovesOnTargetsNextTurn()
        {
            var (state, u) = Game()
                .Place(Team.Player1, 0, 0, With(ArcherPiece.BolaId))
                .Place(Team.Player2, 2, 2, TestGame.Stats(hp: 10))
                .Start();

            Use(state, u[0], ArcherPiece.BolaId, 2, 2);
            Assert.Equal(9, u[1].Stats.CurrentHp);
            EndTurn(state);

            // 프리셋 누적 1칸: 2칸 이동은 막히고, 1칸 이동 뒤에는 추가 1칸도 막힌다.
            Assert.Equal(MoveFailReason.DistanceLimited, new MoveAction(u[1], new Position(2, 4)).Validate(state));
            Assert.Equal(MoveFailReason.None, new MoveAction(u[1], new Position(2, 3)).Validate(state));
            new MoveAction(u[1], new Position(2, 3)).Execute(state);
            Assert.Equal(MoveFailReason.DistanceLimited, new MoveAction(u[1], new Position(2, 4)).Validate(state));
        }

        [Fact]
        public void Bola_DoesNotLimitExternalMoves()
        {
            var (state, u) = Game()
                .Place(Team.Player1, 0, 0, With(ArcherPiece.BolaId))
                .Place(Team.Player2, 2, 2)
                .Start();
            Use(state, u[0], ArcherPiece.BolaId, 2, 2);
            EndTurn(state); // 제한이 걸리는 대상의 턴

            MovementResult result = Knockback.PushToward(state, u[1], u[0], (1, 0), 3);

            Assert.Equal(3, result.CellsMoved);
            Assert.Equal(new Position(5, 2), u[1].Position);
        }

        [Fact]
        public void Bola_ExpiresAfterTargetsNextTurn()
        {
            var (state, u) = Game()
                .Place(Team.Player1, 0, 0, With(ArcherPiece.BolaId))
                .Place(Team.Player2, 2, 2)
                .Start();
            Use(state, u[0], ArcherPiece.BolaId, 2, 2);
            EndTurn(state); // P1 종료 → P2 턴: 제한 중
            Assert.NotNull(u[1].FindStatus(StatusLibrary.DistanceLimitId));

            EndTurn(state); // P2 종료: 1 감소 → 해제
            EndTurn(state); // P1 종료 → P2 턴

            Assert.Null(u[1].FindStatus(StatusLibrary.DistanceLimitId));
            Assert.Equal(MoveFailReason.None, new MoveAction(u[1], new Position(2, 5)).Validate(state));
        }

        [Fact]
        // 이동 제한은 출처별. 다른 궁수의 볼라는 따로 걸린다(효과는 겹쳐도 한 번)
        public void Bola_FromOtherCaster_StacksSeparately()
        {
            var (state, u) = Game()
                .Place(Team.Player1, 0, 0, With(ArcherPiece.BolaId))
                .Place(Team.Player1, 0, 1, With(ArcherPiece.BolaId))
                .Place(Team.Player2, 2, 2, TestGame.Stats(hp: 10))
                .Start();
            state.GetPlayer(Team.Player1).Ap.Recover(6);

            Use(state, u[0], ArcherPiece.BolaId, 2, 2);
            Use(state, u[1], ArcherPiece.BolaId, 2, 2);

            Assert.Equal(
                new[] { u[0], u[1] },
                u[2].Statuses.Where(s => s.Definition.Id == StatusLibrary.DistanceLimitId).Select(s => s.Source));
        }

        // 볼라의 이동 거리 제한은 속박과 따로 함께 걸린다
        [Fact]
        public void Bola_CoexistsWithRoot()
        {
            var (state, u) = Game()
                .Place(Team.Player1, 0, 0, With(ArcherPiece.BolaId))
                .Place(Team.Player2, 2, 2)
                .Start();
            Statuses.StatusSystem.Apply(state, StatusLibrary.Root(1, false), u[1], u[0]);

            Use(state, u[0], ArcherPiece.BolaId, 2, 2);

            Assert.NotNull(u[1].FindStatus(StatusLibrary.RootId));
            Assert.NotNull(u[1].FindStatus(StatusLibrary.DistanceLimitId));
        }

        #endregion
    }
}
