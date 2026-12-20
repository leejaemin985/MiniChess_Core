using System;
using System.Collections.Generic;
using System.Linq;
using MiniChess.Core.State;

namespace MiniChess.Core.Skills
{
    /// <summary>
    /// 스킬 정의(데이터). 부품의 조합으로 구성한다.
    ///   비용(ApCost, 조건부 비용 CostOverrides) + 지정 규칙(Targeting) + 범위(Area) + 효과 목록(Effects) + 사용 조건(Conditions)
    ///   + 필수 수치(RequiredTuning)
    /// 수치가 TBD 인 항목은 null 로 두며, 설정이 비어 있는 스킬은 사용할 수 없다(SkillFailReason.ConfigMissing).
    /// </summary>
    public class SkillDefinition
    {
        public string Id { get; }

        /// <summary>임시 기능명.</summary>
        public string Name { get; }

        /// <summary>AP 비용. 시전자가 CostOverrides 의 조건을 만족하면 그 비용을 대신 낸다(GetApCost).</summary>
        public int? ApCost { get; }

        /// <summary>
        /// 조건부 비용. 시전자가 조건을 만족하면 ApCost 대신 그 비용을 낸다. 앞에서부터 처음 만족한 것을 쓴다(예: 포격은 이미 설치 중이면 설치 과정이 없어 싸다).
        /// 비용은 효과를 실행하기 전의 시전자로 정한다.
        /// </summary>
        public IReadOnlyList<(SkillCondition When, int? ApCost)> CostOverrides { get; }

        public SkillTargeting Targeting { get; }
        public SkillArea Area { get; }
        public IReadOnlyList<SkillEffect> Effects { get; }
        public IReadOnlyList<SkillCondition> Conditions { get; }

        /// <summary>
        /// 부품에 드러나지 않는 수치(상태 지속, 덫 피해 등). 설정 누락 검사에만 쓰며, 하나라도 null 이면 사용할 수 없다.
        /// </summary>
        public IReadOnlyList<(string Name, object Value)> RequiredTuning { get; }

        /// <summary>사용 후 시전자의 이번 턴 행동을 모두 끝낸다. 지금 이 값을 켜는 캐릭터 스킬은 없다.</summary>
        public bool EndsCasterActions { get; }

        public SkillDefinition(
            string id,
            string name,
            int? apCost,
            SkillTargeting targeting,
            SkillArea area,
            IReadOnlyList<SkillEffect> effects,
            IReadOnlyList<SkillCondition> conditions = null,
            IReadOnlyList<(string Name, object Value)> requiredTuning = null,
            bool endsCasterActions = false,
            IReadOnlyList<(SkillCondition When, int? ApCost)> costOverrides = null)
        {
            if (string.IsNullOrEmpty(id)) throw new ArgumentException("스킬 Id 가 비어 있음", nameof(id));

            Id = id;
            Name = name;
            ApCost = apCost;
            Targeting = targeting ?? throw new ArgumentNullException(nameof(targeting));
            Area = area ?? throw new ArgumentNullException(nameof(area));
            Effects = effects ?? throw new ArgumentNullException(nameof(effects));
            Conditions = conditions ?? Array.Empty<SkillCondition>();
            RequiredTuning = requiredTuning ?? Array.Empty<(string, object)>();
            EndsCasterActions = endsCasterActions;
            CostOverrides = costOverrides ?? Array.Empty<(SkillCondition, int?)>();
            Targeting.TargetsObstacles = Effects.Any(effect => effect.DamagesObstacles);
        }

        /// <summary>비어 있는 필수 설정 목록. 비어 있으면 사용 가능한 정의다.</summary>
        public List<string> GetConfigIssues()
        {
            var issues = new List<string>();

            SkillComponent.Require(ApCost, Id, nameof(ApCost), issues);
            for (int i = 0; i < CostOverrides.Count; i++)
            {
                SkillComponent.Require(CostOverrides[i].ApCost, Id, $"{nameof(CostOverrides)}[{i}].{nameof(ApCost)}", issues);
                CostOverrides[i].When.CollectConfigIssues($"{Id}.{nameof(CostOverrides)}[{i}]", issues);
            }

            Targeting.CollectConfigIssues($"{Id}.{nameof(Targeting)}", issues);
            Area.CollectConfigIssues($"{Id}.{nameof(Area)}", issues);

            SkillEffect.CollectAll(Effects, $"{Id}.{nameof(Effects)}", issues);

            for (int i = 0; i < Conditions.Count; i++)
                Conditions[i].CollectConfigIssues($"{Id}.{nameof(Conditions)}[{i}]", issues);

            foreach ((string name, object value) in RequiredTuning)
                SkillComponent.Require(value, Id, name, issues);

            return issues;
        }

        /// <summary>caster 가 내는 AP 비용(조건부 비용 반영). caster 가 null 이면 ApCost.</summary>
        public int? GetApCost(GameState state, Unit caster)
        {
            if (caster != null)
            {
                foreach ((SkillCondition when, int? apCost) in CostOverrides)
                {
                    if (when.IsMet(state, caster))
                        return apCost;
                }
            }

            return ApCost;
        }

        /// <summary>필수 설정이 모두 채워져 사용 가능한 정의인지.</summary>
        public bool IsConfigured => GetConfigIssues().Count == 0;
    }
}
