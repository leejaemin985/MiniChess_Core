using MiniChess.Core.Actions;
using MiniChess.Core.Spells;

namespace MiniChess.Core.Controller
{
    /// <summary>한 팀이 고른 스펠과 지금 상태(스펠 버튼 표시용).</summary>
    public class SpellInfo
    {
        public SpellDefinition Definition { get; }

        /// <summary>지금 쓸 수 있는지. None 이면 가능(지정할 칸이 없을 수는 있다).</summary>
        public SpellFailReason Usable { get; }

        /// <summary>다시 쓸 수 있을 때까지 남은 자기 턴 수. 쿨타임이 아니면 0.</summary>
        public int CooldownLeft { get; }

        /// <summary>실제로 내는 AP.</summary>
        public int ApCost { get; }

        public SpellInfo(SpellDefinition definition, SpellFailReason usable, int cooldownLeft, int apCost)
        {
            Definition = definition;
            Usable = usable;
            CooldownLeft = cooldownLeft;
            ApCost = apCost;
        }
    }
}
