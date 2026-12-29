using System;
using System.Collections.Generic;
using System.Linq;
using MiniChess.Core.Common;
using MiniChess.Core.State;

namespace MiniChess.Core.Spells
{
    /// <summary>
    /// 스펠 정의(불변 데이터): 지정 규칙 + 효과. 플레이어가 팀 단위로 쓰므로 유닛의 상태이상이나 행동 기록에 영향받지 않고, 사거리 제한이 없다.
    /// 지금 쓸 수 있는지(해금, 쿨타임, AP)는 CastSpellAction 이 검사한다.
    /// </summary>
    public abstract class SpellDefinition
    {
        public string Id { get; }
        public string Name { get; }
        public int ApCost { get; }

        /// <summary>지정할 칸 수. 0 이면 지정 없이 바로 쓴다.</summary>
        public abstract int TargetCount { get; }

        protected SpellDefinition(string id, string name, int apCost)
        {
            if (string.IsNullOrEmpty(id)) throw new ArgumentException("스펠 Id 가 비어 있음", nameof(id));
            if (apCost < 0) throw new ArgumentOutOfRangeException(nameof(apCost));

            Id = id;
            Name = name;
            ApCost = apCost;
        }

        /// <summary>chosen 다음으로 지정할 수 있는 칸. 다 지정했으면 빈 목록.</summary>
        public abstract IReadOnlyList<Position> GetCandidates(GameState state, Team team, IReadOnlyList<Position> chosen);

        /// <summary>지정한 칸들로 쓸 수 있는지(개수와 칸마다의 후보 여부).</summary>
        public virtual bool IsValid(GameState state, Team team, IReadOnlyList<Position> targets)
        {
            if (targets.Count != TargetCount)
                return false;

            for (int i = 0; i < targets.Count; i++)
            {
                if (!GetCandidates(state, team, targets.Take(i).ToList()).Contains(targets[i]))
                    return false;
            }

            return true;
        }

        internal abstract void Apply(SpellContext context);

        /// <summary>team 의 유닛 중 스펠의 대상이 될 수 있는 유닛(보드 위, 대상 지정 가능). 소환물도 넣는다.</summary>
        internal static IEnumerable<Unit> UnitsOf(GameState state, Team team)
        {
            return state.GetPlayer(team).Units.Where(unit => unit.IsOnBoard && unit.IsTargetable);
        }
    }

    /// <summary>적이나 아군 유닛 하나를 지정하는 스펠.</summary>
    public abstract class UnitSpell : SpellDefinition
    {
        public bool TargetsEnemy { get; }

        public override int TargetCount => 1;

        protected UnitSpell(string id, string name, int apCost, bool targetsEnemy) : base(id, name, apCost)
        {
            TargetsEnemy = targetsEnemy;
        }

        public override IReadOnlyList<Position> GetCandidates(GameState state, Team team, IReadOnlyList<Position> chosen)
        {
            if (chosen.Count > 0)
                return Array.Empty<Position>();

            return UnitsOf(state, TargetsEnemy ? Turns.TurnSystem.GetOpponent(team) : team)
                .Select(unit => unit.Position.Value)
                .ToList();
        }
    }

    /// <summary>지정 없이 아군 전원에게 적용하는 스펠. 적용할 아군이 하나도 없으면(모두 봉인) 쓸 수 없다.</summary>
    public abstract class TeamSpell : SpellDefinition
    {
        public override int TargetCount => 0;

        protected TeamSpell(string id, string name, int apCost) : base(id, name, apCost)
        {
        }

        public override IReadOnlyList<Position> GetCandidates(GameState state, Team team, IReadOnlyList<Position> chosen)
        {
            return Array.Empty<Position>();
        }

        public override bool IsValid(GameState state, Team team, IReadOnlyList<Position> targets)
        {
            return base.IsValid(state, team, targets) && UnitsOf(state, team).Any();
        }
    }
}
