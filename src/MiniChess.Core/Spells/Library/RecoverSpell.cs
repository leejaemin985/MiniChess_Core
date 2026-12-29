using MiniChess.Core.Combat;
using MiniChess.Core.Data;
using MiniChess.Core.Skills.Effects;
using MiniChess.Core.State;

namespace MiniChess.Core.Spells.Library
{
    /// <summary>회복: 아군 하나에게서 상대 팀이 건 상태를 모두 지우고 체력을 회복한다.</summary>
    public class RecoverSpell : UnitSpell
    {
        public int HealAmount { get; }

        public RecoverSpell(RecoverSpellData data) : base(SpellIds.Recover, "회복", data.ApCost, targetsEnemy: false)
        {
            HealAmount = data.Heal;
        }

        internal override void Apply(SpellContext context)
        {
            Unit target = context.TargetUnit;
            CleanseEffect.Cleanse(context.State, target);
            DamageSystem.Heal(context.State, null, target, HealAmount);
        }
    }
}
