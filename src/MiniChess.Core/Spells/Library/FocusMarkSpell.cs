using MiniChess.Core.Data;
using MiniChess.Core.Statuses;
using MiniChess.Core.Statuses.Library;

namespace MiniChess.Core.Spells.Library
{
    /// <summary>집중 표식: 이번 턴 동안 적 하나가 받는 직접 피해를 한 건마다 늘린다.</summary>
    public class FocusMarkSpell : UnitSpell
    {
        private readonly StatusDefinition _status;

        public FocusMarkSpell(FocusMarkSpellData data) : base(SpellIds.FocusMark, "집중 표식", data.ApCost, targetsEnemy: true)
        {
            _status = StatusLibrary.FocusMark(data.BonusDamage);
        }

        internal override void Apply(SpellContext context)
        {
            StatusSystem.Apply(context.State, _status, context.TargetUnit, source: null, context.Team, Id);
        }
    }
}
