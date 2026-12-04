using MiniChess.Core.Actions;
using MiniChess.Core.Combat;
using MiniChess.Core.Common;
using MiniChess.Core.Effects;
using MiniChess.Core.Events;
using MiniChess.Core.State;
using MiniChess.Core.Tests.Support;
using MiniChess.Core.Turns;
using Xunit;

namespace MiniChess.Core.Tests
{
    public class CellEffectTests
    {
        private static readonly string[] CaptureMap =
        {
            ".......",
            ".......",
            ".......",
            "...C...",
            ".......",
            ".......",
            ".......",
        };

        private static readonly Position Center = new(3, 3);

        // 같은 칸에 장판을 새로 깔면 기존 장판은 교체된다(예: 회복 초원 위 독가스)
        [Fact]
        public void AreaEffect_OverwritesExistingAreaEffectOnSameTile()
        {
            var (state, _) = new TestGame().Place(Team.Player1, 0, 0).Start();
            var heal = new TestCellEffect { Layer = CellEffectLayer.AreaEffect };
            var gas = new TestCellEffect { Layer = CellEffectLayer.AreaEffect };
            CellEffectSystem.Place(state, new Position(2, 2), heal);

            CellEffectSystem.Place(state, new Position(2, 2), gas);

            Assert.Same(gas, state.Board.GetCell(new Position(2, 2)).GetEffect(CellEffectLayer.AreaEffect));
            var removed = state.Events.All.OfType<CellEffectRemovedEvent>().Single();
            Assert.Equal(heal.Kind, removed.Kind);
            Assert.Equal(CellEffectRemoveReason.Replaced, removed.Reason);
        }

        // 덫과 장판은 층이 달라 한 칸에 함께 있을 수 있다
        [Fact]
        public void TrapAndAreaEffect_Coexist()
        {
            var (state, _) = new TestGame().Place(Team.Player1, 0, 0).Start();
            var area = new TestCellEffect { Layer = CellEffectLayer.AreaEffect };
            var trap = new TestCellEffect { Layer = CellEffectLayer.Trap };

            CellEffectSystem.Place(state, new Position(2, 2), area);
            CellEffectSystem.Place(state, new Position(2, 2), trap);

            BoardCell cell = state.Board.GetCell(new Position(2, 2));
            Assert.Same(area, cell.GetEffect(CellEffectLayer.AreaEffect));
            Assert.Same(trap, cell.GetEffect(CellEffectLayer.Trap));
        }

        // 점령 칸에는 덫을 놓을 수 없다
        [Fact]
        public void Trap_OnCaptureTile_IsRejected()
        {
            var (state, _) = new TestGame().WithMap(CaptureMap).Place(Team.Player1, 0, 0).Start();

            CellEffectPlaceFailReason reason = CellEffectSystem.Place(state, Center, new TestCellEffect { Layer = CellEffectLayer.Trap });

            Assert.Equal(CellEffectPlaceFailReason.CaptureTileRestricted, reason);
            Assert.Null(state.Board.GetCell(Center).GetEffect(CellEffectLayer.Trap));
        }

        // 점령 칸에도 장판(회복, 독가스, 화염)은 깔 수 있다
        [Fact]
        public void AreaEffect_OnCaptureTile_IsAllowed()
        {
            var (state, _) = new TestGame().WithMap(CaptureMap).Place(Team.Player1, 0, 0).Start();

            CellEffectPlaceFailReason reason = CellEffectSystem.Place(state, Center, new TestCellEffect { Layer = CellEffectLayer.AreaEffect });

            Assert.Equal(CellEffectPlaceFailReason.None, reason);
        }

        [Fact]
        public void Effect_OnWall_IsRejected()
        {
            var (state, _) = new TestGame()
                .WithMap(".......", ".......", ".......", ".......", ".......", ".......", "..#....")
                .Place(Team.Player1, 0, 0)
                .Start();

            Assert.Equal(CellEffectPlaceFailReason.Wall,
                CellEffectSystem.Place(state, new Position(2, 0), new TestCellEffect { Layer = CellEffectLayer.AreaEffect }));
        }

        // 턴 시작형 장판(회복 초원)은 지정한 Turn Start 에만 발동하고 턴 종료에는 발동하지 않는다
        [Fact]
        public void TurnStartHealField_HealsOnlyAtOwnersTurnStart()
        {
            var (state, u) = new TestGame()
                .Place(Team.Player1, 0, 0, TestGame.Stats(hp: 10))
                .Place(Team.Player2, 6, 6)
                .Start();
            DamageSystem.Apply(state, new DamageRequest(null, u[0], 5, DamageType.Direct));
            var field = new TestTurnCellEffect
            {
                Step = TurnStep.StartPositiveEffects,
                OnStep = c => DamageSystem.Heal(c.State, null, c.Cell.Occupant, 1),
            };
            CellEffectSystem.Place(state, new Position(0, 0), field);

            new EndTurnAction(Team.Player1).Execute(state); // Player1 종료, Player2 시작
            Assert.Equal(5, u[0].Stats.CurrentHp);

            new EndTurnAction(Team.Player2).Execute(state); // Player2 종료, Player1 시작 → 회복
            Assert.Equal(6, u[0].Stats.CurrentHp);
            Assert.Equal(new[] { (TurnStep.StartPositiveEffects, Team.Player1) }, field.Calls);
        }

        // 단계 사이의 순서는 TurnOrderTests 가 본다
        [Fact]
        public void EndAreaEffect_RunsOnceAtItsStep_OnOccupantOwnersTurnEnd()
        {
            var (state, u) = new TestGame().Place(Team.Player1, 0, 0).Place(Team.Player2, 6, 6).Start();
            var area = new TestTurnCellEffect { Step = TurnStep.EndAreaEffects };
            CellEffectSystem.Place(state, new Position(0, 0), area);

            new EndTurnAction(Team.Player1).Execute(state);

            Assert.Equal(new[] { (TurnStep.EndAreaEffects, Team.Player1) }, area.Calls);
        }
    }
}
