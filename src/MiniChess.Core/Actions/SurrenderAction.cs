using System;
using System.Collections.Generic;
using MiniChess.Core.Combat;
using MiniChess.Core.Common;
using MiniChess.Core.Events;
using MiniChess.Core.State;
using MiniChess.Core.Turns;

namespace MiniChess.Core.Actions
{
    /// <summary>경기를 포기하는 명령. 전투 중이면 상대 턴에도 할 수 있고, 바로 상대 승리로 끝난다.</summary>
    internal class SurrenderAction
    {
        public Team Team { get; }

        public SurrenderAction(Team team)
        {
            Team = team;
        }

        public SurrenderFailReason Validate(GameState state)
        {
            return state.Phase == GamePhase.Battle ? SurrenderFailReason.None : SurrenderFailReason.NotBattlePhase;
        }

        /// <summary>턴 종료 처리 없이 경기를 끝낸다.</summary>
        public SurrenderResult Execute(GameState state)
        {
            SurrenderFailReason reason = Validate(state);
            if (reason != SurrenderFailReason.None)
                throw new InvalidOperationException($"기권 불가: {reason}");

            int eventStart = state.Events.Count;
            DeathSystem.EndGame(state, TurnSystem.GetOpponent(Team), GameEndReason.Surrender);
            return new SurrenderResult(Team, state.Events.Since(eventStart));
        }
    }

    public class SurrenderResult
    {
        public Team SurrenderedTeam { get; }

        /// <summary>발생한 이벤트(경기 종료 하나).</summary>
        public IReadOnlyList<GameEvent> Events { get; }

        public SurrenderResult(Team surrenderedTeam, IReadOnlyList<GameEvent> events)
        {
            SurrenderedTeam = surrenderedTeam;
            Events = events;
        }
    }
}
