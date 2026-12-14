using System.Collections.Generic;
using MiniChess.Core.Common;
using MiniChess.Core.Snapshots;

namespace MiniChess.Core.Events
{
    /// <summary>턴 시작에 그 턴 팀(Team)의 피로도 안전지대가 새로 정해졌다. 이 턴에 안전지대가 없으면 Zones 가 비어 있다.</summary>
    public class SafeZonesChangedEvent : GameEvent
    {
        public int Round { get; }
        public Team Team { get; }
        public IReadOnlyList<SafeZoneSnapshot> Zones { get; }

        public SafeZonesChangedEvent(int round, Team team, IReadOnlyList<SafeZoneSnapshot> zones)
        {
            Round = round;
            Team = team;
            Zones = zones;
        }
    }
}
