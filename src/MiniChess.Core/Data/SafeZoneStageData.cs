namespace MiniChess.Core.Data
{
    /// <summary>
    /// 피로도 안전지대의 한 단계(맵마다 다르다). FromFatigueRound 부터 다음 단계 전까지, 피로도가 있는 턴마다
    /// 턴 시작에 그 턴 팀의 안전지대를 Count 개 새로 뽑는다(FatigueSystem).
    /// </summary>
    public class SafeZoneStageData
    {
        /// <summary>이 단계가 시작되는 라운드. 피로도가 시작된 라운드를 1 로 센다.</summary>
        public int FromFatigueRound { get; set; }

        /// <summary>한 턴에 뽑는 안전지대 수. 0 이면 이 단계에는 안전지대가 없다.</summary>
        public int Count { get; set; }

        /// <summary>구역 모양(AreaShape 형식, 기준점 = 구역 중심). 비우면 중심 한 칸이다.</summary>
        public string[] Shape { get; set; }
    }
}
