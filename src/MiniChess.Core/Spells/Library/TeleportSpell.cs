using System;
using System.Collections.Generic;
using System.Linq;
using MiniChess.Core.Common;
using MiniChess.Core.Data;
using MiniChess.Core.Movement;
using MiniChess.Core.State;

namespace MiniChess.Core.Spells.Library
{
    /// <summary>
    /// 순간이동: 아군 하나를 보드의 빈 칸 어디로든 옮긴다. 지정은 아군 → 도착 칸 순이다.
    /// 유닛이 스스로 움직인 것이 아니라 외부 이동이라 기절, 설치 중인 유닛도 옮긴다(속박은 속박의 외부 이동 정책을 따른다).
    /// 도착 칸의 칸 효과(덫 등)와 토큰은 발동한다.
    /// </summary>
    public class TeleportSpell : SpellDefinition
    {
        public override int TargetCount => 2;

        public TeleportSpell(TeleportSpellData data) : base(SpellIds.Teleport, "순간이동", data.ApCost)
        {
        }

        public override IReadOnlyList<Position> GetCandidates(GameState state, Team team, IReadOnlyList<Position> chosen)
        {
            switch (chosen.Count)
            {
                case 0:
                    return UnitsOf(state, team)
                        .Where(unit => MovementControl.IsAllowedByStatuses(state, unit, initiator: null, MoveKind.Warp))
                        .Select(unit => unit.Position.Value)
                        .ToList();
                case 1:
                    return state.Board.AllCells()
                        .Select(cell => cell.Position)
                        .Where(state.Board.CanPlace)
                        .ToList();
                default:
                    return Array.Empty<Position>();
            }
        }

        internal override void Apply(SpellContext context)
        {
            MovementResolver.Resolve(context.State, context.TargetUnit, initiator: null, MoveKind.Warp, new[] { context.Targets[1] });
        }
    }
}
