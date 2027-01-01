using System;
using System.Collections.Generic;
using System.Linq;
using MiniChess.Core.Common;
using MiniChess.Core.Controller;
using MiniChess.Core.Presets;
using MiniChess.Core.State;
using MiniChess.Core.Tests.Support;
using MiniChess.Protocol;
using Newtonsoft.Json.Linq;
using Xunit;

namespace MiniChess.Core.Tests
{
    /// <summary>경기의 수치(GameBalance): 프리셋과 같은지, 바꾸기와 검사, 주고받기, 경기에 쓰이는지.</summary>
    public class GameBalanceTests
    {
        private static GameBalance Change(string json)
        {
            Assert.True(GameBalance.Preset.TryChange(JObject.Parse(json), out GameBalance changed, out var problems), string.Join("\n", problems));
            return changed;
        }

        private static ContentRelease Release(GameBalance balance)
        {
            ContentRelease release = ContentRelease.All();
            release.Balance = balance;
            return release;
        }

        // 새 수치 항목을 더하고 GameBalance 에 잇지 않으면 경기에 기본값이 들어간다.
        [Fact]
        public void Preset_MakesTheSameConfigAsThePreset()
        {
            GameBalance balance = GameBalance.Preset;

            Assert.Equal(ProtocolJson.Fingerprint(PrototypeTestPreset.CreateRules()), ProtocolJson.Fingerprint(balance.CreateRules()));
            Assert.Equal(ProtocolJson.Fingerprint(PrototypeTestPreset.CreateCharacters()), ProtocolJson.Fingerprint(balance.CreateCharacters()));
            Assert.Equal(PrototypeTestPreset.CreateSkills().All.Where(skill => skill.IsConfigured).Select(skill => (skill.Id, skill.ApCost)),
                balance.CreateSkills().All.Where(skill => skill.IsConfigured).Select(skill => (skill.Id, skill.ApCost)));
            Assert.Equal(PrototypeTestPreset.CreateSkillTuning().Warrior.Smash.Damage.ToString(), balance.Find("Warrior.Smash.Damage"));
        }

        [Fact]
        public void Changes_ReachTheGame()
        {
            GameBalance balance = Change(@"{ ""Characters.WARRIOR.MaxHp"": 77, ""Rules.Ap.MaxAp"": 21, ""Rules.Capture.ShieldAmount"": 9,
                ""Warrior.Smash.ApCost"": 0, ""Scythe.Slash.Area.Shape"": [""@#""], ""Rules.Token.Sequence"": [""Ap""] }");

            GameController game = OnlineMatch.Create(Release(balance), seed: 1);

            Assert.Equal(77, game.GetCharacters().Single(character => character.Id == "WARRIOR").MaxHp);
            Assert.Equal(21, game.State.Rules.Ap.MaxAp);
            Assert.Equal(new[] { Tokens.TokenKind.Ap }, game.State.Rules.Token.Sequence);
            Assert.Equal("0", balance.Find("Warrior.Smash.ApCost"));
            Assert.Equal(0, balance.CreateSkills().All.Single(skill => skill.Id == "WARRIOR_SMASH").ApCost);
            Assert.NotEqual(GameBalance.Preset.Hash, balance.Hash);
            Assert.Equal(GameBalance.Preset.Paths(), balance.Paths());
        }

        [Theory]
        [InlineData(@"{ ""Warrior.Smash.Damge"": 12 }")]
        [InlineData(@"{ ""Warrior.Smash"": 12 }")]
        [InlineData(@"{ ""Rules.Match.UnitsPerTeam"": 5 }")]
        [InlineData(@"{ ""Characters.NOBODY.MaxHp"": 12 }")]
        [InlineData(@"{ ""Warrior.Smash.Damage"": ""12"" }")]
        [InlineData(@"{ ""Warrior.Smash.Damage"": 1.5 }")]
        [InlineData(@"{ ""Warrior.Smash.Damage"": null }")]
        [InlineData(@"{ ""Warrior.Smash.Damage"": -1 }")]
        [InlineData(@"{ ""Warrior.Smash.Damage"": 99999999999999999999 }")]
        [InlineData(@"{ ""Characters.WARRIOR.MaxHp"": 0 }")]
        [InlineData(@"{ ""Characters.WARRIOR.MaxHp"": 1000 }")]
        [InlineData(@"{ ""Rules.Token.PeriodRounds"": 0 }")]
        [InlineData(@"{ ""Archer.Bola.TargetTurns"": 0 }")]
        [InlineData(@"{ ""Rules.Token.Sequence"": [""Gold""] }")]
        [InlineData(@"{ ""Scythe.Slash.Area.Shape"": [""##""] }")]
        public void UnusableChange_IsRefused_WithAReason(string json)
        {
            Assert.False(GameBalance.Preset.TryChange(JObject.Parse(json), out GameBalance changed, out var problems));

            Assert.Same(GameBalance.Preset, changed);
            Assert.Single(problems);
        }

        // 검사를 통과한 수치라면 아무리 치우쳐도 경기 중에 오류가 나지 않아야 한다(서버가 경기를 무효 처리하게 된다).
        [Theory]
        [InlineData("smallest")]
        [InlineData("largest")]
        [InlineData("mixed")]
        public void AnyAcceptedBalance_PlaysWithoutErrors(string kind)
        {
            for (int seed = 0; seed < 3; seed++)
            {
                var random = new Random(seed);
                GameController game = RandomPlay.CreateGame(seed, Extreme(kind, random));
                for (int step = 0; step < 150 && game.State.Phase == GamePhase.Battle; step++)
                {
                    RandomPlay.RandomStep(game, random).Apply(game);
                    game.GetSnapshot(Team.Player1);
                }
            }
        }

        private static GameBalance Extreme(string kind, Random random)
        {
            var changes = new JObject();
            foreach (string path in GameBalance.Preset.Paths())
            {
                string name = path.StartsWith("Skills.") ? path.Substring("Skills.".Length) : path;
                if (!int.TryParse(GameBalance.Preset.Find(name), out _))
                    continue;

                int smallest = GameBalance.Preset.TryChange(new JObject { [name] = 0 }, out _, out _) ? 0 : 1;
                bool small = kind == "smallest" || (kind == "mixed" && random.Next(2) == 0);
                changes[name] = small ? smallest : 999;
            }

            Assert.True(changes.Count > 100);
            return Change(changes.ToString());
        }

        [Fact]
        public void NoChanges_KeepTheSameBalance()
        {
            Assert.True(GameBalance.Preset.TryChange(null, out GameBalance same, out _));
            Assert.Same(GameBalance.Preset, same);
            Assert.Equal(GameBalance.Preset.Hash, Change($@"{{ ""Warrior.Smash.Damage"": {same.Find("Warrior.Smash.Damage")} }}").Hash);
        }

        [Fact]
        public void SentText_IsReadBack_WithTheSameHash()
        {
            GameBalance balance = Change(@"{ ""Warrior.Smash.Damage"": 12 }");

            GameBalance received = GameBalance.Read(balance.Text);

            Assert.Equal(balance.Hash, received.Hash);
            Assert.Equal(balance.Text, received.Text);
            Assert.Null(GameBalance.Read(null));
            Assert.Null(GameBalance.Read("not json"));
            Assert.Null(GameBalance.Read("{}"));
            Assert.Null(GameBalance.Read(@"{ ""Characters"": {}, ""Skills"": {}, ""Rules"": {} }"));
        }

        // 해시만 받고 수치를 채우지 않았는데 프리셋으로 경기를 만들면 화면이 서버와 어긋난다.
        [Fact]
        public void Release_SendsOnlyTheHash_AndNeedsTheBalanceToMakeAGame()
        {
            GameBalance balance = Change(@"{ ""Characters.WARRIOR.MaxHp"": 77 }");
            string json = ProtocolJson.EncodeBody(Release(balance));
            ContentRelease received = ProtocolJson.DecodeBody<ContentRelease>(json);

            Assert.DoesNotContain("MaxHp", json);
            Assert.Equal(balance.Hash, received.BalanceHash);
            Assert.Empty(received.FindProblems());
            Assert.Throws<ArgumentException>(() => OnlineMatch.CreateConfig(received));

            received.Balance = GameBalance.Read(balance.Text);
            GameController game = OnlineMatch.Create(Release(balance), seed: 1);
            GameController view = OnlineMatch.Restore(OnlineMatch.CreateConfig(received), game.GetSnapshot(Team.Player1));
            Assert.Equal(77, view.GetCharacters().Single(character => character.Id == "WARRIOR").MaxHp);
        }

        [Fact]
        public void Release_WithoutABalanceHash_IsAProblem()
        {
            ContentRelease release = ContentRelease.All();
            release.BalanceHash = null;

            Assert.Single(release.FindProblems());
            Assert.False(ContentRelease.All().HasSameContent(Release(Change(@"{ ""Rules.Ap.MaxAp"": 21 }"))));
        }
    }
}
