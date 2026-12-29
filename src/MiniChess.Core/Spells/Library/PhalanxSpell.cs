using MiniChess.Core.Combat;
using MiniChess.Core.Data;
using MiniChess.Core.State;

namespace MiniChess.Core.Spells.Library
{
    /// <summary>방진: 아군 전원에게 보호막을 준다. 다시 쓰면 쌓이지 않고 새 양으로 채운다.</summary>
    public class PhalanxSpell : TeamSpell
    {
        public int Shield { get; }

        public PhalanxSpell(PhalanxSpellData data) : base(SpellIds.Phalanx, "방진", data.ApCost)
        {
            Shield = data.Shield;
        }

        internal override void Apply(SpellContext context)
        {
            foreach (Unit unit in context.Allies())
                DamageSystem.AddShield(context.State, unit, Id, Shield, source: null);
        }
    }
}
