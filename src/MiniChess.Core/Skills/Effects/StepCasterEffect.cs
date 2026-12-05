using System.Collections.Generic;
using MiniChess.Core.Common;
using MiniChess.Core.Movement;

namespace MiniChess.Core.Skills.Effects
{
    /// <summary>
    /// 시전자가 마지막 지정 칸까지 직선으로 물러난다(수리검 후퇴). UnitThenStepTargeting 과 함께 쓴다.
    ///   - 마지막 지정 칸이 시전자 칸이면 움직이지 않는다.
    ///   - 스킬 이동이라 이동 거리 제한(볼라)에 세지 않는다. 지나는 칸의 효과(덫 등)는 일반 이동처럼 발동하고 멈춤도 따른다.
    /// </summary>
    public class StepCasterEffect : SkillEffect
    {
        public override void Apply(SkillContext context)
        {
            Position destination = context.Targets[context.Targets.Count - 1];
            if (!context.Caster.IsPlaced || context.Caster.Position.Value == destination)
                return;

            IReadOnlyList<Position> path = context.State.Board.GetStraightPath(context.Caster.Position.Value, destination);
            MovementResolver.Resolve(context.State, context.Caster, context.Caster, MoveKind.Dash, path);
        }
    }
}
