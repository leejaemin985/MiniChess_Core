using MiniChess.Core.Data;
using MiniChess.Core.Statuses;
using MiniChess.Core.Statuses.Library;

namespace MiniChess.Core.Spells.Library
{
    /// <summary>불굴: 아군 하나의 체력이 다음 자기 턴 시작까지 정한 값 아래로 내려가지 않게 한다(피로도 포함).</summary>
    public class EndureSpell : UnitSpell
    {
        private readonly StatusDefinition _status;

        public EndureSpell(EndureSpellData data) : base(SpellIds.Endure, "불굴", data.ApCost, targetsEnemy: false)
        {
            _status = StatusLibrary.Endure(data.MinHp);
        }

        internal override void Apply(SpellContext context)
        {
            StatusSystem.Apply(context.State, _status, context.TargetUnit, source: null, context.Team, Id);
        }
    }
}
