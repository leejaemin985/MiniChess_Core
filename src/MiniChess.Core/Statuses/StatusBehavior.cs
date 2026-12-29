using System.Collections.Generic;
using MiniChess.Core.Combat;
using MiniChess.Core.Movement;
using MiniChess.Core.State;

namespace MiniChess.Core.Statuses
{
    /// <summary>상태효과 훅에 전달되는 정보.</summary>
    public class StatusContext
    {
        public GameState State { get; }
        public StatusEffect Status { get; }

        public Unit Target => Status.Target;

        internal StatusContext(GameState state, StatusEffect status)
        {
            State = state;
            Status = status;
        }
    }

    /// <summary>
    /// 상태의 실제 동작. 필요한 훅만 재정의한다.
    /// 동작은 정의 단위로 공유되므로 상태 한 건에 묶인 값은 StatusEffect.BehaviorData 에 둔다.
    /// 피해 처리에 끼어드는 상태는 OnApplied 에서 IDamageInterceptor 를 등록해 BehaviorData 에 두고, OnRemoved 에서 해제한다.
    /// </summary>
    public abstract class StatusBehavior
    {
        private static readonly IReadOnlyDictionary<string, int> NoParameters = new Dictionary<string, int>();

        /// <summary>
        /// 이 동작을 만든 수치(이름 → 값). 스냅샷에 실려 StatusLibrary.Restore 로 같은 동작을 다시 만드는 데 쓴다.
        /// 생성자 인자가 있는 동작은 모두 재정의한다.
        /// </summary>
        public virtual IReadOnlyDictionary<string, int> Parameters => NoParameters;

        public virtual void OnApplied(StatusContext context) { }

        public virtual void OnRemoved(StatusContext context) { }

        /// <summary>정의의 Trigger 시점마다 호출된다.</summary>
        public virtual void OnTrigger(StatusContext context) { }

        /// <summary>대상이 피해를 받은 뒤(보호막/HP 처리 후, 살아 있을 때만) 호출된다. 피해가 0 이어도 호출된다.</summary>
        public virtual void OnDamaged(StatusContext context, DamageRequest request) { }

        /// <summary>이 상태가 대상의 기본 공격을 막는지.</summary>
        public virtual bool BlocksBasicAttack(StatusContext context)
        {
            return false;
        }

        /// <summary>이 상태가 대상의 스킬 사용을 막는지.</summary>
        public virtual bool BlocksSkillUse(StatusContext context)
        {
            return false;
        }

        /// <summary>이 상태가 대상의 체력 변화(피해와 회복)를 막는지. 피해를 대신 받는 효과(호위)도 이 대상에게 넘기지 않는다.</summary>
        public virtual bool BlocksHpChange(StatusContext context)
        {
            return false;
        }

        /// <summary>피해를 받아도 대상의 체력이 내려가지 않는 하한. 하한이 없으면 0.</summary>
        public virtual int GetMinHp(StatusContext context)
        {
            return 0;
        }

        /// <summary>대상이 받을 피해 한 건에 더하는 양. 가로채기(호위 등)보다 먼저 더하므로 대신 받는 유닛에게도 넘어간다.</summary>
        public virtual int GetBonusDamage(StatusContext context, DamageRequest request)
        {
            return 0;
        }

        /// <summary>
        /// 이 상태의 대상을 공격·스킬·범위 효과의 대상으로 고를 수 없는지.
        /// 대상 판정(TargetFilter)은 경기 상태 없이 이뤄지므로 상태 정보 없이 정한다.
        /// </summary>
        public virtual bool MakesUntargetable => false;

        /// <summary>이 상태가 대상의 이동을 막는지.</summary>
        /// <param name="initiator">이동을 일으킨 유닛. 대상 자신이면 자발적 이동.</param>
        /// <param name="cells">이번 이동의 칸 수.</param>
        public virtual MoveBlockReason CheckMove(StatusContext context, Unit initiator, MoveKind kind, int cells)
        {
            return MoveBlockReason.None;
        }
    }
}
