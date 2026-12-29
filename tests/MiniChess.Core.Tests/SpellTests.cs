using MiniChess.Core.Actions;
using MiniChess.Core.Combat;
using MiniChess.Core.Common;
using MiniChess.Core.Controller;
using MiniChess.Core.Data;
using MiniChess.Core.Events;
using MiniChess.Core.Presets;
using MiniChess.Core.Spells;
using MiniChess.Core.State;
using MiniChess.Core.Statuses;
using MiniChess.Core.Statuses.Library;
using MiniChess.Core.Tests.Support;
using MiniChess.Protocol;
using Xunit;

namespace MiniChess.Core.Tests
{
    /// <summary>
    /// 스펠: 고르기와 공개, 해금과 쿨타임, 스펠마다의 효과.
    /// 수치는 프리셋과 따로 둔 고정값이다. 해금은 첫 라운드라 따로 적지 않은 테스트는 바로 쓸 수 있다.
    /// </summary>
    public class SpellTests
    {
        private static readonly Position AllyCell = new Position(1, 1);
        private static readonly Position EnemyCell = new Position(1, 2);

        private static SpellRuleData Rules() => new SpellRuleData
        {
            UnlockRound = 1,
            CooldownTurns = 2,
            Stun = new StunSpellData { ApCost = 2, TargetTurns = 1 },
            Endure = new EndureSpellData { ApCost = 2, MinHp = 1 },
            Recover = new RecoverSpellData { ApCost = 2, Heal = 4 },
            Teleport = new TeleportSpellData { ApCost = 2 },
            FocusMark = new FocusMarkSpellData { ApCost = 2, BonusDamage = 3 },
            Phalanx = new PhalanxSpellData { ApCost = 2, Shield = 4 },
        };

        /// <summary>Player1 은 (1,1), (3,1), Player2 는 (1,2), (5,5). 유닛은 체력 10, 공격 3, 사거리 1.</summary>
        private static (GameController Game, Unit Ally, Unit Ally2, Unit Enemy, Unit Enemy2) Start(
            string spellId, Action<GameRuleData> configure = null)
        {
            var (state, units) = new TestGame()
                .WithRules(rules =>
                {
                    rules.Spell = Rules();
                    configure?.Invoke(rules);
                })
                .Place(Team.Player1, 1, 1).Place(Team.Player1, 3, 1)
                .Place(Team.Player2, 1, 2).Place(Team.Player2, 5, 5)
                .Start();
            state.GetPlayer(Team.Player1).SpellId = spellId;
            return (new GameController(state), units[0], units[1], units[2], units[3]);
        }

        private static IReadOnlyList<GameEvent> Cast(GameController game, params Position[] targets)
        {
            var response = game.CastSpell(new CastSpellRequest(game.State.CurrentTeam, targets));
            Assert.True(response.Success, response.Reason.ToString());
            return response.Events;
        }

        private static SpellFailReason FailToCast(GameController game, Team team, params Position[] targets)
        {
            int events = game.State.Events.Count;
            int ap = game.State.GetPlayer(team).Ap.Current;
            var response = game.CastSpell(new CastSpellRequest(team, targets));

            Assert.False(response.Success);
            Assert.Equal(events, game.State.Events.Count);
            Assert.Equal(ap, game.State.GetPlayer(team).Ap.Current);
            Assert.Equal(response.Reason, game.GetSpellFailReason(team, targets));
            return response.Reason;
        }

        private static void EndTurn(GameController game) =>
            Assert.True(game.EndTurn(new EndTurnRequest(game.State.CurrentTeam)).Success);

        private static void Hit(GameController game, Unit source, Unit target, int amount, DamageType type = DamageType.Direct) =>
            DamageSystem.Apply(game.State, new DamageRequest(source, target, amount, type));

        #region 고르기와 공개

        [Fact]
        public void Placement_KeepsTheChosenSpell_AndHidesItUntilTheBattleStarts()
        {
            GameController game = OnlineMatch.Create(1);
            PlaceUnitsRequest first = OnlineMatch.RandomPlacement(game, Team.Player1, new SeededRandomSource(1));
            PlaceUnitsRequest second = OnlineMatch.RandomPlacement(game, Team.Player2, new SeededRandomSource(2));
            string SeenBy(Team viewer, Team owner) => game.GetSnapshot(viewer).Players.Single(player => player.Team == owner).SpellId;

            Assert.True(game.PlaceUnits(new PlaceUnitsRequest(Team.Player1, first.Placements, SpellIds.Endure)).Success);
            Assert.Equal(SpellIds.Endure, SeenBy(Team.Player1, Team.Player1));
            Assert.Null(SeenBy(Team.Player2, Team.Player1));

            Assert.True(game.PlaceUnits(new PlaceUnitsRequest(Team.Player2, second.Placements, SpellIds.Phalanx)).Success);
            Assert.Equal(SpellIds.Endure, SeenBy(Team.Player2, Team.Player1));
            Assert.Equal(SpellIds.Phalanx, SeenBy(Team.Player1, Team.Player2));
        }

        [Fact]
        public void Placement_WithAnUnknownSpell_IsRejected()
        {
            GameController game = OnlineMatch.Create(1);
            PlaceUnitsRequest placement = OnlineMatch.RandomPlacement(game, Team.Player1, new SeededRandomSource(1));

            Assert.NotNull(placement.SpellId);
            Assert.Equal(PlaceFailReason.UnknownSpell, game.PlaceUnits(new PlaceUnitsRequest(Team.Player1, placement.Placements, "NOPE")).Reason);
            Assert.False(game.State.GetPlayer(Team.Player1).HasPlaced);
        }

        [Fact]
        public void Preset_HasEverySpell_AtTheSameApCost()
        {
            IReadOnlyList<SpellDefinition> spells = SpellCatalog.Create(PrototypeTestPreset.CreateSpellRules()).All;

            Assert.Equal(typeof(SpellIds).GetFields().Select(field => (string)field.GetValue(null)), spells.Select(spell => spell.Id));
            Assert.Single(spells.Select(spell => spell.ApCost).Distinct());
        }

        #endregion

        #region 사용 조건

        [Fact]
        public void Cast_SpendsAp_AndRecordsTheEvent()
        {
            var (game, _, _, _, _) = Start(SpellIds.Phalanx);
            int ap = game.State.CurrentPlayer.Ap.Current;

            var cast = Assert.IsType<SpellCastEvent>(Cast(game)[0]);

            Assert.Equal((Team.Player1, SpellIds.Phalanx), (cast.Team, cast.SpellId));
            Assert.Equal(ap - 2, game.State.CurrentPlayer.Ap.Current);
        }

        [Fact]
        public void Cast_IsLockedUntilTheUnlockRound()
        {
            var (game, _, _, _, _) = Start(SpellIds.Phalanx, rules => rules.Spell.UnlockRound = 2);

            Assert.Equal(SpellFailReason.SpellLocked, FailToCast(game, Team.Player1));
            EndTurn(game);
            EndTurn(game);
            Cast(game);
        }

        [Fact]
        public void Cooldown_CountsTheCastersOwnTurns()
        {
            var (game, _, _, _, _) = Start(SpellIds.Phalanx);
            Cast(game);

            var left = new List<int>();
            for (int turn = 0; turn < 4; turn++)
            {
                left.Add(game.GetSpell(Team.Player1).CooldownLeft);
                if (game.State.CurrentTeam == Team.Player1)
                    Assert.Equal(SpellFailReason.SpellOnCooldown, FailToCast(game, Team.Player1));
                EndTurn(game);
            }

            Assert.Equal(new[] { 2, 2, 1, 1 }, left);
            Assert.Equal(0, game.GetSpell(Team.Player1).CooldownLeft);
            Cast(game);
        }

        [Fact]
        public void Cast_IsRejected_WithoutASpell_OffTurn_OrWithoutAp()
        {
            var (game, _, _, _, _) = Start(SpellIds.Phalanx);

            Assert.Equal(SpellFailReason.NotYourTurn, FailToCast(game, Team.Player2));
            game.State.CurrentPlayer.Ap.TrySpend(game.State.CurrentPlayer.Ap.Current - 1);
            Assert.Equal(SpellFailReason.NotEnoughAp, FailToCast(game, Team.Player1));
            EndTurn(game);
            Assert.Equal(SpellFailReason.NoSpell, FailToCast(game, Team.Player2));
            Assert.Null(game.GetSpell(Team.Player2));
        }

        [Fact]
        public void Cast_WorksWhileEveryAllyIsStunned()
        {
            var (game, ally, ally2, enemy, _) = Start(SpellIds.Stun);
            foreach (Unit unit in new[] { ally, ally2 })
                StatusSystem.Apply(game.State, StatusLibrary.Stunned(1), unit, enemy);

            Cast(game, EnemyCell);

            Assert.NotNull(enemy.FindStatus(StatusLibrary.StunnedId));
        }

        [Fact]
        public void SealedUnits_CannotBeTargeted_AndATeamSpellNeedsAnAlly()
        {
            var (game, ally, ally2, enemy, enemy2) = Start(SpellIds.Stun);
            StatusSystem.Apply(game.State, StatusLibrary.Sealed(), enemy, ally);
            Assert.Equal(new[] { enemy2.Position.Value }, game.GetSpellTargets(Team.Player1));
            Assert.Equal(SpellFailReason.InvalidTarget, FailToCast(game, Team.Player1, EnemyCell));

            game.State.GetPlayer(Team.Player1).SpellId = SpellIds.Phalanx;
            StatusSystem.Apply(game.State, StatusLibrary.Sealed(), ally, enemy2);
            StatusSystem.Apply(game.State, StatusLibrary.Sealed(), ally2, enemy2);
            Assert.Equal(SpellFailReason.InvalidTarget, FailToCast(game, Team.Player1));
        }

        [Theory]
        [InlineData(SpellIds.Stun, false)]
        [InlineData(SpellIds.FocusMark, false)]
        [InlineData(SpellIds.Endure, true)]
        [InlineData(SpellIds.Recover, true)]
        [InlineData(SpellIds.Teleport, true)]
        public void UnitSpells_ReachTheWholeBoard_ButOnlyTheirSide(string spellId, bool targetsAllies)
        {
            var (game, ally, ally2, enemy, enemy2) = Start(spellId);
            Unit[] expected = targetsAllies ? new[] { ally, ally2 } : new[] { enemy, enemy2 };

            Assert.Equal(expected.Select(unit => unit.Position.Value), game.GetSpellTargets(Team.Player1));
            Assert.Equal(SpellFailReason.InvalidTarget, FailToCast(game, Team.Player1, targetsAllies ? EnemyCell : AllyCell));
            Assert.Equal(SpellFailReason.InvalidTarget, FailToCast(game, Team.Player1));
            Assert.Equal(SpellFailReason.InvalidTarget, FailToCast(game, Team.Player1, new Position(-1, 99)));
        }

        #endregion

        #region 효과

        [Fact]
        public void Stun_BlocksTheTargetsWholeNextTurn()
        {
            var (game, ally, _, enemy, _) = Start(SpellIds.Stun);
            Cast(game, EnemyCell);
            EndTurn(game);

            Assert.Equal(MoveFailReason.Stunned, game.Move(new MoveRequest(Team.Player2, enemy.Id, new Position(1, 3))).Reason);
            Assert.False(game.Attack(new AttackRequest(Team.Player2, enemy.Id, ally.Id)).Success);

            EndTurn(game);
            Assert.Null(enemy.FindStatus(StatusLibrary.StunnedId));
        }

        [Fact]
        public void Endure_KeepsHpAtTheFloor_ForEveryDamageType_UntilTheCastersNextTurn()
        {
            var (game, ally, _, enemy, _) = Start(SpellIds.Endure);
            Cast(game, AllyCell);

            foreach (DamageType type in Enum.GetValues<DamageType>())
            {
                Hit(game, enemy, ally, 99, type);
                Assert.Equal(1, ally.Stats.CurrentHp);
            }

            EndTurn(game);
            Hit(game, enemy, ally, 99);
            Assert.True(ally.IsAlive);

            EndTurn(game);
            Assert.Null(ally.FindStatus(StatusLibrary.EndureId));
            Hit(game, enemy, ally, 1);
            Assert.False(ally.IsAlive);
        }

        [Fact]
        public void Endure_SurvivesFatigueAtBothTurnEnds()
        {
            var (game, ally, ally2, enemy, enemy2) = Start(SpellIds.Endure, rules =>
                rules.Fatigue = new FatigueRuleData { StartRound = 1, InitialDamage = 3, DamageIncreasePerRound = 0 });
            ally.Stats.RestoreHp(2);
            Cast(game, AllyCell);

            EndTurn(game);
            Assert.Equal(1, ally.Stats.CurrentHp);
            EndTurn(game);
            Assert.Equal(1, ally.Stats.CurrentHp);
            EndTurn(game);
            Assert.False(ally.IsAlive);
        }

        [Fact]
        public void Recover_HealsAndRemovesOnlyWhatTheOpponentApplied()
        {
            var (game, ally, ally2, enemy, _) = Start(SpellIds.Recover);
            ally.Stats.RestoreHp(3);
            StatusSystem.Apply(game.State, StatusLibrary.Stunned(1), ally, enemy);
            StatusSystem.Apply(game.State, StatusLibrary.Guard(9), ally, ally2);

            Cast(game, AllyCell);

            Assert.Equal(7, ally.Stats.CurrentHp);
            Assert.Equal(StatusLibrary.GuardId, Assert.Single(ally.Statuses).Definition.Id);
        }

        [Fact]
        public void Teleport_MovesAnImmobileAllyToAnyEmptyCell()
        {
            var (game, ally, _, enemy, enemy2) = Start(SpellIds.Teleport);
            StatusSystem.Apply(game.State, StatusLibrary.Root(1, false), ally, enemy);
            StatusSystem.Apply(game.State, StatusLibrary.Stunned(1), ally, enemy);
            ally.IsInstalled = true;
            var far = new Position(6, 6);

            Assert.Equal(7 * 7 - 4, game.GetSpellTargets(Team.Player1, new[] { AllyCell }).Count);
            Assert.Equal(SpellFailReason.InvalidTarget, FailToCast(game, Team.Player1, AllyCell, enemy2.Position.Value));
            Cast(game, AllyCell, far);

            Assert.Equal(far, ally.Position);
            Assert.Equal(0, ally.TurnState.VoluntaryCellsMoved);
        }

        [Fact]
        public void FocusMark_AddsDamageToEachDirectHit_ThisTurnOnly()
        {
            var (game, ally, ally2, enemy, _) = Start(SpellIds.FocusMark, rules => rules.Ap.StartAp = 6);
            enemy.Stats.SetShield("TEST", 90, null);
            int Taken(int amount, DamageType type)
            {
                int before = enemy.Stats.Shield;
                Hit(game, ally, enemy, amount, type);
                return before - enemy.Stats.Shield;
            }

            Cast(game, EnemyCell);

            Assert.Equal(5, Taken(2, DamageType.Direct));
            Assert.Equal(5, Taken(2, DamageType.Direct));
            Assert.Equal(2, Taken(2, DamageType.Area));
            Assert.Equal(0, Taken(0, DamageType.Direct));

            EndTurn(game);
            Assert.Null(enemy.FindStatus(StatusLibrary.FocusMarkId));
            Assert.Equal(2, Taken(2, DamageType.Direct));
        }

        [Fact]
        public void FocusMark_BonusGoesToTheGuardian()
        {
            var (game, ally, _, enemy, enemy2) = Start(SpellIds.FocusMark);
            StatusSystem.Apply(game.State, StatusLibrary.Guard(9), enemy, enemy2);
            Cast(game, EnemyCell);

            Hit(game, ally, enemy, 2);

            Assert.Equal(10, enemy.Stats.CurrentHp);
            Assert.Equal(5, enemy2.Stats.CurrentHp);
        }

        [Fact]
        public void Phalanx_ShieldsEveryAlly_AndRefillsInsteadOfStacking()
        {
            var (game, ally, ally2, enemy, _) = Start(SpellIds.Phalanx, rules => rules.Spell.CooldownTurns = 1);
            ally.Stats.SetShield("OTHER", 2, null);
            Cast(game);
            Assert.Equal((6, 4, 0), (ally.Stats.Shield, ally2.Stats.Shield, enemy.Stats.Shield));

            Hit(game, enemy, ally2, 3);
            EndTurn(game);
            EndTurn(game);
            Cast(game);
            Assert.Equal(4, ally2.Stats.Shield);
        }

        #endregion

        [Fact]
        public void CastSpellMessage_RunsThroughTheProtocol()
        {
            var (game, _, _, enemy, _) = Start(SpellIds.Stun);
            string json = ProtocolJson.Encode(new CastSpellMessage { TurnNumber = 1, Targets = new List<Position> { EnemyCell } });

            var command = Assert.IsType<CastSpellMessage>(ProtocolJson.DecodeClient(json));

            Assert.False(CommandExecutor.Execute(game, Team.Player1, new CastSpellMessage { TurnNumber = 1 }).Success);
            Assert.True(CommandExecutor.Execute(game, Team.Player1, command).Success);
            Assert.NotNull(enemy.FindStatus(StatusLibrary.StunnedId));
        }

        // 무작위 경기(복사, 복원, 잘못된 명령 검사)가 스펠을 실제로 쓰는지. 쓰지 않으면 그 검사들이 스펠을 확인하지 못한다.
        [Fact]
        public void RandomPlay_CastsEverySpell()
        {
            var cast = new HashSet<string>();
            for (int seed = 1; seed <= 24; seed++)
            {
                GameController game = RandomPlay.CreateGame(seed);
                var random = new Random(seed);
                for (int i = 0; i < 600 && !game.State.IsGameOver; i++)
                    RandomPlay.RandomStep(game, random).Apply(game);
                cast.UnionWith(game.State.Events.Since(0).OfType<SpellCastEvent>().Select(e => e.SpellId));
            }

            Assert.Equal(SpellCatalog.Create(PrototypeTestPreset.CreateSpellRules()).All.Select(spell => spell.Id).OrderBy(id => id), cast.OrderBy(id => id));
        }
    }
}
