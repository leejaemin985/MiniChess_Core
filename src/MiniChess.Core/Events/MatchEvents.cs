using System.Collections.Generic;
using MiniChess.Core.Common;
using MiniChess.Core.Snapshots;

namespace MiniChess.Core.Events
{
    /// <summary>
    /// 한 팀의 편성 확정. 두 팀이 모두 확정하기 전에는 상대 팀에게 캐릭터와 스펠을 비워 보낸다(GameProjection).
    /// </summary>
    public class LineupSelectedEvent : GameEvent
    {
        public Team Team { get; }

        /// <summary>고른 캐릭터(고른 순서).</summary>
        public IReadOnlyList<string> CharacterIds { get; }

        /// <summary>고른 스펠. 고르지 않았거나 숨겼으면 null.</summary>
        public string SpellId { get; }

        public LineupSelectedEvent(Team team, IReadOnlyList<string> characterIds, string spellId)
        {
            Team = team;
            CharacterIds = characterIds;
            SpellId = spellId;
        }
    }

    /// <summary>한 팀의 배치 확정. 전투가 시작되기 전에는 상대 팀에게 유닛 목록을 비워 보낸다(GameProjection).</summary>
    public class UnitsPlacedEvent : GameEvent
    {
        public Team Team { get; }
        /// <summary>배치된 직후의 유닛들.</summary>
        public IReadOnlyList<UnitSnapshot> Units { get; }

        public UnitsPlacedEvent(Team team, IReadOnlyList<UnitSnapshot> units)
        {
            Team = team;
            Units = units;
        }
    }

    public class TurnStartedEvent : GameEvent
    {
        public Team Team { get; }
        public int TurnNumber { get; }

        public TurnStartedEvent(Team team, int turnNumber)
        {
            Team = team;
            TurnNumber = turnNumber;
        }
    }

    public class TurnEndedEvent : GameEvent
    {
        public Team Team { get; }
        public int TurnNumber { get; }

        public TurnEndedEvent(Team team, int turnNumber)
        {
            Team = team;
            TurnNumber = turnNumber;
        }
    }

    public enum GameEndReason
    {
        /// <summary>한쪽 또는 양쪽 전멸.</summary>
        Elimination,

        /// <summary>최대 턴 도달 후 판정.</summary>
        TurnLimit,

        /// <summary>한쪽 연결이 끊김. 전투 중이면 끊긴 팀이 지고, 전투 전(편성, 배치)이면 승자 없이 끝난다.</summary>
        Disconnect,

        /// <summary>규칙 밖의 이유로 경기가 무효 처리됨. 승자 없음.</summary>
        Aborted,

        /// <summary>한쪽이 기권함. 상대 승리.</summary>
        Surrender,
    }

    public class GameEndedEvent : GameEvent
    {
        /// <summary>승리 팀. 무승부이거나 승자 없이 끝나면(무효 처리, 전투 전 연결 끊김) null.</summary>
        public Team? Winner { get; }

        public GameEndReason Reason { get; }

        public GameEndedEvent(Team? winner, GameEndReason reason)
        {
            Winner = winner;
            Reason = reason;
        }
    }
}
