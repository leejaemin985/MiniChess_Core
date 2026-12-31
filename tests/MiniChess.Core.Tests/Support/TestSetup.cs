using MiniChess.Core.Common;
using MiniChess.Core.Controller;
using Xunit;

namespace MiniChess.Core.Tests
{
    /// <summary>편성 단계를 바로 끝내는 도우미. 배치부터 시작하는 테스트가 쓴다.</summary>
    internal static class TestSetup
    {
        /// <summary>두 팀이 같은 캐릭터를 편성해(스펠 없이) 배치 단계로 넘어간 경기. 받은 경기를 그대로 돌려준다.</summary>
        public static GameController WithLineups(this GameController game, params string[] characterIds)
        {
            foreach (Team team in new[] { Team.Player1, Team.Player2 })
                Assert.True(game.SelectLineup(new SelectLineupRequest(team, characterIds)).Success);
            return game;
        }
    }
}
