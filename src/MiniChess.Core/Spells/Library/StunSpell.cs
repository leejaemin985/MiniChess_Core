using MiniChess.Core.Data;
using MiniChess.Core.Statuses;
using MiniChess.Core.Statuses.Library;

namespace MiniChess.Core.Spells.Library
{
    /// <summary>기절: 적 하나에게 기절 상태를 건다.</summary>
    public class StunSpell : UnitSpell
    {
        private readonly StatusDefinition _status;

        public StunSpell(StunSpellData data) : base(SpellIds.Stun, "기절", data.ApCost, targetsEnemy: true)
        {
            _status = StatusLibrary.Stunned(data.TargetTurns);
        }

        internal override void Apply(SpellContext context)
        {
            StatusSystem.Apply(context.State, _status, context.TargetUnit, source: null, context.Team, Id);
        }
    }
}
