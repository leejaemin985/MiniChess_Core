using MiniChess.Core.Movement;
using MiniChess.Core.State;

namespace MiniChess.Core.Skills.Conditions
{
    /// <summary>
    /// 걸린 상태효과와 설치(박격포)가 이 방식의 자발적 이동을 막지 않을 때만 사용 가능(속박 중 분신 교환, 연속 베기 불가 등).
    /// 어떤 상태가 막는지는 각 상태가 이동 방식(Kind)을 보고 정한다. 행동 종료는 스킬 공통 검사가 처리한다.
    /// 이 조건이 없는 이동 스킬(돌진)은 이동 제약 상태를 무시한다.
    /// </summary>
    public class CanMoveCondition : SkillCondition
    {
        public MoveKind Kind { get; }

        public CanMoveCondition(MoveKind kind)
        {
            Kind = kind;
        }

        public override bool IsMet(GameState state, Unit caster)
        {
            return MovementControl.IsAllowedByStatuses(state, caster, caster, Kind);
        }
    }
}
