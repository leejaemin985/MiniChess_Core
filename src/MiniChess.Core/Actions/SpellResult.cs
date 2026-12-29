using System.Collections.Generic;
using MiniChess.Core.Common;
using MiniChess.Core.Events;
using MiniChess.Core.Spells;

namespace MiniChess.Core.Actions
{
    public class SpellResult
    {
        public Team Team { get; }
        public SpellDefinition Spell { get; }
        public IReadOnlyList<Position> Targets { get; }

        /// <summary>이 스펠로 발생한 이벤트.</summary>
        public IReadOnlyList<GameEvent> Events { get; }

        public SpellResult(Team team, SpellDefinition spell, IReadOnlyList<Position> targets, IReadOnlyList<GameEvent> events)
        {
            Team = team;
            Spell = spell;
            Targets = targets;
            Events = events;
        }
    }
}
