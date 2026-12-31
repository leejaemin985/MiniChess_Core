using MiniChess.Core.Actions;
using MiniChess.Core.Characters;
using MiniChess.Core.Characters.Pieces;
using MiniChess.Core.Common;
using MiniChess.Core.Controller;
using MiniChess.Core.Data;
using MiniChess.Core.Events;
using MiniChess.Core.Presets;
using MiniChess.Core.Snapshots;
using MiniChess.Core.Spells;
using MiniChess.Core.State;
using MiniChess.Protocol;
using Xunit;

namespace MiniChess.Core.Tests
{
    /// <summary>편성 단계(팀 순서 없음, 다시 고를 수 없음, 두 팀이 모두 고르면 서로에게 공개하고 배치 단계로).</summary>
    public class LineupTests
    {
        private static readonly string[] First = { WarriorPiece.PieceId, ArcherPiece.PieceId, GardenerPiece.PieceId, ScythePiece.PieceId };
        private static readonly string[] Second = { MortarPiece.PieceId, FlamePiece.PieceId, WarriorPiece.PieceId, ChemistPiece.PieceId };

        private static GameController NewGame() => OnlineMatch.Create(seed: 3);

        private static LineupFailReason Select(GameController game, Team team, string[] characterIds, string spellId = null) =>
            game.SelectLineup(new SelectLineupRequest(team, characterIds, spellId)).Reason;

        private static PlayerSnapshot Seen(GameController game, Team viewer, Team owner) =>
            game.GetSnapshot(viewer).Players.Single(player => player.Team == owner);

        [Fact]
        public void NewGame_StartsInLineupWithoutUnits()
        {
            GameController game = NewGame();

            Assert.Equal(GamePhase.Lineup, game.State.Phase);
            Assert.Empty(game.State.AllUnits());
            Assert.Equal(PlaceFailReason.NotSetupPhase, game.PlaceUnits(new PlaceUnitsRequest(Team.Player1,
                First.Select((id, x) => new UnitPlacement(id, new Position(x, 0))).ToList())).Reason);
        }

        [Fact]
        public void BothTeamsSelected_InAnyOrder_StartsPlacement_AndCannotChange()
        {
            GameController game = NewGame();

            var second = game.SelectLineup(new SelectLineupRequest(Team.Player2, Second, SpellIds.Stun));
            Assert.False(second.Result.Revealed);
            Assert.Equal(GamePhase.Lineup, game.State.Phase);
            Assert.Equal(LineupFailReason.AlreadySelected, Select(game, Team.Player2, First));

            var first = game.SelectLineup(new SelectLineupRequest(Team.Player1, First));
            Assert.True(first.Result.Revealed);
            Assert.Equal(GamePhase.Setup, game.State.Phase);
            Assert.Equal(First, game.State.GetPlayer(Team.Player1).Lineup);
            Assert.Equal(Second, game.State.GetPlayer(Team.Player2).Lineup);
            Assert.Null(game.State.GetPlayer(Team.Player1).SpellId);
            Assert.Equal(SpellIds.Stun, game.State.GetPlayer(Team.Player2).SpellId);
            Assert.Equal(LineupFailReason.NotLineupPhase, Select(game, Team.Player1, Second));
        }

        [Fact]
        public void InvalidLineups_AreRejectedWithReason_WithoutChangingState()
        {
            GameController game = NewGame();

            Assert.Equal(LineupFailReason.InvalidRequest, game.SelectLineup(null).Reason);
            Assert.Equal(LineupFailReason.InvalidRequest, Select(game, (Team)5, First));
            Assert.Equal(LineupFailReason.WrongUnitCount, Select(game, Team.Player1, First.Take(3).ToArray()));
            Assert.Equal(LineupFailReason.UnknownCharacter, Select(game, Team.Player1, First.Take(3).Append("NOPE").ToArray()));
            Assert.Equal(LineupFailReason.DuplicateCharacter, Select(game, Team.Player1, First.Take(3).Append(First[0]).ToArray()));
            Assert.Equal(LineupFailReason.UnknownSpell, Select(game, Team.Player1, First, "NOPE"));

            Assert.False(game.State.GetPlayer(Team.Player1).HasLineup);
            Assert.Empty(game.State.Events.All);
        }

        [Fact]
        public void UnconfiguredCharacter_IsRejected()
        {
            var state = new GameState(PrototypeTestPreset.CreateRules(), PrototypeTestPreset.CreateTestMap(), PrototypeTestPreset.CreateSkills(),
                new CharacterCatalog(PieceModules.CreateDefinitions()));

            Assert.Equal(LineupFailReason.CharacterNotConfigured, new SelectLineupAction(Team.Player1, First).Validate(state));
        }

        // 먼저 고른 팀의 것은 확정했다는 사실만 알리고, 두 팀이 모두 고르면 서로에게 공개한다. 배치는 전투 시작까지 계속 숨긴다.
        [Fact]
        public void OpponentLineup_IsHidden_UntilBothTeamsSelect()
        {
            GameController game = NewGame();
            var first = game.SelectLineup(new SelectLineupRequest(Team.Player1, First, SpellIds.Endure));

            Assert.True(Seen(game, Team.Player2, Team.Player1).HasLineup);
            Assert.Empty(Seen(game, Team.Player2, Team.Player1).Lineup);
            Assert.Null(Seen(game, Team.Player2, Team.Player1).SpellId);
            Assert.Equal(First, Seen(game, Team.Player1, Team.Player1).Lineup);
            var hidden = Assert.IsType<LineupSelectedEvent>(Assert.Single(game.GetVisibleEvents(Team.Player2, first.Events)));
            Assert.Equal(Team.Player1, hidden.Team);
            Assert.Empty(hidden.CharacterIds);
            Assert.Null(hidden.SpellId);

            var second = game.SelectLineup(new SelectLineupRequest(Team.Player2, Second, SpellIds.Stun));

            Assert.Equal(First, Seen(game, Team.Player2, Team.Player1).Lineup);
            Assert.Equal(SpellIds.Endure, Seen(game, Team.Player2, Team.Player1).SpellId);
            Assert.Equal(Second, Seen(game, Team.Player1, Team.Player2).Lineup);
            Assert.Equal(Second, Assert.IsType<LineupSelectedEvent>(game.GetVisibleEvents(Team.Player1, second.Events)[0]).CharacterIds);
        }

        // 화면이 쓰는 복원 경기와 봇이 쓰는 복사본에도 편성이 남고, 숨긴 상대 편성은 확정 사실만 남는다.
        [Fact]
        public void Restore_AndFork_KeepTheLineup()
        {
            GameController game = NewGame();
            game.SelectLineup(new SelectLineupRequest(Team.Player1, First, SpellIds.Endure));

            PlayerState hidden = GameController.Restore(OnlineMatch.CreateConfig(), game.GetSnapshot(Team.Player2)).State.GetPlayer(Team.Player1);
            Assert.True(hidden.HasLineup);
            Assert.Empty(hidden.Lineup);
            Assert.False(GameController.Restore(OnlineMatch.CreateConfig(), game.GetSnapshot(Team.Player2)).State.GetPlayer(Team.Player2).HasLineup);

            game.SelectLineup(new SelectLineupRequest(Team.Player2, Second));
            Assert.Equal(First, GameController.Restore(OnlineMatch.CreateConfig(), game.GetSnapshot(Team.Player2)).State.GetPlayer(Team.Player1).Lineup);
            Assert.Equal(Second, game.Fork().State.GetPlayer(Team.Player2).Lineup);
        }

        // 편성 중에 끝난 경기(연결 끊김)는 승자가 없고, 먼저 고른 편성도 끝까지 숨긴다.
        [Fact]
        public void MatchEndingDuringLineup_HasNoWinner_AndStaysHidden()
        {
            GameController game = NewGame();
            game.SelectLineup(new SelectLineupRequest(Team.Player1, First, SpellIds.Endure));

            game.EndByDisconnect(Team.Player2);

            Assert.Equal(GamePhase.Ended, game.State.Phase);
            Assert.Null(game.State.Winner);
            Assert.Empty(Seen(game, Team.Player2, Team.Player1).Lineup);
            Assert.Empty(game.GetVisibleEvents(Team.Player2, game.State.Events.All).OfType<LineupSelectedEvent>().Single().CharacterIds);
        }
    }
}
