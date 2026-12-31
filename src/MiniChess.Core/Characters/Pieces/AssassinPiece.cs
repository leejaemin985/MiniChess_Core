using System.Collections.Generic;
using MiniChess.Core.Data;
using MiniChess.Core.Movement;
using MiniChess.Core.Skills;
using MiniChess.Core.Skills.Areas;
using MiniChess.Core.Skills.Conditions;
using MiniChess.Core.Skills.Effects;
using MiniChess.Core.Skills.Targeting;

namespace MiniChess.Core.Characters.Pieces
{
    /// <summary>
    /// 수리검 / 연속 베기 암살자(닌자). 낮은 체력의 근접 암살자.
    /// 스킬 1 수리검(멀리서 적 한 명, 던진 뒤 물러나기), 스킬 2 연속 베기(지정한 적을 차례로 벤 뒤 마지막 대상 옆으로 순간이동).
    /// </summary>
    public class AssassinPiece : PieceModule
    {
        public const string PieceId = "ASSASSIN";
        public const string ShurikenId = "ASSASSIN_SHURIKEN";
        public const string ChainSlashId = "ASSASSIN_CHAIN_SLASH";

        public override string Id => PieceId;
        public override string Name => "나기";
        public override string LastName => "시노하라";
        public override CharacterRole Role => CharacterRole.Combat;
        public override string Skill1Id => ShurikenId;
        public override string Skill2Id => ChainSlashId;

        public override IEnumerable<SkillDefinition> CreateSkills(SkillTuning tuning)
        {
            yield return Shuriken(tuning.Assassin.Shuriken);
            yield return ChainSlash(tuning.Assassin.ChainSlash);
        }

        /// <summary>
        /// 수리검: 사거리 안의 적 한 명에게 피해를 준 뒤, 고른 칸으로 상하좌우 직선으로 물러난다(RetreatCells 칸 안, 제자리도 가능). 벽은 수리검을 막지 않는다.
        /// 물러나기는 스킬 이동이라 이동 거리 제한(볼라)에 세지 않고, 속박 등으로 자발적 이동이 막히면 제자리만 고를 수 있다.
        /// </summary>
        public static SkillDefinition Shuriken(ShurikenTuning t)
        {
            return new SkillDefinition(
                ShurikenId, "수리검", t.ApCost,
                new UnitThenStepTargeting(TargetFilter.Enemy, t.Range, t.RetreatCells),
                PatternArea.SingleCell,
                new SkillEffect[] { new DamageEffect(t.Damage), new StepCasterEffect() });
        }

        /// <summary>
        /// 연속 베기: 사거리 안의 적을 고르고, 앞 대상의 연쇄 거리 안에 다른 적이 있으면 그 적까지(최대 MaxTargets 명, 같은 적 제외) 이어 고른 뒤,
        /// 마지막 대상 주변 8칸(대각선 포함) 중 빈 칸이나 시전자가 선 칸을 착지 칸으로 고른다.
        /// 차례로 베고(1명이면 SingleDamage, 2명 이상이면 각자 MultiDamage) 착지 칸으로 순간이동한다. 벨 때는 움직이지 않는다.
        /// 속박 등 자발적 순간이동을 막는 상태면 쓸 수 없다. 착지할 칸이 없는 대상은 고를 수 없다.
        /// </summary>
        public static SkillDefinition ChainSlash(ChainSlashTuning t)
        {
            return new SkillDefinition(
                ChainSlashId, "연속 베기", t.ApCost,
                new ChainStrikeTargeting(t.Range, t.ChainRange, t.MaxTargets),
                PatternArea.SingleCell,
                new SkillEffect[] { new ChainStrikeEffect(t.SingleDamage, t.MultiDamage) },
                new SkillCondition[] { new CanMoveCondition(MoveKind.Warp) });
        }
    }

    public class AssassinTuning
    {
        public ShurikenTuning Shuriken { get; } = new ShurikenTuning();
        public ChainSlashTuning ChainSlash { get; } = new ChainSlashTuning();
    }

    /// <summary>수리검.</summary>
    public class ShurikenTuning
    {
        public int? ApCost { get; set; }

        /// <summary>대상을 고를 수 있는 거리(대각선 포함).</summary>
        public int? Range { get; set; }

        public int? Damage { get; set; }

        /// <summary>던진 뒤 물러날 수 있는 최대 칸 수(상하좌우 직선).</summary>
        public int? RetreatCells { get; set; }
    }

    /// <summary>연속 베기.</summary>
    public class ChainSlashTuning
    {
        public int? ApCost { get; set; }

        /// <summary>첫 대상을 고를 수 있는 시전자 기준 거리(대각선 포함).</summary>
        public int? Range { get; set; }

        /// <summary>앞 대상 기준으로 다음 대상을 고를 수 있는 거리(대각선 포함).</summary>
        public int? ChainRange { get; set; }

        /// <summary>고를 수 있는 최대 대상 수.</summary>
        public int? MaxTargets { get; set; }

        /// <summary>한 명만 벨 때 피해.</summary>
        public int? SingleDamage { get; set; }

        /// <summary>두 명 이상 벨 때 각자 받는 피해.</summary>
        public int? MultiDamage { get; set; }
    }
}
