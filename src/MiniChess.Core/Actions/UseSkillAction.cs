using System;
using System.Collections.Generic;
using MiniChess.Core.Common;
using MiniChess.Core.Events;
using MiniChess.Core.Skills;
using MiniChess.Core.Skills.Areas;
using MiniChess.Core.State;
using MiniChess.Core.Statuses;

namespace MiniChess.Core.Actions
{
    /// <summary>
    /// 플레이어가 자기 유닛의 스킬을 지정한 칸(들)에 사용하는 명령.
    /// 처리 순서: 검사 → 범위 계산 → SkillUsedEvent(영향 칸 포함) → AP 차감 → 사용 기록 → 효과 순서대로 실행 → (옵션) 행동 종료.
    /// </summary>
    internal class UseSkillAction
    {
        public Unit Caster { get; }
        public string SkillId { get; }

        /// <summary>지정한 칸 전부(지정 순). 1 개 이상 Targeting.TargetCount 이하이고 Targeting.IsComplete 를 만족해야 한다.</summary>
        public IReadOnlyList<Position> Targets { get; }

        /// <summary>첫 번째 지정 칸.</summary>
        public Position Target => Targets[0];

        /// <summary>범위 회전(시계 방향). 회전하는 범위의 스킬에만 의미가 있다.</summary>
        public AreaRotation Rotation { get; }

        public UseSkillAction(Unit caster, string skillId, Position target, AreaRotation rotation = AreaRotation.R0)
            : this(caster, skillId, new[] { target }, rotation)
        {
        }

        public UseSkillAction(Unit caster, string skillId, IReadOnlyList<Position> targets, AreaRotation rotation = AreaRotation.R0)
        {
            Caster = caster ?? throw new ArgumentNullException(nameof(caster));
            SkillId = skillId ?? throw new ArgumentNullException(nameof(skillId));
            Targets = targets ?? throw new ArgumentNullException(nameof(targets));
            if (targets.Count == 0) throw new ArgumentException("지정 칸이 비어 있음", nameof(targets));
            Rotation = rotation;
        }

        public SkillFailReason Validate(GameState state)
        {
            SkillFailReason reason = ValidateUsable(state, Caster, SkillId);
            if (reason != SkillFailReason.None) return reason;

            SkillDefinition skill = state.Skills.Find(SkillId);
            if (!skill.Targeting.IsValid(state, Caster, Targets)) return SkillFailReason.InvalidTarget;

            return SkillFailReason.None;
        }

        /// <summary>
        /// 지정 대상과 무관하게 지금 이 스킬을 쓸 수 있는지(스킬 버튼 활성화 판단용).
        /// None 이어도 지정 가능한 칸이 하나도 없을 수 있다(SkillQueries.GetValidTargets 로 확인).
        /// 공통 검사는 행동 종료, 같은 턴 재사용, 행동을 막는 상태(기절, 봉인)만 본다. 자신을 옮기는 스킬의 이동 제한(속박 등)은
        /// 그 스킬의 사용 조건(CanMoveCondition)이나 이동 효과가 판단한다.
        /// </summary>
        public static SkillFailReason ValidateUsable(GameState state, Unit caster, string skillId)
        {
            if (state.Phase != GamePhase.Battle) return SkillFailReason.NotBattlePhase;
            if (caster.Team != state.CurrentTeam) return SkillFailReason.NotYourTurn;
            if (!caster.IsOnBoard) return SkillFailReason.CasterNotOnBoard;

            SkillDefinition skill = caster.HasSkill(skillId) ? state.Skills.Find(skillId) : null;
            if (skill == null) return SkillFailReason.SkillNotOwned;
            if (!skill.IsConfigured) return SkillFailReason.ConfigMissing;

            if (!state.Rules.HasUnlimitedActions(caster.Team))
            {
                if (caster.TurnState.ActionsEnded) return SkillFailReason.ActionsEnded;
                if (caster.TurnState.HasUsedSkill(skillId)) return SkillFailReason.AlreadyUsedThisTurn;
            }

            if (StatusSystem.BlocksSkillUse(state, caster)) return SkillFailReason.BlockedByStatus;

            foreach (SkillCondition condition in skill.Conditions)
            {
                if (!condition.IsMet(state, caster))
                    return SkillFailReason.ConditionNotMet;
            }

            if (!state.GetPlayer(caster.Team).Ap.CanSpend(state.Rules.GetSkillCost(state, caster, skill))) return SkillFailReason.NotEnoughAp;

            return SkillFailReason.None;
        }

        public SkillResult Execute(GameState state)
        {
            SkillFailReason reason = Validate(state);
            if (reason != SkillFailReason.None)
                throw new InvalidOperationException($"스킬 사용 불가({SkillId}): {reason}");

            SkillDefinition skill = state.Skills.Find(SkillId);
            int eventStart = state.Events.Count;

            IReadOnlyList<Position> affectedCells = skill.Area.GetCells(state, Caster, Target, Rotation);
            state.Events.Record(new SkillUsedEvent(Caster.Id, skill.Id, Targets, Rotation, affectedCells));

            // 비용은 효과 전의 시전자로 정한다(포격: 해체 상태면 설치까지 하는 비용).
            state.GetPlayer(Caster.Team).Ap.TrySpend(state.Rules.GetSkillCost(state, Caster, skill));
            Caster.TurnState.MarkSkillUsed(skill.Id);

            SkillEffect.ApplyAll(skill.Effects, new SkillContext(state, Caster, skill, Targets, affectedCells));

            if (skill.EndsCasterActions)
                Caster.TurnState.EndActions();

            return new SkillResult(Caster, skill, Targets, Rotation, affectedCells, state.Events.Since(eventStart));
        }
    }
}
