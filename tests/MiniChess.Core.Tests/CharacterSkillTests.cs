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
    /// <summary>
    /// 구현된 캐릭터 스킬 동작 검증. 캐릭터별 파일(CharacterSkillTests.{캐릭터}.cs)로 나눈 partial 클래스이며,
    /// 이 파일에는 공용 도우미와 캐릭터와 무관한 영역(설정, 기절, 사거리)이 있다. 수치는 PrototypeTestPreset, 규칙은 TestGame.CreateRules 를 쓴다.
    /// </summary>
    public partial class CharacterSkillTests
    {
        private static SkillDefinition[] PresetSkills() =>
            PieceModules.CreateSkillCatalog(PrototypeTestPreset.CreateSkillTuning()).All.ToArray();

        private static TestGame Game() => new TestGame().WithSkills(PresetSkills());

        private static UnitBaseStats With(string skill, int hp = 10) => TestGame.Stats(skill, hp: hp, skills: skill);

        private static UnitBaseStats With(string skill1, string skill2) => TestGame.Stats("dual", skills: new[] { skill1, skill2 });

        private static void EndTurn(GameState state) => new EndTurnAction(state.CurrentTeam).Execute(state);

        private static SkillResult Use(GameState state, Unit caster, string skill, int x, int y) =>
            new UseSkillAction(caster, skill, new Position(x, y)).Execute(state);

        private static SkillFailReason Check(GameState state, Unit caster, string skill, int x, int y) =>
            new UseSkillAction(caster, skill, new Position(x, y)).Validate(state);

        #region Config

        [Fact]
        public void PresetTuning_MakesAllImplementedSkillsUsable()
        {
            SkillDefinition[] skills = PresetSkills();

            Assert.Equal(26, skills.Length); // 슬롯 24 + 고유 기능 2(분신 교환, 해체)
            Assert.All(skills, s => Assert.Empty(s.GetConfigIssues()));
        }

        [Fact]
        public void EmptyTuning_ReportsEveryMissingValueByName()
        {
            SkillDefinition[] skills = PieceModules.CreateSkillCatalog(new SkillTuning()).All.ToArray();

            Assert.All(skills, s => Assert.NotEmpty(s.GetConfigIssues()));

            List<string> trap = skills.Single(s => s.Id == ChemistPiece.RootTrapId).GetConfigIssues();
            Assert.Contains("CHEMIST_ROOT_TRAP.ApCost 미설정", trap);
            Assert.Contains("CHEMIST_ROOT_TRAP.SingleUse 미설정", trap);
            Assert.Contains("CHEMIST_ROOT_TRAP.Root.BlocksExternalMoves 미설정", trap);
        }

        [Fact]
        public void RosterSkillSlots_ReferToImplementedSkills()
        {
            var ids = PresetSkills().Select(s => s.Id).ToHashSet();
            var slotted = PieceModules.CreateDefinitions().SelectMany(c => c.SkillSlots).Where(id => id != null).ToList();

            Assert.Equal(24, slotted.Count);
            Assert.All(slotted, id => Assert.Contains(id, ids));
        }

        #endregion

        #region Stun

        // 기절 중에는 스스로 하는 행동(이동, 기본 공격, 스킬)을 아무것도 할 수 없다
        [Fact]
        public void Stunned_BlocksEveryOwnAction()
        {
            var (state, u) = Game()
                .Place(Team.Player1, 0, 0, With(WarriorPiece.SmashId))
                .Place(Team.Player2, 0, 1)
                .Start();

            Statuses.StatusSystem.Apply(state, StatusLibrary.Stunned(1), u[0], u[1]);

            Assert.Equal(MoveFailReason.Stunned, new MoveAction(u[0], new Position(1, 0)).Validate(state));
            Assert.Equal(AttackFailReason.BlockedByStatus, new AttackAction(u[0], u[1]).Validate(state));
            Assert.Equal(SkillFailReason.BlockedByStatus, Check(state, u[0], WarriorPiece.SmashId, 0, 1));
        }

        // 기절은 장애물 공격도 막는다. 회복은 그대로 받고, 다시 걸면 남은 횟수를 갱신한다
        [Fact]
        public void Stunned_BlocksObstacleAttack_StillHealed_AndRefreshesOnReapply()
        {
            var (state, u) = Game()
                .Place(Team.Player1, 0, 0)
                .Place(Team.Player2, 6, 6)
                .Start();
            CellEffectSystem.Place(state, new Position(1, 0), new Obstacle(new FieldZone(SeamstressPiece.ObstacleId, u[1], 99, state.TurnNumber), 4));
            DamageSystem.Apply(state, new DamageRequest(null, u[0], 5, DamageType.Direct));
            Statuses.StatusSystem.Apply(state, StatusLibrary.Stunned(2), u[0], u[1]);

            Assert.Equal(AttackFailReason.BlockedByStatus, new AttackObstacleAction(u[0], new Position(1, 0)).Validate(state));
            Assert.Equal(2, DamageSystem.Heal(state, null, u[0], 2));

            EndTurn(state); EndTurn(state); EndTurn(state); // 걸린 턴은 세지 않고, 다음 자기 턴 종료에 2 → 1
            Assert.Equal(1, Assert.Single(u[0].Statuses).Remaining);

            Statuses.StatusSystem.Apply(state, StatusLibrary.Stunned(2), u[0], u[1]);
            Assert.Equal(2, Assert.Single(u[0].Statuses).Remaining);
        }

        // 다른 유닛이 일으키는 일(강제 이동, 피해, 대상 지정)은 그대로 받는다
        [Fact]
        public void Stunned_StillReceivesExternalMovesDamageAndTargeting()
        {
            var (state, u) = Game()
                .Place(Team.Player1, 0, 0)
                .Place(Team.Player2, 0, 1)
                .Start();

            Statuses.StatusSystem.Apply(state, StatusLibrary.Stunned(1), u[0], u[1]);

            foreach (MoveKind kind in new[] { MoveKind.Knockback, MoveKind.Swap, MoveKind.Warp })
                Assert.Equal(MoveBlockReason.None, MovementControl.Check(state, u[0], u[1], kind, 1));
            Assert.Equal(MoveBlockReason.Stunned, MovementControl.Check(state, u[0], u[0], MoveKind.Warp, 1));
            Assert.True(u[0].IsTargetable);

            int hp = u[0].Stats.CurrentHp;
            DamageSystem.Apply(state, new DamageRequest(u[1], u[0], 2, DamageType.Direct));
            Assert.Equal(hp - 2, u[0].Stats.CurrentHp);
        }

        // 모든 상태이상의 지속은 걸린 유닛의 턴 종료로 센다(걸린 그 턴은 세지 않음)
        [Fact]
        public void Stunned_LastsUntilTheEndOfTheTargetsNextTurn()
        {
            var (state, u) = Game()
                .Place(Team.Player1, 0, 0)
                .Place(Team.Player2, 6, 6)
                .Start();

            Statuses.StatusSystem.Apply(state, StatusLibrary.Stunned(1), u[0], u[1]);

            EndTurn(state); // Player1 의 걸린 턴: 세지 않음
            EndTurn(state);
            Assert.NotNull(u[0].FindStatus(StatusLibrary.StunnedId));

            EndTurn(state); // Player1 의 다음 턴 종료
            Assert.Null(u[0].FindStatus(StatusLibrary.StunnedId));
        }

        #endregion

        #region Reach

        // 사거리 미리보기: 대상이 없거나 지금 쓸 수 없어도 사거리 안의 벽 아닌 칸 전부(시전자 칸 제외)
        [Fact]
        public void SkillReach_IsRangeCells_EvenWithoutTargets()
        {
            var (state, u) = Game()
                .WithMap(".......", ".......", ".......", ".......", ".......", "..#....", ".......")
                .Place(Team.Player1, 1, 0, With(WarriorPiece.SmashId))
                .Place(Team.Player2, 6, 6)
                .Start();
            var game = new MiniChess.Core.Controller.GameController(state);

            Assert.Empty(game.GetSkillTargets(u[0].Id, WarriorPiece.SmashId));
            var reach = game.GetSkillReach(u[0].Id, WarriorPiece.SmashId);
            Assert.Equal(4, reach.Count); // (0,0),(2,0),(0,1),(1,1) — (2,1) 벽, 시전자 칸 제외
            Assert.DoesNotContain(new Position(2, 1), reach);
            Assert.DoesNotContain(new Position(1, 0), reach);
        }

        #endregion
    }
}
