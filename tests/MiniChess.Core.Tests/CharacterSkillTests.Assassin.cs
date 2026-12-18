using System.Collections.Generic;
using System.Linq;
using MiniChess.Core.Actions;
using MiniChess.Core.Capture;
using MiniChess.Core.Characters;
using MiniChess.Core.Characters.Pieces;
using MiniChess.Core.Combat;
using MiniChess.Core.Common;
using MiniChess.Core.Data;
using MiniChess.Core.Effects;
using MiniChess.Core.Effects.Zones;
using MiniChess.Core.Events;
using MiniChess.Core.Movement;
using MiniChess.Core.Presets;
using MiniChess.Core.Skills;
using MiniChess.Core.Skills.Areas;
using MiniChess.Core.State;
using MiniChess.Core.Statuses.Library;
using MiniChess.Core.Tests.Support;
using Xunit;

namespace MiniChess.Core.Tests
{
    public partial class CharacterSkillTests
    {
        #region Assassin

        private static UnitBaseStats Assassin() =>
            TestGame.Stats("assassin", hp: 9, attack: 4, range: 1, skills: new[] { AssassinPiece.ShurikenId, AssassinPiece.ChainSlashId });

        private static SkillResult UseChain(GameState state, Unit caster, params Position[] targets) =>
            new UseSkillAction(caster, AssassinPiece.ChainSlashId, targets).Execute(state);

        private static SkillFailReason CheckChain(GameState state, Unit caster, params Position[] targets) =>
            new UseSkillAction(caster, AssassinPiece.ChainSlashId, targets).Validate(state);

        private static List<Position> ChainCandidates(GameState state, Unit caster, params Position[] chosen) =>
            state.Skills.Find(AssassinPiece.ChainSlashId).Targeting.GetCandidates(state, caster, chosen).ToList();

        private static IEnumerable<Position> Sorted(IEnumerable<Position> cells) => cells.OrderBy(p => p.X).ThenBy(p => p.Y);

        private static SkillResult UseShuriken(GameState state, Unit caster, Position target, Position step) =>
            new UseSkillAction(caster, AssassinPiece.ShurikenId, new[] { target, step }).Execute(state);

        private static SkillFailReason CheckShuriken(GameState state, Unit caster, Position target, Position step) =>
            new UseSkillAction(caster, AssassinPiece.ShurikenId, new[] { target, step }).Validate(state);

        private static List<Position> StepCandidates(GameState state, Unit caster, Position target) =>
            state.Skills.Find(AssassinPiece.ShurikenId).Targeting.GetCandidates(state, caster, new[] { target }).ToList();

        // 수리검: 사거리 3(정사각형) 안 적 한 명 피해 2. 벽은 막지 않는다. 제자리를 고르면 움직이지 않는다
        [Fact]
        public void Shuriken_DamagesOneEnemyInSquareRange()
        {
            var (state, u) = Game()
                .WithMap(".......", ".......", ".......", ".......", ".......", "#######", ".......")
                .Place(Team.Player1, 0, 0, Assassin())
                .Place(Team.Player2, 3, 3)
                .Place(Team.Player2, 4, 0)
                .Start();
            var stay = new Position(0, 0);

            Assert.Equal(SkillFailReason.InvalidTarget, CheckShuriken(state, u[0], new Position(4, 0), stay)); // 사거리 초과

            SkillResult result = UseShuriken(state, u[0], new Position(3, 3), stay); // 대각선 3칸, 벽 줄 너머
            Assert.Equal(8, u[1].Stats.CurrentHp);
            Assert.Equal(stay, u[0].Position);
            Assert.DoesNotContain(result.Events, e => e is UnitMovedEvent);
        }

        // 던진 뒤 제자리나 상하좌우 1칸(빈 칸)으로 물러난다. 대각선, 2칸, 막힌 칸은 고를 수 없다.
        // 스킬 이동이라 이동 거리 제한에 세지 않고, AP 는 수리검 비용만 든다
        [Fact]
        public void Shuriken_RetreatsOneOrthogonalCell_AfterThrowing()
        {
            var (state, u) = Game()
                .WithRules(r => { r.Ap.MaxAp = 12; r.Ap.StartAp = 12; })
                .Place(Team.Player1, 3, 3, Assassin())
                .Place(Team.Player2, 3, 4, TestGame.Stats(hp: 10))
                .Place(Team.Player1, 2, 3)
                .Start();
            var enemy = new Position(3, 4);

            Assert.Equal(new[] { new Position(3, 2), new Position(3, 3), new Position(4, 3) },
                Sorted(StepCandidates(state, u[0], enemy)));
            Assert.Equal(SkillFailReason.InvalidTarget, CheckShuriken(state, u[0], enemy, new Position(4, 2))); // 대각선
            Assert.Equal(SkillFailReason.InvalidTarget, CheckShuriken(state, u[0], enemy, new Position(3, 1))); // 2칸

            SkillResult result = UseShuriken(state, u[0], enemy, new Position(3, 2));

            Assert.Equal(8, u[1].Stats.CurrentHp);
            Assert.Equal(new Position(3, 2), u[0].Position);
            Assert.Equal(12 - 2, state.CurrentPlayer.Ap.Current);
            Assert.Equal(0, u[0].TurnState.VoluntaryCellsMoved);
            UnitMovedEvent moved = result.Events.OfType<UnitMovedEvent>().Single();
            Assert.Equal(MoveKind.Dash, moved.Kind);
            Assert.True(moved.IsVoluntary);
        }

        // 속박 중에도 던질 수는 있지만 물러날 수는 없다(제자리만)
        [Fact]
        public void Shuriken_WhileRooted_CanThrowButOnlyStay()
        {
            var (state, u) = Game()
                .Place(Team.Player1, 3, 3, Assassin())
                .Place(Team.Player2, 3, 5, TestGame.Stats(hp: 10))
                .Start();
            Statuses.StatusSystem.Apply(state, StatusLibrary.Root(targetTurns: 1, blocksExternalMoves: false), u[0], u[1]);
            var enemy = new Position(3, 5);

            Assert.Equal(new[] { new Position(3, 3) }, StepCandidates(state, u[0], enemy));
            Assert.Equal(SkillFailReason.InvalidTarget, CheckShuriken(state, u[0], enemy, new Position(3, 2)));

            UseShuriken(state, u[0], enemy, new Position(3, 3));
            Assert.Equal(8, u[1].Stats.CurrentHp);
        }

        // 물러난 칸의 적 덫은 일반 이동처럼 발동한다
        [Fact]
        public void Shuriken_RetreatOntoEnemyTrap_TriggersIt()
        {
            var (state, u) = Game()
                .Place(Team.Player1, 3, 3, Assassin())
                .Place(Team.Player2, 3, 5, TestGame.Stats(hp: 10))
                .Start();
            var zone = new FieldZone(ChemistPiece.RootTrapId, u[1], 99, state.TurnNumber);
            CellEffectSystem.Place(state, new Position(3, 2), new RootTrap(zone, 3, StatusLibrary.Root(1, false), singleUse: true));

            UseShuriken(state, u[0], new Position(3, 5), new Position(3, 2));

            Assert.Equal(new Position(3, 2), u[0].Position);
            Assert.Equal(9 - 3, u[0].Stats.CurrentHp);
            Assert.NotNull(u[0].FindStatus(StatusLibrary.RootId));
        }

        // 한 명만 고르면 높은 피해, 마지막 대상 주변 1칸(대각선 포함) 중 고른 칸에 순간이동해 착지
        [Fact]
        public void ChainSlash_SingleTarget_DealsSingleDamage_AndWarpsToChosenLanding()
        {
            var (state, u) = Game()
                .Place(Team.Player1, 0, 0, Assassin())
                .Place(Team.Player2, 2, 2, TestGame.Stats(hp: 10))
                .Start();

            SkillResult result = UseChain(state, u[0], new Position(2, 2), new Position(2, 3));

            Assert.Equal(5, u[1].Stats.CurrentHp);
            Assert.Equal(new Position(2, 3), u[0].Position);
            Assert.Equal(MoveKind.Warp, result.Events.OfType<UnitMovedEvent>().Single().Kind);
        }

        // 첫 대상의 연쇄 거리(2, 정사각형) 안 다른 적까지 고를 수 있고, 두 명이면 각자 낮은 피해
        [Fact]
        public void ChainSlash_TwoTargets_DealsMultiDamageToEach_AndLandsNextToLast()
        {
            var (state, u) = Game()
                .Place(Team.Player1, 0, 0, Assassin())
                .Place(Team.Player2, 2, 2, TestGame.Stats(hp: 10))
                .Place(Team.Player2, 3, 4, TestGame.Stats(hp: 10))
                .Place(Team.Player2, 5, 2, TestGame.Stats(hp: 10)) // 첫 대상에서 3칸
                .Start();

            // 첫 대상 다음: 연쇄 거리 안의 다른 적 + 첫 대상 주변 1칸의 착지 칸
            Assert.Equal(
                Sorted(new[]
                {
                    new Position(3, 4),
                    new Position(1, 1), new Position(1, 2), new Position(1, 3), new Position(2, 1),
                    new Position(2, 3), new Position(3, 1), new Position(3, 2), new Position(3, 3),
                }),
                Sorted(ChainCandidates(state, u[0], new Position(2, 2))));

            // 두 명을 고른 뒤에는 두 번째 대상 주변 1칸의 착지 칸만
            Assert.Equal(
                Sorted(new[]
                {
                    new Position(2, 3), new Position(2, 4), new Position(2, 5), new Position(3, 3),
                    new Position(3, 5), new Position(4, 3), new Position(4, 4), new Position(4, 5),
                }),
                Sorted(ChainCandidates(state, u[0], new Position(2, 2), new Position(3, 4))));

            UseChain(state, u[0], new Position(2, 2), new Position(3, 4), new Position(4, 5)); // 대각선 착지

            Assert.Equal(7, u[1].Stats.CurrentHp);
            Assert.Equal(7, u[2].Stats.CurrentHp);
            Assert.Equal(10, u[3].Stats.CurrentHp);
            Assert.Equal(new Position(4, 5), u[0].Position);
        }

        // 지정 수가 바뀌는 스킬: 착지 칸을 고르면 끝. 착지 칸 없이 끝내거나 같은 적을 두 번 고른 지정은 거절
        [Fact]
        public void ChainSlash_IsCompleteOnlyAfterLanding()
        {
            var (state, u) = Game()
                .Place(Team.Player1, 0, 0, Assassin())
                .Place(Team.Player2, 2, 2)
                .Place(Team.Player2, 3, 3)
                .Start();
            SkillTargeting targeting = state.Skills.Find(AssassinPiece.ChainSlashId).Targeting;

            Assert.False(targeting.IsComplete(state, u[0], new[] { new Position(2, 2) }));
            Assert.False(targeting.IsComplete(state, u[0], new[] { new Position(2, 2), new Position(3, 3) }));
            Assert.True(targeting.IsComplete(state, u[0], new[] { new Position(2, 2), new Position(2, 3) }));
            Assert.Empty(ChainCandidates(state, u[0], new Position(2, 2), new Position(2, 3)));

            Assert.Equal(SkillFailReason.InvalidTarget, CheckChain(state, u[0], new Position(2, 2)));
            Assert.Equal(SkillFailReason.InvalidTarget, CheckChain(state, u[0], new Position(2, 2), new Position(3, 3)));
            Assert.Equal(SkillFailReason.InvalidTarget, CheckChain(state, u[0], new Position(2, 2), new Position(2, 2), new Position(2, 3)));
            Assert.Equal(SkillFailReason.InvalidTarget, CheckChain(state, u[0], new Position(2, 2), new Position(4, 4))); // 착지 칸이 아님
            Assert.Equal(SkillFailReason.None, CheckChain(state, u[0], new Position(2, 2), new Position(3, 3), new Position(3, 4)));
        }

        // 후보 중 시전자가 옮겨 갈 칸(연속 베기 착지, 수리검 물러나기)만 착지 후보다. 다음 대상(적, 장애물)은 아니다
        [Fact]
        public void LandingCandidates_AreOnlyCellsTheCasterMovesTo()
        {
            var (state, u) = Game()
                .Place(Team.Player1, 0, 0, Assassin())
                .Place(Team.Player2, 2, 2, TestGame.Stats(hp: 10))
                .Place(Team.Player2, 3, 4, TestGame.Stats(hp: 10))
                .Start();
            var obstacle = new Position(1, 2);
            CellEffectSystem.Place(state, obstacle, new Obstacle(new FieldZone(SeamstressPiece.ObstacleId, u[1], 99, state.TurnNumber), 4));
            SkillTargeting chain = state.Skills.Find(AssassinPiece.ChainSlashId).Targeting;
            SkillTargeting shuriken = state.Skills.Find(AssassinPiece.ShurikenId).Targeting;
            var first = new[] { new Position(2, 2) };

            Assert.Contains(obstacle, ChainCandidates(state, u[0]));
            Assert.Empty(chain.GetLandingCandidates(state, u[0], new Position[0]));

            List<Position> landings = chain.GetLandingCandidates(state, u[0], first).ToList();
            Assert.Equal(Sorted(ChainCandidates(state, u[0], first).Except(new[] { new Position(3, 4), obstacle })), Sorted(landings));
            Assert.Contains(new Position(2, 3), landings);
            Assert.Empty(chain.GetLandingCandidates(state, u[0], new[] { new Position(2, 2), new Position(2, 3) })); // 착지까지 고름

            Assert.Empty(shuriken.GetLandingCandidates(state, u[0], new Position[0]));
            Assert.NotEmpty(shuriken.GetLandingCandidates(state, u[0], first));
            Assert.Equal(Sorted(StepCandidates(state, u[0], new Position(2, 2))), Sorted(shuriken.GetLandingCandidates(state, u[0], first)));
        }

        // 착지할 칸(벽/유닛 없는 주변 1칸)이 없는 대상은 고를 수 없다
        [Fact]
        public void ChainSlash_TargetWithoutLanding_IsNotCandidate()
        {
            var (state, u) = Game()
                .WithMap(".......", ".......", ".......", ".......", ".......", "#######", ".......")
                .Place(Team.Player1, 0, 3, Assassin())
                .Place(Team.Player1, 2, 0)
                .Place(Team.Player1, 4, 0)
                .Place(Team.Player2, 3, 0)
                .Start();

            Assert.DoesNotContain(new Position(3, 0), ChainCandidates(state, u[0]));
        }

        // 시전자가 서 있는 칸도 착지 칸(제자리, 이동 없음)
        [Fact]
        public void ChainSlash_CanLandOnCastersOwnCell()
        {
            var (state, u) = Game()
                .Place(Team.Player1, 2, 3, Assassin())
                .Place(Team.Player2, 2, 2, TestGame.Stats(hp: 10))
                .Start();

            Assert.Contains(new Position(2, 3), ChainCandidates(state, u[0], new Position(2, 2)));

            SkillResult result = UseChain(state, u[0], new Position(2, 2), new Position(2, 3));

            Assert.Equal(5, u[1].Stats.CurrentHp);
            Assert.Equal(new Position(2, 3), u[0].Position);
            Assert.Empty(result.Events.OfType<UnitMovedEvent>());
        }

        // 대상이 죽어도 지정한 착지 칸으로 간다. 첫 대상이 죽어도 두 번째 대상은 벤다
        [Fact]
        public void ChainSlash_KillsStillLandOnChosenCell()
        {
            var (state, u) = Game()
                .Place(Team.Player1, 0, 0, Assassin())
                .Place(Team.Player2, 2, 2, TestGame.Stats(hp: 3))
                .Place(Team.Player2, 3, 3, TestGame.Stats(hp: 3))
                .Place(Team.Player2, 6, 6)
                .Start();

            UseChain(state, u[0], new Position(2, 2), new Position(3, 3), new Position(3, 2));

            Assert.False(u[1].IsAlive);
            Assert.False(u[2].IsAlive);
            Assert.Equal(new Position(3, 2), u[0].Position);
        }

        // 공통 이동 규칙: 속박 등 자발적 순간이동을 막는 상태면 사용 불가
        [Fact]
        public void ChainSlash_IsBlockedWhenRooted()
        {
            var (state, u) = Game()
                .Place(Team.Player1, 0, 0, Assassin())
                .Place(Team.Player2, 2, 2)
                .Start();
            Statuses.StatusSystem.Apply(state, StatusLibrary.Root(1, false), u[0], u[1]);

            Assert.Equal(SkillFailReason.ConditionNotMet, CheckChain(state, u[0], new Position(2, 2), new Position(2, 3)));
        }

        // 첫 대상은 사거리 안이어야 한다
        [Fact]
        public void ChainSlash_FirstTargetMustBeInRange()
        {
            var (state, u) = Game()
                .Place(Team.Player1, 0, 0, Assassin())
                .Place(Team.Player2, 4, 4)
                .Start();

            Assert.DoesNotContain(new Position(4, 4), ChainCandidates(state, u[0]));
            Assert.Equal(SkillFailReason.InvalidTarget, CheckChain(state, u[0], new Position(4, 4), new Position(4, 3)));
        }

        // 지정한 순서대로 베고, 착지 칸의 덫이 발동한다
        [Fact]
        public void ChainSlash_HitsInChosenOrder_AndLandingTriggersTrap()
        {
            var (state, u) = Game()
                .Place(Team.Player1, 0, 0, Assassin())
                .Place(Team.Player2, 2, 2, TestGame.Stats(hp: 10))
                .Place(Team.Player2, 3, 3, TestGame.Stats(hp: 10))
                .Start();
            var trapZone = new FieldZone(ChemistPiece.RootTrapId, u[2], 99, state.TurnNumber);
            CellEffectSystem.Place(state, new Position(4, 3), new RootTrap(trapZone, 2, StatusLibrary.Root(1, false), singleUse: true));

            SkillResult result = UseChain(state, u[0], new Position(2, 2), new Position(3, 3), new Position(4, 3));

            List<int> hitOrder = result.Events.OfType<UnitDamagedEvent>().Where(d => d.TargetId != u[0].Id).Select(d => d.TargetId).ToList();
            Assert.Equal(new[] { u[1].Id, u[2].Id }, hitOrder);
            Assert.Equal(new Position(4, 3), u[0].Position);
            Assert.Equal(9 - 2, u[0].Stats.CurrentHp);
            Assert.NotNull(u[0].FindStatus(StatusLibrary.RootId));
        }

        #endregion
    }
}
