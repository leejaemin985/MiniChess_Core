using System.Collections.Generic;
using MiniChess.Core.Common;

namespace MiniChess.Core.Events
{
    /// <summary>플레이어가 스펠을 썼다. 이 이벤트 뒤에 스펠 효과로 인한 이벤트들이 이어진다.</summary>
    public class SpellCastEvent : GameEvent
    {
        public Team Team { get; }
        public string SpellId { get; }

        /// <summary>지정한 칸 전부(지정 순). 지정이 없는 스펠이면 비어 있다.</summary>
        public IReadOnlyList<Position> Targets { get; }

        public SpellCastEvent(Team team, string spellId, IReadOnlyList<Position> targets)
        {
            Team = team;
            SpellId = spellId;
            Targets = targets;
        }
    }
}
