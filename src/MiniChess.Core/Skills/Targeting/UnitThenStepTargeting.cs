using System.Collections.Generic;
using MiniChess.Core.Common;
using MiniChess.Core.Movement;
using MiniChess.Core.State;

namespace MiniChess.Core.Skills.Targeting
{
    /// <summary>
    /// 대상 유닛과 시전자가 물러날 칸을 차례로 지정한다(수리검 후퇴). StepCasterEffect 와 함께 쓴다.
    ///   1. 사거리 안에서 조건에 맞는 유닛(UnitTargeting 과 같음).
    ///   2. 시전자 칸(제자리) 또는 시전자에서 상하좌우 직선으로 MaxCells 칸 안의 칸. 지나는 칸과 도착 칸이 모두 비어 있어야 한다.
    ///      상태효과나 설치가 시전자의 자발적 이동을 막으면(속박 등) 제자리만 고를 수 있다(스킬은 그대로 쓸 수 있다).
    /// 덫은 칸을 막지 않으므로 숨겨진 덫 위치가 후보로 드러나지 않는다.
    /// </summary>
    public class UnitThenStepTargeting : SkillTargeting
    {
        private static readonly (int X, int Y)[] Directions = { (0, 1), (1, 0), (0, -1), (-1, 0) };

        private readonly UnitTargeting _unitTargeting;

        public TargetFilter Filter { get; }

        /// <summary>대상 사거리(칸).</summary>
        public int? Range { get; }

        /// <summary>물러날 수 있는 최대 칸 수(상하좌우 직선).</summary>
        public int? MaxCells { get; }

        public override int TargetCount => 2;

        public override bool TargetsObstacles
        {
            get => _unitTargeting.TargetsObstacles;
            internal set => _unitTargeting.TargetsObstacles = value;
        }

        public UnitThenStepTargeting(TargetFilter filter, int? range, int? maxCells)
        {
            Filter = filter;
            Range = range;
            MaxCells = maxCells;
            _unitTargeting = new UnitTargeting(filter, range);
        }

        public override void CollectConfigIssues(string path, List<string> issues)
        {
            Require(Range, path, nameof(Range), issues);
            Require(MaxCells, path, nameof(MaxCells), issues);
        }

        public override IEnumerable<Position> GetReach(GameState state, Unit caster)
        {
            return _unitTargeting.GetReach(state, caster);
        }

        public override IEnumerable<Position> GetCandidates(GameState state, Unit caster)
        {
            return _unitTargeting.GetCandidates(state, caster);
        }

        public override IEnumerable<Position> GetCandidates(GameState state, Unit caster, IReadOnlyList<Position> chosen)
        {
            if (chosen.Count == 0)
                return GetCandidates(state, caster);
            if (chosen.Count == 1)
                return GetStepCells(state, caster, MaxCells.Value);

            return new List<Position>();
        }

        /// <summary>두 번째 지정(물러날 칸)은 모두 시전자가 옮겨 갈 칸이다.</summary>
        public override IEnumerable<Position> GetLandingCandidates(GameState state, Unit caster, IReadOnlyList<Position> chosen)
        {
            return chosen.Count == 1 ? GetCandidates(state, caster, chosen) : new List<Position>();
        }

        private static IEnumerable<Position> GetStepCells(GameState state, Unit caster, int maxCells)
        {
            Position origin = caster.Position.Value;
            yield return origin;

            if (!MovementControl.IsAllowedByStatuses(state, caster, caster, MoveKind.Dash))
                yield break;

            foreach ((int dx, int dy) in Directions)
            {
                for (int distance = 1; distance <= maxCells; distance++)
                {
                    Position cell = origin.Offset(dx * distance, dy * distance);
                    if (!state.Board.CanPlace(cell))
                        break;

                    yield return cell;
                }
            }
        }
    }
}
