using System.Collections.Generic;
using System.Linq;
using MiniChess.Core.Actions;
using MiniChess.Core.Common;
using MiniChess.Core.Controller;
using MiniChess.Protocol;
using Xunit;

namespace MiniChess.Core.Tests
{
    /// <summary>켜진 콘텐츠(ContentRelease): 꺼진 캐릭터와 스펠은 경기에 없는 것과 같다.</summary>
    public class ContentReleaseTests
    {
        private static ContentRelease Without(int characters, int spells)
        {
            ContentRelease release = ContentRelease.All();
            release.Number = 7;
            release.Characters = release.Characters.Skip(characters).ToList();
            release.Spells = release.Spells.Skip(spells).ToList();
            return release;
        }

        [Fact]
        public void DisabledContent_IsNotListed_AndCannotBePicked()
        {
            ContentRelease all = ContentRelease.All();
            ContentRelease release = Without(characters: 1, spells: 1);
            GameController game = OnlineMatch.Create(release, seed: 1);

            Assert.Equal(release.Characters, game.GetCharacters().Select(character => character.Id));
            Assert.Equal(release.Spells, game.GetSpells().Select(spell => spell.Id));

            List<string> disabled = all.Characters.Take(1).Concat(release.Characters.Take(3)).ToList();
            Assert.Equal(LineupFailReason.UnknownCharacter, game.SelectLineup(new SelectLineupRequest(Team.Player1, disabled, null)).Reason);
            List<string> enabled = release.Characters.Take(4).ToList();
            Assert.Equal(LineupFailReason.UnknownSpell, game.SelectLineup(new SelectLineupRequest(Team.Player1, enabled, all.Spells[0])).Reason);
        }

        [Fact]
        public void RandomLineup_UsesOnlyEnabledContent()
        {
            ContentRelease release = Without(characters: ContentRelease.All().Characters.Count - 4, spells: ContentRelease.All().Spells.Count - 1);
            GameController game = OnlineMatch.Create(release, seed: 1);

            SelectLineupRequest lineup = OnlineMatch.RandomLineup(game, Team.Player1, new SeededRandomSource(1));

            Assert.Equal(release.Characters.OrderBy(id => id), lineup.CharacterIds.OrderBy(id => id));
            Assert.Equal(release.Spells[0], lineup.SpellId);
        }

        [Fact]
        public void RestoredGame_HasTheSameContent()
        {
            ContentRelease release = Without(characters: 2, spells: 2);
            GameController game = OnlineMatch.Create(release, seed: 1);

            GameController view = OnlineMatch.Restore(OnlineMatch.CreateConfig(release), game.GetSnapshot(Team.Player1));

            Assert.Equal(release.Characters, view.GetCharacters().Select(character => character.Id));
            Assert.Equal(release.Spells, view.GetSpells().Select(spell => spell.Id));
        }

        [Fact]
        public void EverythingIsEnabled_WithoutARelease()
        {
            ContentRelease all = ContentRelease.All();

            Assert.Empty(all.FindProblems());
            Assert.Equal(all.Characters, OnlineMatch.Create(seed: 1).GetCharacters().Select(character => character.Id));
            Assert.Equal(all.Spells, OnlineMatch.Create(seed: 1).GetSpells().Select(spell => spell.Id));
        }

        [Fact]
        public void Problems_AreFound()
        {
            Assert.Single(new ContentRelease().FindProblems());
            Assert.Empty(Without(characters: 1, spells: ContentRelease.All().Spells.Count).FindProblems());
            Assert.Single(Without(characters: ContentRelease.All().Characters.Count - 3, spells: 0).FindProblems());

            ContentRelease wrong = ContentRelease.All();
            wrong.Characters.Add("NO_SUCH_CHARACTER");
            wrong.Spells.Add(wrong.Spells[0]);
            Assert.Equal(2, wrong.FindProblems().Count);
        }

        [Fact]
        public void Assets_AreFoundByPlatformAndCompatibility()
        {
            ContentRelease release = ContentRelease.All();
            Assert.Null(release.FindAssets("Windows", 1));

            release.Assets = new List<ContentAssets> { Assets("Windows", 1), Assets("Windows", 2), Assets("WebGL", 1) };

            Assert.Empty(release.FindProblems());
            Assert.Same(release.Assets[1], release.FindAssets("Windows", 2));
            Assert.Null(release.FindAssets("WebGL", 2));
            ContentRelease received = ProtocolJson.DecodeBody<ContentRelease>(ProtocolJson.EncodeBody(release));
            Assert.True(ContentAssets.AreSame(release.Assets[2], received.FindAssets("WebGL", 1)));
        }

        [Fact]
        public void AssetProblems_AreFound()
        {
            ContentAssets noUrl = Assets("Windows", 1);
            noUrl.CatalogUrl = "WebGL/catalog.json";
            ContentAssets noHash = Assets("WebGL", 1);
            noHash.CatalogHash = "abc";
            ContentRelease release = ContentRelease.All();
            release.Assets = new List<ContentAssets> { noUrl, noHash, Assets(null, 1), null };
            Assert.Equal(4, release.FindProblems().Count);

            release.Assets = new List<ContentAssets> { Assets("Windows", 1), Assets("Windows", 1) };
            Assert.Single(release.FindProblems());
        }

        [Fact]
        public void SameAssets_MeansTheSameCatalog()
        {
            ContentAssets other = Assets("Windows", 1);
            other.CatalogHash = ContentAssets.HashOf(new byte[] { 1 });

            Assert.True(ContentAssets.AreSame(null, null));
            Assert.True(ContentAssets.AreSame(Assets("Windows", 1), Assets("Windows", 1)));
            Assert.False(ContentAssets.AreSame(Assets("Windows", 1), other));
            Assert.False(ContentAssets.AreSame(Assets("Windows", 1), null));
        }

        private static ContentAssets Assets(string platform, int compatibility) => new ContentAssets
        {
            Platform = platform,
            Compatibility = compatibility,
            CatalogUrl = $"https://assets.test/{platform}/catalog.json",
            CatalogHash = ContentAssets.HashOf(new byte[0]),
        };

        [Fact]
        public void SameContent_IgnoresNumberAndOrder()
        {
            ContentRelease release = Without(characters: 1, spells: 1);
            ContentRelease reordered = Without(characters: 1, spells: 1);
            reordered.Number++;
            reordered.Characters.Reverse();

            Assert.True(release.HasSameContent(reordered));
            Assert.False(release.HasSameContent(ContentRelease.All()));
            Assert.False(release.HasSameContent(null));
        }
    }
}
