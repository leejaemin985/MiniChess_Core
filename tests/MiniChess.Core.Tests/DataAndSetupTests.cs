using MiniChess.Core.Actions;
using MiniChess.Core.Characters;
using MiniChess.Core.Characters.Pieces;
using MiniChess.Core.Combat;
using MiniChess.Core.Common;
using MiniChess.Core.Controller;
using MiniChess.Core.Data;
using MiniChess.Core.Events;
using MiniChess.Core.Presets;
using MiniChess.Core.Setup;
using MiniChess.Core.State;
using MiniChess.Core.Tests.Support;
using Xunit;

namespace MiniChess.Core.Tests
{
    public class DataAndSetupTests
    {
        #region Roster / preset

        [Fact]
        public void Roster_HasTwelveCharacters_WithRoles_AndNoStats()
        {
            List<CharacterDefinition> roster = PieceModules.CreateDefinitions();

            Assert.Equal(12, roster.Select(c => c.Id).Distinct().Count());
            Assert.Equal(5, roster.Count(c => c.Role == CharacterRole.Combat));
            Assert.Equal(3, roster.Count(c => c.Role == CharacterRole.Guardian));
            Assert.Equal(4, roster.Count(c => c.Role == CharacterRole.Control));
            Assert.All(roster, c => Assert.Equal(3, c.GetMissingFields().Count));
        }

        [Fact]
        public void QuickBattle_WithUnsetStats_ThrowsConfigErrorListingMissingFields()
        {
            var ex = Assert.Throws<GameConfigException>(() => QuickBattleFactory.Create(
                PrototypeTestPreset.CreateRules(),
                PrototypeTestPreset.CreateTestMap(),
                PieceModules.CreateDefinitions(),
                new[] { WarriorPiece.PieceId, ArcherPiece.PieceId }));

            Assert.Contains("WARRIOR.MaxHp 미설정", ex.Issues);
            Assert.Contains("ARCHER.AttackRange 미설정", ex.Issues);
        }

        [Fact]
        public void QuickBattle_WithUnknownCharacter_ThrowsConfigError()
        {
            var ex = Assert.Throws<GameConfigException>(() => QuickBattleFactory.Create(
                PrototypeTestPreset.CreateRules(),
                PrototypeTestPreset.CreateTestMap(),
                PrototypeTestPreset.CreateCharacters(),
                new[] { "NOPE" }));

            Assert.Contains("캐릭터 Id 'NOPE' 없음", ex.Issues);
        }

        // 규칙의 필수 묶음이 비면 경기 도중 NullReferenceException 대신 만들 때 설정 오류로 알린다.
        [Fact]
        public void Create_WithMissingRuleSections_ThrowsConfigErrorListingThem()
        {
            GameRuleData rules = PrototypeTestPreset.CreateRules();
            rules.Ap = null;
            rules.Match = null;

            var ex = Assert.Throws<GameConfigException>(() => GameController.Create(new GameConfig
            {
                Rules = rules,
                Map = PrototypeTestPreset.CreateTestMap(),
                Characters = PrototypeTestPreset.CreateCharacters(),
                Skills = PrototypeTestPreset.CreateSkills(),
            }));

            Assert.Equal(new[] { "Rules.Ap 미설정", "Rules.Match 미설정" }, ex.Issues);
        }

        [Fact]
        public void QuickBattle_WithPerTeamLineups_SpawnsEachTeamsOwnCharacters()
        {
            GameState state = QuickBattleFactory.Create(
                PrototypeTestPreset.CreateRules(),
                PrototypeTestPreset.CreateTestMap(),
                PrototypeTestPreset.CreateCharacters(),
                new[] { ChemistPiece.PieceId, FlamePiece.PieceId, MortarPiece.PieceId, SeamstressPiece.PieceId },
                new[] { WarriorPiece.PieceId, ArcherPiece.PieceId, ChainGuardPiece.PieceId, GardenerPiece.PieceId }).State;

            Assert.Equal(new[] { "CHEMIST", "FLAME", "MORTAR", "SEAMSTRESS" }, state.GetPlayer(Team.Player1).Units.Select(u => u.Stats.Base.Id));
            Assert.Equal(new[] { "WARRIOR", "ARCHER", "CHAIN_GUARD", "GARDENER" }, state.GetPlayer(Team.Player2).Units.Select(u => u.Stats.Base.Id));
        }

        [Fact]
        public void QuickBattle_PerTeamLineups_ReportIssuesFromBothTeams()
        {
            var ex = Assert.Throws<GameConfigException>(() => QuickBattleFactory.Create(
                PrototypeTestPreset.CreateRules(),
                PrototypeTestPreset.CreateTestMap(),
                PrototypeTestPreset.CreateCharacters(),
                new[] { "A" },
                new[] { "B" }));

            Assert.Equal(new[] { "캐릭터 Id 'A' 없음", "캐릭터 Id 'B' 없음" }, ex.Issues);
        }

        [Fact]
        public void CreateDefault_StartsFourVersusFourBattle()
        {
            GameState state = QuickBattleFactory.CreateDefault().State;

            Assert.Equal(GamePhase.Battle, state.Phase);
            Assert.Equal(4, state.GetPlayer(Team.Player1).Units.Count);
            Assert.Equal(4, state.GetPlayer(Team.Player2).Units.Count);
            Assert.All(state.GetPlayer(Team.Player1).Units, u => Assert.True(u.IsPlaced));
        }

        #endregion

        #region Summon elimination

        // 소환물은 전멸 판정에서 빠지므로, 마지막 일반 유닛이 죽으면 소환물이 남아도 전멸이다
        [Fact]
        public void SummonOnlyLeft_EndsGame()
        {
            var (state, u) = new TestGame()
                .Place(Team.Player1, 0, 0, TestGame.Stats(attack: 5))
                .Place(Team.Player2, 0, 1, TestGame.Stats(hp: 5))
                .Place(Team.Player2, 6, 6)
                .Start();
            u[2].IsSummon = true;

            new AttackAction(u[0], u[1]).Execute(state);

            Assert.Equal(Team.Player1, state.Winner);
        }

        #endregion

        #region Turn limit / seed

        private static void EndTurns(GameState state, int count)
        {
            for (int i = 0; i < count; i++)
                new EndTurnAction(state.CurrentTeam).Execute(state);
        }

        private static TestGame TurnLimitGame(int maxTurns = 2)
        {
            return new TestGame().WithRules(r => r.Match.MaxTurns = maxTurns);
        }

        // 최대 턴(전체 턴 번호)이 끝나면 판정. 1) 살아 있는 유닛 수
        [Fact]
        public void TurnLimit_MoreLivingUnitsWins_AndNoNextTurnStarts()
        {
            var (state, _) = TurnLimitGame()
                .Place(Team.Player1, 0, 0, TestGame.Stats(hp: 1))
                .Place(Team.Player1, 1, 0, TestGame.Stats(hp: 1))
                .Place(Team.Player2, 6, 6, TestGame.Stats(hp: 20))
                .Start();

            EndTurns(state, 1);
            Assert.False(state.IsGameOver);
            EndTurns(state, 1);

            Assert.Equal(Team.Player1, state.Winner);
            Assert.Equal(GameEndReason.TurnLimit, state.Events.All.OfType<GameEndedEvent>().Single().Reason);
            Assert.DoesNotContain(state.Events.All.OfType<TurnStartedEvent>(), e => e.TurnNumber == 3);
            Assert.Equal(EndTurnFailReason.NotBattlePhase, new EndTurnAction(state.CurrentTeam).Validate(state));
        }

        // 2) 유닛 수가 같으면 남은 체력 합. 보호막은 제외
        [Fact]
        public void TurnLimit_SameUnitCount_HigherHpSumWins_IgnoringShields()
        {
            var (state, u) = TurnLimitGame()
                .Place(Team.Player1, 0, 0, TestGame.Stats(hp: 10))
                .Place(Team.Player2, 6, 6, TestGame.Stats(hp: 11))
                .Start();
            DamageSystem.AddShield(state, u[0], "TEST", 5, source: null);

            EndTurns(state, 2);

            Assert.Equal(Team.Player2, state.Winner);
        }

        // 소환물은 판정에서 제외. 모두 같으면 무승부
        [Fact]
        public void TurnLimit_IgnoresSummons_AndAllEqualIsDraw()
        {
            var (state, u) = TurnLimitGame()
                .Place(Team.Player1, 0, 0, TestGame.Stats(hp: 10))
                .Place(Team.Player1, 1, 0, TestGame.Stats(hp: 10))
                .Place(Team.Player2, 6, 6, TestGame.Stats(hp: 10))
                .Start();
            u[1].IsSummon = true;

            EndTurns(state, 2);

            Assert.True(state.IsGameOver);
            Assert.Null(state.Winner);
        }

        [Fact]
        public void TurnLimit_Zero_MeansNoLimit()
        {
            var (state, _) = TurnLimitGame(maxTurns: 0)
                .Place(Team.Player1, 0, 0)
                .Place(Team.Player2, 6, 6)
                .Start();

            EndTurns(state, 10);

            Assert.False(state.IsGameOver);
        }

        [Fact]
        public void Seed_FromConfig_IsKept_AndSameSeedGivesSameRandom()
        {
            GameState Create(int seed) => GameController.Create(new GameConfig
            {
                Rules = PrototypeTestPreset.CreateRules(),
                Map = PrototypeTestPreset.CreateTestMap(),
                Seed = seed,
            }).State;

            GameState a = Create(1234);
            GameState b = Create(1234);

            Assert.Equal(1234, a.Seed);
            Assert.Equal(
                Enumerable.Range(0, 10).Select(_ => a.Random.Next(100)).ToList(),
                Enumerable.Range(0, 10).Select(_ => b.Random.Next(100)).ToList());
        }

        // 시드를 비우면 경기마다 새 시드를 만든다(생성 시각이 같아도 다르다)
        [Fact]
        public void Seed_WhenNotGiven_IsNewForEveryGame()
        {
            var config = new GameConfig { Rules = PrototypeTestPreset.CreateRules(), Map = PrototypeTestPreset.CreateTestMap() };

            List<long> seeds = Enumerable.Range(0, 20).Select(_ => GameController.Create(config).State.Seed).ToList();

            Assert.Equal(seeds.Count, seeds.Distinct().Count());
        }

        // 시드 흐름: 같은 시드면 같은 값, 다른 시드면 다른 값. 값은 범위 안에서 고르게 나온다
        [Fact]
        public void SeededRandom_IsRepeatable_DiffersBySeed_AndSpreadsEvenly()
        {
            List<int> Draws(long seed, int count, int max)
            {
                var random = new SeededRandomSource(seed);
                return Enumerable.Range(0, count).Select(_ => random.Next(max)).ToList();
            }

            Assert.Equal(Draws(42, 50, 1000), Draws(42, 50, 1000));
            Assert.NotEqual(Draws(42, 50, 1000), Draws(43, 50, 1000));
            Assert.NotEqual(Draws(42, 50, 1000), Draws(42L << 32, 50, 1000)); // 시드의 위쪽 32비트도 쓴다

            List<int> dice = Draws(7, 6000, 6);
            for (int face = 0; face < 6; face++)
                Assert.InRange(dice.Count(value => value == face), 850, 1150);
            Assert.All(Draws(9, 200, 1), value => Assert.Equal(0, value));
        }

        #endregion
    }
}
