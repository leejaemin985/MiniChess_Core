using System;
using System.Collections.Generic;
using System.Linq;
using MiniChess.Core.Common;
using MiniChess.Core.Statuses;

namespace MiniChess.Core.State
{
    public class PlayerState
    {
        /// <summary>죽은 유닛도 포함한다(Id 조회, 전멸 판정용). 보드에서만 제거된다.</summary>
        private readonly List<Unit> _units = new List<Unit>();
        private readonly List<StatusDefinition> _basicAttackStatuses = new List<StatusDefinition>();

        public Team Team { get; }

        /// <summary>이 플레이어의 모든 유닛이 공유하는 AP.</summary>
        public ApPool Ap { get; }

        /// <summary>이 플레이어의 턴이 시작된 횟수. 첫 턴 판정(AP 회복 생략)에 사용.</summary>
        public int TurnsStarted { get; internal set; }

        /// <summary>Lineup 단계에서 편성(캐릭터와 스펠)을 확정했는지. 한 번만 할 수 있다.</summary>
        public bool HasLineup { get; private set; }

        /// <summary>편성한 캐릭터 Id(고른 순서). 확정 전이거나, 상대에게 숨긴 시점의 경기면 비어 있다.</summary>
        public IReadOnlyList<string> Lineup { get; private set; } = Array.Empty<string>();

        /// <summary>Setup 단계에서 배치를 마쳤는지. 배치는 한 번만 할 수 있다.</summary>
        public bool HasPlaced { get; internal set; }

        /// <summary>편성 때 고른 스펠(SpellIds). 고르지 않았으면 null.</summary>
        public string SpellId { get; internal set; }

        /// <summary>스펠을 마지막으로 쓴 전체 턴 번호. 쓴 적이 없으면 null. 남은 쿨타임은 이 값으로 계산한다.</summary>
        public int? SpellCastTurn { get; internal set; }

        public IReadOnlyList<Unit> Units => _units;
        public IEnumerable<Unit> AliveUnits => _units.Where(unit => unit.IsAlive);

        /// <summary>이 팀의 기본 공격이 적중하면 대상에게 거는 상태(점령 보상 등으로 얻는 팀 버프).</summary>
        public IReadOnlyList<StatusDefinition> BasicAttackStatuses => _basicAttackStatuses;

        /// <summary>유닛이 1개 이상 있고 살아 있는 유닛 중 소환물이 아닌 유닛이 없으면 전멸. 소환물만 남아도 전멸이다.</summary>
        public bool IsEliminated => _units.Count > 0 && !AliveUnits.Any(unit => !unit.IsSummon);

        public PlayerState(Team team, ApPool ap)
        {
            Team = team;
            Ap = ap ?? throw new ArgumentNullException(nameof(ap));
        }

        /// <summary>경기 복사(GameState.Fork)용: 유닛 목록을 비운 채 나머지 값(AP, 턴 수, 스펠, 팀 버프)을 복사한 플레이어.</summary>
        internal PlayerState ForkWithoutUnits()
        {
            var copy = new PlayerState(Team, new ApPool(Ap.Max, Ap.Current))
            {
                TurnsStarted = TurnsStarted,
                HasLineup = HasLineup,
                Lineup = Lineup,
                HasPlaced = HasPlaced,
                SpellId = SpellId,
                SpellCastTurn = SpellCastTurn,
            };
            copy._basicAttackStatuses.AddRange(_basicAttackStatuses);
            return copy;
        }

        /// <summary>편성을 확정한다. 숨긴 상대 편성을 복원할 때는 빈 목록을 준다.</summary>
        internal void SetLineup(IReadOnlyList<string> characterIds)
        {
            HasLineup = true;
            Lineup = characterIds.ToList();
        }

        internal void AddUnit(Unit unit)
        {
            if (unit == null) throw new ArgumentNullException(nameof(unit));
            if (unit.Team != Team)
                throw new ArgumentException($"유닛 {unit.Id} 의 팀({unit.Team})이 플레이어 팀({Team})과 다름", nameof(unit));

            _units.Add(unit);
        }

        internal void AddBasicAttackStatus(StatusDefinition status)
        {
            if (status == null) throw new ArgumentNullException(nameof(status));

            _basicAttackStatuses.Add(status);
        }
    }
}
