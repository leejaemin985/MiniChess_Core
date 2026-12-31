using System.Linq;
using MiniChess.Core.Actions;
using MiniChess.Core.Common;
using MiniChess.Core.Controller;
using MiniChess.Core.Events;
using MiniChess.Core.State;
using MiniChess.Protocol;
using MiniChess.Protocol.Requests;
using Xunit;

namespace MiniChess.Core.Tests
{
    /// <summary>기권: 전투 중이면 누구 턴이든 바로 상대 승리로 끝난다.</summary>
    public class SurrenderTests
    {
        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void InBattle_OpponentWins_OnEitherTurn(bool onOwnTurn)
        {
            GameController game = GameIn(GamePhase.Battle);
            Team opponent = Opponent(game.State.CurrentTeam);
            Team team = onOwnTurn ? game.State.CurrentTeam : opponent;
            int turn = game.State.TurnNumber;

            var response = game.Surrender(new SurrenderRequest(team));

            Assert.True(response.Success);
            var ended = Assert.IsType<GameEndedEvent>(Assert.Single(response.Events));
            Assert.Equal((Opponent(team), GameEndReason.Surrender), (ended.Winner.Value, ended.Reason));
            Assert.Equal((GamePhase.Ended, turn), (game.State.Phase, game.State.TurnNumber));
            Assert.Equal(GameEndReason.Surrender, game.GetSnapshot(team).EndReason);
        }

        [Theory]
        [InlineData(GamePhase.Lineup)]
        [InlineData(GamePhase.Setup)]
        [InlineData(GamePhase.Ended)]
        public void OutsideBattle_IsRejected_WithoutChangingState(GamePhase phase)
        {
            GameController game = GameIn(phase);
            Team? winner = game.State.Winner;
            int events = game.State.Events.Count;

            var response = game.Surrender(new SurrenderRequest(Team.Player1));

            Assert.Equal(SurrenderFailReason.NotBattlePhase, response.Reason);
            Assert.Equal((phase, winner, events), (game.State.Phase, game.State.Winner, game.State.Events.Count));
        }

        [Fact]
        public void MalformedRequest_IsRejected()
        {
            GameController game = GameIn(GamePhase.Battle);

            Assert.Equal(SurrenderFailReason.InvalidRequest, game.Surrender(null).Reason);
            Assert.Equal(SurrenderFailReason.InvalidRequest, game.Surrender(new SurrenderRequest((Team)99)).Reason);
            Assert.False(game.State.IsGameOver);
        }

        // 보낸 뒤 도착하기 전에 턴이 넘어가도 기권은 받아들인다. 팀은 부르는 쪽(연결)이 정한다.
        [Fact]
        public void Message_IgnoresTheTurnNumber()
        {
            GameController game = GameIn(GamePhase.Battle);
            var command = Assert.IsType<SurrenderMessage>(ProtocolJson.DecodeClient(ProtocolJson.Encode(new SurrenderMessage { TurnNumber = game.State.TurnNumber })));
            Assert.True(game.EndTurn(new EndTurnRequest(game.State.CurrentTeam)).Success);

            CommandOutcome outcome = CommandExecutor.Execute(game, Team.Player2, command);

            Assert.True(outcome.Success);
            Assert.Equal(Team.Player1, game.State.Winner);
        }

        private static Team Opponent(Team team) => team == Team.Player1 ? Team.Player2 : Team.Player1;

        private static GameController GameIn(GamePhase phase)
        {
            GameController game = OnlineMatch.Create(1);
            var random = new SeededRandomSource(1);
            var teams = new[] { Team.Player1, Team.Player2 };
            if (phase != GamePhase.Lineup)
                Assert.All(teams, team => Assert.True(game.SelectLineup(OnlineMatch.RandomLineup(game, team, random)).Success));
            if (phase == GamePhase.Battle || phase == GamePhase.Ended)
                Assert.All(teams, team => Assert.True(game.PlaceUnits(OnlineMatch.RandomPlacement(game, team, random)).Success));
            if (phase == GamePhase.Ended)
                game.EndByDisconnect(Team.Player1);

            Assert.Equal(phase, game.State.Phase);
            return game;
        }
    }
}
