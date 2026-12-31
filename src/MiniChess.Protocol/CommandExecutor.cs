using System;
using System.Collections.Generic;
using MiniChess.Core.Common;
using MiniChess.Core.Controller;
using MiniChess.Core.Events;
using MiniChess.Protocol.Requests;

namespace MiniChess.Protocol
{
    /// <summary>
    /// 명령 하나의 결과. 실패면 상태는 바뀌지 않았고 Events 는 비어 있다.
    /// 예외: 처리 중 오류로 경기가 무효 처리되었으면(Aborted) 실패(GameOver)이지만 Events 에 경기 종료 이벤트가 담긴다.
    /// </summary>
    public class CommandOutcome
    {
        public bool Success { get; }

        /// <summary>실패 사유(RequestFailures 의 값). 성공이면 null.</summary>
        public string Reason { get; }

        public IReadOnlyList<GameEvent> Events { get; }

        private CommandOutcome(bool success, string reason, IReadOnlyList<GameEvent> events)
        {
            Success = success;
            Reason = reason;
            Events = events;
        }

        public static CommandOutcome Ok(IReadOnlyList<GameEvent> events) => new CommandOutcome(true, null, events);
        public static CommandOutcome Fail(string reason) => new CommandOutcome(false, reason, Array.Empty<GameEvent>());

        /// <summary>
        /// 처리 중 오류로 경기를 무효 처리했다. abortEvents 는 GameController.Abort 가 돌려준 종료 이벤트.
        /// 명령의 답은 GameOver 이고, 무효 이유는 연결 오류(MatchAborted)로 따로 알린다.
        /// </summary>
        public static CommandOutcome Aborted(IReadOnlyList<GameEvent> abortEvents) => new CommandOutcome(false, RequestFailures.GameOver, abortEvents);
    }

    /// <summary>
    /// 명령 메시지를 코어 컨트롤러에 실행한다. 요청 팀은 호출하는 쪽(서버: 연결의 팀)이 정한다.
    /// 메시지 종류별 분기는 이곳 한 군데에만 둔다.
    /// </summary>
    public static class CommandExecutor
    {
        public static CommandOutcome Execute(GameController game, Team team, CommandMessage command)
        {
            if (game == null) throw new ArgumentNullException(nameof(game));

            if (command == null)
                return CommandOutcome.Fail(RequestFailures.InvalidRequest);
            if (!(command is SurrenderMessage) && command.TurnNumber != game.State.TurnNumber)
                return CommandOutcome.Fail(RequestFailures.StaleTurn);

            GameRequest request = command.ToRequest(team);
            switch (request)
            {
                case SelectLineupRequest lineup:
                    return From(game.SelectLineup(lineup));
                case PlaceUnitsRequest place:
                    return From(game.PlaceUnits(place));
                case MoveRequest move:
                    return From(game.Move(move));
                case AttackRequest attack:
                    return From(game.Attack(attack));
                case AttackObstacleRequest attackObstacle:
                    return From(game.AttackObstacle(attackObstacle));
                case UseSkillRequest useSkill:
                    return From(game.UseSkill(useSkill));
                case CastSpellRequest castSpell:
                    return From(game.CastSpell(castSpell));
                case EndTurnRequest endTurn:
                    return From(game.EndTurn(endTurn));
                case SurrenderRequest surrender:
                    return From(game.Surrender(surrender));
                default:
                    return CommandOutcome.Fail(RequestFailures.InvalidRequest);
            }
        }

        private static CommandOutcome From<TReason, TResult>(GameResponse<TReason, TResult> response)
            where TReason : struct, Enum
            where TResult : class
        {
            return response.Success ? CommandOutcome.Ok(response.Events) : CommandOutcome.Fail(RequestFailures.Of(response.Reason));
        }
    }
}
