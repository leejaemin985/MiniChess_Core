using System.Collections.Generic;
using System.Linq;
using MiniChess.Core.Common;
using MiniChess.Core.State;

namespace MiniChess.Core.Spells
{
    /// <summary>스펠 실행 한 번의 정보. 스펠은 유닛이 아니라 플레이어가 쓰므로 시전 유닛이 없고 팀만 있다.</summary>
    public class SpellContext
    {
        public GameState State { get; }
        public Team Team { get; }

        /// <summary>지정한 칸 전부(지정 순). 대상을 지정하지 않는 스펠이면 비어 있다.</summary>
        public IReadOnlyList<Position> Targets { get; }

        internal SpellContext(GameState state, Team team, IReadOnlyList<Position> targets)
        {
            State = state;
            Team = team;
            Targets = targets;
        }

        /// <summary>첫 번째로 지정한 칸의 유닛.</summary>
        public Unit TargetUnit => State.Board.GetLivingUnit(Targets[0]);

        /// <summary>스펠을 쓴 팀의 보드 위 유닛(소환물 포함). 대상으로 지정할 수 없는 유닛(봉인)은 뺀다.</summary>
        public List<Unit> Allies()
        {
            return SpellDefinition.UnitsOf(State, Team).ToList();
        }
    }
}
