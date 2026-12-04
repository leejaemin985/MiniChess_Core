using MiniChess.Core.Snapshots;

namespace MiniChess.Core.Events
{
    /// <summary>포격이 조준(예약)되었다. 시전자의 상대 팀에게는 숨긴다(GameProjection). 착탄은 StrikeLandedEvent 로 양 팀에 알린다.</summary>
    public class StrikeScheduledEvent : GameEvent
    {
        public StrikeSnapshot Strike { get; }

        public StrikeScheduledEvent(StrikeSnapshot strike)
        {
            Strike = strike;
        }
    }

    /// <summary>예약 포격이 착탄했다. 이어서 범위 안 적과 장애물의 피격 이벤트가 기록된다.</summary>
    public class StrikeLandedEvent : GameEvent
    {
        public StrikeSnapshot Strike { get; }

        public StrikeLandedEvent(StrikeSnapshot strike)
        {
            Strike = strike;
        }
    }
}
