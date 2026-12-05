using MiniChess.Core.Movement;

namespace MiniChess.Core.Skills.Effects
{
    /// <summary>
    /// 시전자를 지정 칸으로 순간이동시킨다(MoveKind.Warp, 경로 없이 벽/유닛을 넘음). 빈 칸을 지정하는 CellTargeting 과 함께 쓴다.
    /// 시전자 스스로 일으킨 이동이라 자발적 이동이다. 도착 칸의 효과(덫 등)는 발동한다.
    /// </summary>
    public class WarpCasterEffect : SkillEffect
    {
        public override void Apply(SkillContext context)
        {
            MovementResolver.Resolve(context.State, context.Caster, context.Caster, MoveKind.Warp, new[] { context.Targets[0] });
        }
    }
}
