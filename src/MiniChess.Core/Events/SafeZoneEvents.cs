using System.Collections.Generic;
using MiniChess.Core.Snapshots;

namespace MiniChess.Core.Events
{
    /// <summary>라운드 시작에 피로도 안전지대가 새로 정해졌다. 이 라운드에 안전지대가 없으면 Zones 가 비어 있다.</summary>
    public class SafeZonesChangedEvent : GameEvent
    {
        public int Round { get; }
        public IReadOnlyList<SafeZoneSnapshot> Zones { get; }

        public SafeZonesChangedEvent(int round, IReadOnlyList<SafeZoneSnapshot> zones)
        {
            Round = round;
            Zones = zones;
        }
    }
}
