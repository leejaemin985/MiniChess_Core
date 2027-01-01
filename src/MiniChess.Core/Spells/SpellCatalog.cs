using System;
using System.Collections.Generic;
using System.Linq;
using MiniChess.Core.Data;
using MiniChess.Core.Spells.Library;

namespace MiniChess.Core.Spells
{
    /// <summary>한 경기에서 고를 수 있는 스펠. 스펠 규칙(SpellRuleData)의 수치로 만든다.</summary>
    public class SpellCatalog
    {
        public static readonly SpellCatalog Empty = new SpellCatalog(Array.Empty<SpellDefinition>());

        /// <summary>모든 스펠(화면에 보이는 순서).</summary>
        public IReadOnlyList<SpellDefinition> All { get; }

        private SpellCatalog(IReadOnlyList<SpellDefinition> spells)
        {
            All = spells;
        }

        /// <summary>규칙이 없으면(null) 스펠이 없는 경기다. ids 를 주면 그 스펠만 넣는다(모르는 Id 는 무시한다).</summary>
        public static SpellCatalog Create(SpellRuleData rule, IReadOnlyCollection<string> ids = null)
        {
            if (rule == null)
                return Empty;

            var spells = new SpellDefinition[]
            {
                new StunSpell(rule.Stun),
                new EndureSpell(rule.Endure),
                new RecoverSpell(rule.Recover),
                new TeleportSpell(rule.Teleport),
                new FocusMarkSpell(rule.FocusMark),
                new PhalanxSpell(rule.Phalanx),
            };
            return new SpellCatalog(ids == null ? spells : spells.Where(spell => ids.Contains(spell.Id)).ToArray());
        }

        /// <summary>Id 의 스펠. 없으면 null.</summary>
        public SpellDefinition Find(string id)
        {
            return All.FirstOrDefault(spell => spell.Id == id);
        }
    }
}
