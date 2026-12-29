using System.Collections.Generic;
using MiniChess.Core.Combat;

namespace MiniChess.Core.Statuses.Library
{
    /// <summary>집중 표식: 대상이 받는 직접 피해를 한 건마다 BonusDamage 만큼 늘린다. 피해가 0 인 공격(분신)은 늘리지 않는다.</summary>
    public class FocusMarkBehavior : StatusBehavior
    {
        public override IReadOnlyDictionary<string, int> Parameters => new Dictionary<string, int> { [nameof(BonusDamage)] = BonusDamage };

        public int BonusDamage { get; }

        public FocusMarkBehavior(int bonusDamage)
        {
            BonusDamage = bonusDamage;
        }

        public override int GetBonusDamage(StatusContext context, DamageRequest request)
        {
            return request.Type == DamageType.Direct && request.Amount > 0 ? BonusDamage : 0;
        }
    }
}
