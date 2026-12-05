using System.Collections.Generic;
using MiniChess.Core.Characters.Shared;
using MiniChess.Core.Data;
using MiniChess.Core.Movement;
using MiniChess.Core.Skills;
using MiniChess.Core.Skills.Areas;
using MiniChess.Core.Skills.Conditions;
using MiniChess.Core.Skills.Effects;
using MiniChess.Core.Skills.Targeting;
using MiniChess.Core.Statuses;
using MiniChess.Core.Statuses.Library;

namespace MiniChess.Core.Characters.Pieces
{
    /// <summary>
    /// 낫 / 그림자 분신 전투원.
    /// 스킬 1 일자 베기, 스킬 2 그림자 분신.
    /// 흐름: 분신 소환 → 분신 전진/공격으로 저주 표식 → 본체 일자 베기 또는 기본 공격으로 표식 소모 + 추가 피해.
    /// </summary>
    public class ScythePiece : PieceModule
    {
        public const string PieceId = "SCYTHE";
        public const string SlashId = "SCYTHE_SLASH";
        public const string ShadowCloneId = "SCYTHE_SHADOW_CLONE";
        public const string CloneUnitId = "SCYTHE_CLONE";
        public const string CloneSwapId = "SCYTHE_CLONE_SWAP";
        public const string CloneBlinkId = "SCYTHE_CLONE_BLINK";

        public override string Id => PieceId;
        public override string Name => "낫 / 그림자 분신 전투원";
        public override CharacterRole Role => CharacterRole.Combat;
        public override string Skill1Id => SlashId;
        public override string Skill2Id => ShadowCloneId;
        public override IReadOnlyList<string> ExtraSkillIds => new[] { CloneSwapId };

        public override IEnumerable<SkillDefinition> CreateSkills(SkillTuning tuning)
        {
            yield return Slash(tuning.Scythe.Slash);
            yield return ShadowClone(tuning.Scythe.ShadowClone);
            yield return CloneSwap(tuning.Scythe.CloneSwap);
            yield return CloneBlink(tuning.Scythe.CloneBlink);
        }

        /// <summary>
        /// 분신 교환: 본체가 자신의 분신과 자리를 맞바꾼다(AP 고정, 거리 무제한).
        /// 스킬 슬롯이 아닌 고유 기능이다. 소환한 턴에도 바로 쓸 수 있고, 본체가 속박되면 불가.
        /// 분신 쪽은 본체가 일으킨 외부 이동이며 분신의 행동 기록은 바뀌지 않는다.
        /// </summary>
        public static SkillDefinition CloneSwap(CloneSwapTuning t)
        {
            return new SkillDefinition(
                CloneSwapId, "분신 교환", t.ApCost,
                new OwnSummonTargeting(movedBy: MoveKind.Swap),
                PatternArea.SingleCell,
                new SkillEffect[] { new SwapWithCasterEffect() },
                new SkillCondition[] { new CanMoveCondition(MoveKind.Swap) });
        }

        /// <summary>
        /// 그림자 도약(분신 전용): 분신이 사거리 안(대각선 포함)의 빈 칸으로 순간이동한다. 벽과 유닛을 넘고, 도착 칸의 덫은 발동한다.
        /// 분신 스스로 일으킨 이동이라 분신이 속박되면 쓸 수 없다. 본체의 스킬이 아니라 분신 능력치(CloneStats)에 붙는다.
        /// </summary>
        public static SkillDefinition CloneBlink(CloneBlinkTuning t)
        {
            return new SkillDefinition(
                CloneBlinkId, "그림자 도약", t.ApCost,
                new CellTargeting(t.Range, CellRequirement.Empty),
                PatternArea.SingleCell,
                new SkillEffect[] { new WarpCasterEffect() },
                new SkillCondition[] { new CanMoveCondition(MoveKind.Warp) });
        }

        /// <summary>
        /// 일자 베기: 사거리 안(대각선 포함)에서 지정한 칸 기준의 일자 범위 안 적 전원에게 피해. 범위는 플레이어가 시계 방향으로 돌린다.
        /// 벽은 공격을 막지 않는다. 직접 피해라 이 본체의 저주 표식을 소모하고 추가 피해를 준다.
        /// </summary>
        public static SkillDefinition Slash(SlashTuning t)
        {
            return new SkillDefinition(
                SlashId, "일자 베기", t.ApCost,
                SkillBuildUtil.AreaTargeting(t.Area, t.Range, CellRequirement.NotWall),
                SkillBuildUtil.Area(t.Area),
                new SkillEffect[] { new DamageEffect(t.Damage) });
        }

        /// <summary>
        /// 그림자 분신: 본체에서 사거리 안(대각선 포함)의 빈 칸에 분신을 소환한다.
        /// 본체당 1개(살아 있으면 재소환 불가). 소환한 턴에도 본체는 계속 행동할 수 있고,
        /// 분신은 그 턴부터 이동, 기본 공격, 그림자 도약을 할 수 있고 모두 팀 AP 를 쓴다.
        /// 분신의 기본 공격은 피해 0 이며 적중 시 저주 표식을 건다. 본체가 죽으면 분신도 사라진다.
        /// 분신은 점령을 진행하지 못하고 전멸 판정에서도 빠진다(분신만 남아도 전멸).
        /// </summary>
        public static SkillDefinition ShadowClone(ShadowCloneTuning t)
        {
            StatusDefinition mark = StatusLibrary.CurseMark(t.MarkBonusDamage);

            return new SkillDefinition(
                ShadowCloneId, "그림자 분신", t.ApCost,
                new CellTargeting(t.Range, CellRequirement.Empty),
                PatternArea.SingleCell,
                new SkillEffect[] { new SummonEffect(CloneStats(t), new[] { mark }) },
                new SkillCondition[] { new NoLivingSummonCondition() },
                requiredTuning: SkillBuildUtil.Require(
                    (nameof(t.CloneHp), t.CloneHp),
                    (nameof(t.CloneAttackRange), t.CloneAttackRange),
                    (nameof(t.MarkBonusDamage), t.MarkBonusDamage)));
        }

        /// <summary>분신 능력치. 기본 공격 피해는 0 으로 고정하고, 스킬은 그림자 도약 하나다.</summary>
        private static UnitBaseStats CloneStats(ShadowCloneTuning t)
        {
            if (t.CloneHp == null || t.CloneAttackRange == null)
                return null;

            return new UnitBaseStats
            {
                Id = CloneUnitId,
                Name = "그림자 분신",
                MaxHp = t.CloneHp.Value,
                Attack = 0,
                AttackRange = t.CloneAttackRange.Value,
                SkillIds = new[] { CloneBlinkId },
            };
        }
    }

    public class ScytheTuning
    {
        public SlashTuning Slash { get; } = new SlashTuning();
        public ShadowCloneTuning ShadowClone { get; } = new ShadowCloneTuning();
        public CloneSwapTuning CloneSwap { get; } = new CloneSwapTuning();
        public CloneBlinkTuning CloneBlink { get; } = new CloneBlinkTuning();
    }

    /// <summary>분신 교환.</summary>
    public class CloneSwapTuning
    {
        /// <summary>교환 AP(거리 무관 고정).</summary>
        public int? ApCost { get; set; }
    }

    /// <summary>그림자 도약(분신 전용 순간이동).</summary>
    public class CloneBlinkTuning
    {
        /// <summary>도약 AP(거리 무관 고정).</summary>
        public int? ApCost { get; set; }

        /// <summary>도착 칸을 고를 수 있는 분신 기준 거리(대각선 포함).</summary>
        public int? Range { get; set; }
    }

    /// <summary>일자 베기.</summary>
    public class SlashTuning
    {
        public int? ApCost { get; set; }

        /// <summary>범위 기준 칸을 지정할 수 있는 거리.</summary>
        public int? Range { get; set; }

        public AreaTuning Area { get; } = new AreaTuning();

        /// <summary>범위 안 적 각각에게 주는 피해.</summary>
        public int? Damage { get; set; }
    }

    /// <summary>그림자 분신과 저주 표식.</summary>
    public class ShadowCloneTuning
    {
        /// <summary>소환 AP.</summary>
        public int? ApCost { get; set; }

        /// <summary>분신을 놓을 수 있는 본체 기준 거리(대각선 포함). 1 이면 주변 8칸.</summary>
        public int? Range { get; set; }

        /// <summary>분신 최대 체력.</summary>
        public int? CloneHp { get; set; }

        /// <summary>분신 기본 공격 사거리.</summary>
        public int? CloneAttackRange { get; set; }

        /// <summary>본체가 표식 대상을 때릴 때 추가 피해.</summary>
        public int? MarkBonusDamage { get; set; }
    }
}
