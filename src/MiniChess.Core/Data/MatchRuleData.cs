using MiniChess.Core.Common;

namespace MiniChess.Core.Data
{
    /// <summary>경기 구성 규칙.</summary>
    public class MatchRuleData
    {
        /// <summary>팀당 유닛 수.</summary>
        public int UnitsPerTeam { get; set; }

        /// <summary>선공 팀.</summary>
        public Team FirstTeam { get; set; }

        /// <summary>
        /// 최대 턴(전체 턴 번호 기준). 이 턴이 끝나면 판정으로 경기를 끝낸다. 0 이면 제한 없음.
        /// 판정: 살아 있는 유닛 수 → 남은 체력 합 → 같으면 무승부. 소환물과 보호막은 제외.
        /// </summary>
        public int MaxTurns { get; set; }
    }
}
