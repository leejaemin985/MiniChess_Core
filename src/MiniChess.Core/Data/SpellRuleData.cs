namespace MiniChess.Core.Data
{
    /// <summary>스펠 규칙과 스펠별 수치. 쿨타임은 스펠을 쓴 팀의 자기 턴으로 센다.</summary>
    public class SpellRuleData
    {
        /// <summary>스펠을 쓸 수 있게 되는 라운드(TurnSystem.RoundOf).</summary>
        public int UnlockRound { get; set; } = 1;

        /// <summary>한 번 쓴 뒤 다시 쓸 수 있을 때까지의 자기 턴 수. 1 이면 다음 자기 턴에 다시 쓸 수 있다.</summary>
        public int CooldownTurns { get; set; } = 1;

        public StunSpellData Stun { get; set; } = new StunSpellData();
        public EndureSpellData Endure { get; set; } = new EndureSpellData();
        public RecoverSpellData Recover { get; set; } = new RecoverSpellData();
        public TeleportSpellData Teleport { get; set; } = new TeleportSpellData();
        public FocusMarkSpellData FocusMark { get; set; } = new FocusMarkSpellData();
        public PhalanxSpellData Phalanx { get; set; } = new PhalanxSpellData();
    }

    public abstract class SpellData
    {
        public int ApCost { get; set; }
    }

    public class StunSpellData : SpellData
    {
        /// <summary>기절 지속(대상 소유자의 턴 종료 횟수).</summary>
        public int TargetTurns { get; set; } = 1;
    }

    public class EndureSpellData : SpellData
    {
        /// <summary>이 체력 아래로는 내려가지 않는다.</summary>
        public int MinHp { get; set; } = 1;
    }

    public class RecoverSpellData : SpellData
    {
        public int Heal { get; set; }
    }

    public class TeleportSpellData : SpellData
    {
    }

    public class FocusMarkSpellData : SpellData
    {
        /// <summary>대상이 받는 직접 피해 한 건마다 더하는 양.</summary>
        public int BonusDamage { get; set; }
    }

    public class PhalanxSpellData : SpellData
    {
        public int Shield { get; set; }
    }
}
