using System.Collections.Generic;

namespace MiniChess.Core.Statuses.Library
{
    /// <summary>불굴: 어떤 종류의 피해를 받아도 체력이 MinHp 아래로 내려가지 않는다.</summary>
    public class EndureBehavior : StatusBehavior
    {
        public override IReadOnlyDictionary<string, int> Parameters => new Dictionary<string, int> { [nameof(MinHp)] = MinHp };

        public int MinHp { get; }

        public EndureBehavior(int minHp)
        {
            MinHp = minHp;
        }

        public override int GetMinHp(StatusContext context)
        {
            return MinHp;
        }
    }
}
