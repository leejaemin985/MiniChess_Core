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
        #region Slash

        // 사거리 안(대각선 포함) 선택 칸 기준 가로 4칸, 플레이어가 시계 방향으로 회전, 범위 안 적 전원, 벽에 막히지 않음
        [Fact]
        public void Slash_HitsEveryEnemyInHorizontal4CellsAtSelectedCell_ThroughWalls()
        {
            var (state, u) = Game()
                .WithMap(".......", ".......", ".......", ".......", ".......", "...#...", ".......")
                .Place(Team.Player1, 3, 0, With(ScythePiece.SlashId))
                .Place(Team.Player2, 2, 2) // 범위 안
                .Place(Team.Player2, 5, 2) // 범위 안 (끝 칸)
                .Place(Team.Player2, 6, 2) // 범위 밖
                .Place(Team.Player1, 4, 2) // 범위 안 아군
                .Start();

            SkillResult result = Use(state, u[0], ScythePiece.SlashId, 3, 2);

            Assert.Equal(
                new[] { new Position(2, 2), new Position(3, 2), new Position(4, 2), new Position(5, 2) }.ToHashSet(),
                result.AffectedCells.ToHashSet());
            Assert.Equal(new[] { 7, 7, 10, 10 }, u.Skip(1).Select(unit => unit.Stats.CurrentHp));
        }

        [Fact]
        public void Slash_AllowsDiagonalCellsInRange_AndRotatesByPlayerChoice()
        {
            var (state, u) = Game()
                .Place(Team.Player1, 3, 3, With(ScythePiece.SlashId))
                .Place(Team.Player2, 5, 3) // 회전 범위 안
                .Place(Team.Player2, 6, 5) // 회전 전 범위에만 있음
                .Start();

            Assert.Equal(SkillFailReason.None, Check(state, u[0], ScythePiece.SlashId, 5, 5));          // 대각선
            Assert.Equal(SkillFailReason.InvalidTarget, Check(state, u[0], ScythePiece.SlashId, 6, 3)); // 사거리 초과
            Assert.Equal(SkillFailReason.InvalidTarget, Check(state, u[0], ScythePiece.SlashId, 3, 3)); // 자기 칸

            // (5,5) 기준 시계 90도 → 세로 (5,6)~(5,3)
            SkillResult result = new UseSkillAction(u[0], ScythePiece.SlashId, new Position(5, 5), AreaRotation.R90).Execute(state);

            Assert.Equal(AreaRotation.R90, result.Rotation);
            Assert.Equal(7, u[1].Stats.CurrentHp);
            Assert.Equal(10, u[2].Stats.CurrentHp);
        }

        // 중심 칸으로 벽은 고를 수 없다. 범위 안에 벽이 있어도 그 너머의 적을 벤다
        [Fact]
        public void Slash_CenterCannotBeWall_AndWallInsideTheLineDoesNotBlock()
        {
            var (state, u) = Game()
                .WithMap(".......", ".......", ".......", ".......", "....#..", ".......", ".......")
                .Place(Team.Player1, 3, 0, With(ScythePiece.SlashId))
                .Place(Team.Player2, 5, 2)
                .Start();

            Assert.Equal(SkillFailReason.InvalidTarget, Check(state, u[0], ScythePiece.SlashId, 4, 2));

            Use(state, u[0], ScythePiece.SlashId, 3, 2); // (2..5, 2), (4,2) 는 벽
            Assert.Equal(7, u[1].Stats.CurrentHp);
        }

        #endregion

        #region Shadow clone

        private static UnitBaseStats Scythe(int range = 1) =>
            TestGame.Stats("scythe", range: range, skills: new[] { ScythePiece.SlashId, ScythePiece.ShadowCloneId });

        private static Unit CloneOf(GameState state, Unit owner) =>
            state.GetPlayer(owner.Team).Units.Single(unit => unit.SummonOwner == owner && unit.IsAlive);

        // 소환한 턴에도 본체는 계속 행동할 수 있고, 분신은 그 턴부터 팀 AP 로 이동/공격
        [Fact]
        public void ShadowClone_SummonsAdjacent_OwnerKeepsActing_CloneActsSameTurnWithTeamAp()
        {
            var (state, u) = Game()
                .Place(Team.Player1, 3, 0, Scythe())
                .Place(Team.Player2, 3, 3)
                .WithRules(r => r.Ap.StartAp = 6)
                .Start();

            Use(state, u[0], ScythePiece.ShadowCloneId, 3, 1);
            Unit clone = CloneOf(state, u[0]);

            Assert.True(clone.IsSummon);
            Assert.Equal(new Position(3, 1), clone.Position);
            Assert.Equal(4, clone.Stats.CurrentHp);
            Assert.False(u[0].TurnState.ActionsEnded);
            Assert.Equal(MoveFailReason.None, new MoveAction(u[0], new Position(2, 0)).Validate(state));

            new MoveAction(clone, new Position(3, 2)).Execute(state);
            AttackResult attack = new AttackAction(clone, u[1]).Execute(state);

            Assert.Equal(0, attack.Damage);
            Assert.NotNull(u[1].FindStatus(StatusLibrary.CurseMarkId));
            Assert.Equal(0, state.CurrentPlayer.Ap.Current); // 6 - 소환 3 - 이동 1 - 공격 2
        }

        // 분신도 다른 유닛처럼 이동 칸마다 AP 를 쓴다.
        [Fact]
        public void ShadowClone_PaysApPerCellLikeOtherUnits()
        {
            var (state, u) = Game()
                .Place(Team.Player1, 3, 0, Scythe())
                .Place(Team.Player2, 6, 6)
                .WithRules(r => r.Ap.StartAp = 6)
                .Start();
            Use(state, u[0], ScythePiece.ShadowCloneId, 3, 1);
            Unit clone = CloneOf(state, u[0]);

            new MoveAction(clone, new Position(3, 3)).Execute(state);

            Assert.Equal(1, state.CurrentPlayer.Ap.Current); // 6 - 소환 3 - 분신 2칸 2
        }

        [Fact]
        public void ShadowClone_TargetsEmptyNeighborsIncludingDiagonals()
        {
            var (state, u) = Game()
                .Place(Team.Player1, 3, 0, Scythe())
                .Place(Team.Player1, 2, 0)
                .Place(Team.Player2, 6, 6)
                .Start();

            Assert.Equal(SkillFailReason.None, Check(state, u[0], ScythePiece.ShadowCloneId, 4, 1));          // 대각선
            Assert.Equal(SkillFailReason.InvalidTarget, Check(state, u[0], ScythePiece.ShadowCloneId, 3, 2)); // 2칸
            Assert.Equal(SkillFailReason.InvalidTarget, Check(state, u[0], ScythePiece.ShadowCloneId, 2, 0)); // 유닛
            Assert.Equal(SkillFailReason.None, Check(state, u[0], ScythePiece.ShadowCloneId, 4, 0));
        }

        [Fact]
        public void ShadowClone_OnlyOneAlive_CanResummonAfterItDies()
        {
            var (state, u) = Game()
                .Place(Team.Player1, 3, 0, Scythe())
                .Place(Team.Player2, 6, 6)
                .Start();
            Use(state, u[0], ScythePiece.ShadowCloneId, 3, 1);
            EndTurn(state);
            EndTurn(state);

            Assert.Equal(SkillFailReason.ConditionNotMet, Check(state, u[0], ScythePiece.ShadowCloneId, 4, 0));

            Unit clone = CloneOf(state, u[0]);
            DamageSystem.Apply(state, new DamageRequest(null, clone, clone.Stats.CurrentHp, DamageType.Direct));
            Assert.Equal(SkillFailReason.None, Check(state, u[0], ScythePiece.ShadowCloneId, 4, 0));
        }

        // 본체가 죽으면 분신도 사라진다. 분신이 죽어도 이미 건 표식은 유지
        [Fact]
        public void ShadowClone_DiesWithOwner_ButMarkSurvivesCloneDeath()
        {
            var (state, u) = Game()
                .Place(Team.Player1, 3, 0, Scythe())
                .Place(Team.Player1, 6, 0)
                .Place(Team.Player2, 3, 2)
                .WithRules(r => r.Ap.StartAp = 6)
                .Start();
            Use(state, u[0], ScythePiece.ShadowCloneId, 3, 1);
            Unit clone = CloneOf(state, u[0]);
            new AttackAction(clone, u[2]).Execute(state);

            DamageSystem.Apply(state, new DamageRequest(null, u[0], 99, DamageType.Direct));

            Assert.False(clone.IsAlive);
            Assert.False(clone.IsPlaced);
            Assert.NotNull(u[2].FindStatus(StatusLibrary.CurseMarkId));
        }

        // 분신은 점령을 진행하지 못한다
        [Fact]
        public void ShadowClone_OnCaptureTile_DoesNotProgressCapture()
        {
            var (state, u) = Game()
                .WithMap(".......", ".......", ".......", "...C...", ".......", ".......", ".......")
                .Place(Team.Player1, 3, 2, Scythe())
                .Place(Team.Player2, 6, 6)
                .Start();
            Use(state, u[0], ScythePiece.ShadowCloneId, 3, 3); // 점령 칸에 소환
            EndTurn(state);
            EndTurn(state);

            Assert.Equal(0, state.Capture.GetProgress(Team.Player1));
        }

        // 분신은 일반 아군처럼 보호막, 호위, 실 관문의 대상이 된다
        [Fact]
        public void Clone_CanBeTargetedByAllySupportSkills()
        {
            var (state, u) = Game()
                .Place(Team.Player1, 3, 0, Scythe())
                .Place(Team.Player1, 2, 2, With(GardenerPiece.SingleShieldId))
                .Place(Team.Player1, 4, 2, With(ChainGuardPiece.GuardId))
                .Place(Team.Player1, 3, 3, With(SeamstressPiece.WarpId))
                .Place(Team.Player2, 6, 6)
                .WithRules(r => r.Ap.StartAp = 6)
                .Start();
            Use(state, u[0], ScythePiece.ShadowCloneId, 3, 1);

            Assert.Equal(SkillFailReason.None, Check(state, u[1], GardenerPiece.SingleShieldId, 3, 1));
            Assert.Equal(SkillFailReason.None, Check(state, u[2], ChainGuardPiece.GuardId, 3, 1));
            Assert.Equal(SkillFailReason.None,
                new UseSkillAction(u[3], SeamstressPiece.WarpId, new[] { new Position(3, 1), new Position(2, 1) }).Validate(state));
        }

        #endregion

        #region Curse mark

        // 저주 표식은 지속 제한이 없고 발동할 때까지 남는다
        [Fact]
        public void CurseMark_HasNoDuration_LastsUntilTriggered()
        {
            var (state, u) = Game()
                .Place(Team.Player1, 3, 0, Scythe(range: 2))
                .Place(Team.Player2, 3, 2)
                .WithRules(r => r.Ap.StartAp = 6)
                .Start();
            Use(state, u[0], ScythePiece.ShadowCloneId, 3, 1);
            new AttackAction(CloneOf(state, u[0]), u[1]).Execute(state);

            for (int i = 0; i < 10; i++)
                EndTurn(state);

            Assert.NotNull(u[1].FindStatus(StatusLibrary.CurseMarkId));
            Assert.True(u[1].FindStatus(StatusLibrary.CurseMarkId).Definition.IsPermanent);
        }

        // 본체의 유효 타격 시 표식 소모, 추가 피해 1회
        [Fact]
        public void CurseMark_OwnerBasicAttack_ConsumesMarkAndAddsBonus()
        {
            var (state, u) = Game()
                .Place(Team.Player1, 3, 0, Scythe(range: 2))
                .Place(Team.Player2, 3, 2)
                .WithRules(r => r.Ap.StartAp = 6)
                .Start();
            Use(state, u[0], ScythePiece.ShadowCloneId, 3, 1);
            new AttackAction(CloneOf(state, u[0]), u[1]).Execute(state);
            EndTurn(state);
            EndTurn(state);

            AttackResult result = new AttackAction(u[0], u[1]).Execute(state);

            Assert.Equal(5, u[1].Stats.CurrentHp); // 기본 3 + 표식 2
            Assert.Null(u[1].FindStatus(StatusLibrary.CurseMarkId));
            Assert.Contains(result.Events, e => e is UnitDamagedEvent d && d.Type == DamageType.MarkBonus);
        }

        [Fact]
        public void CurseMark_SlashFromOwner_AlsoConsumesMark()
        {
            var (state, u) = Game()
                .Place(Team.Player1, 3, 0, Scythe())
                .Place(Team.Player2, 3, 2)
                .WithRules(r => r.Ap.StartAp = 6)
                .Start();
            Use(state, u[0], ScythePiece.ShadowCloneId, 4, 0);
            Unit clone = CloneOf(state, u[0]);
            new MoveAction(clone, new Position(4, 1)).Execute(state);
            EndTurn(state);
            EndTurn(state);
            new AttackAction(clone, u[1]).Execute(state);

            Use(state, u[0], ScythePiece.SlashId, 3, 2);

            Assert.Equal(5, u[1].Stats.CurrentHp); // 베기 3 + 표식 2
            Assert.Null(u[1].FindStatus(StatusLibrary.CurseMarkId));
        }

        [Fact]
        public void CurseMark_OtherAttackers_DoNotTriggerIt()
        {
            var (state, u) = Game()
                .Place(Team.Player1, 3, 0, Scythe())
                .Place(Team.Player1, 2, 2)
                .Place(Team.Player2, 3, 2)
                .WithRules(r => r.Ap.StartAp = 6)
                .Start();
            Use(state, u[0], ScythePiece.ShadowCloneId, 3, 1);
            new AttackAction(CloneOf(state, u[0]), u[2]).Execute(state);
            state.GetPlayer(Team.Player1).Ap.Recover(6);

            new AttackAction(u[1], u[2]).Execute(state);

            Assert.Equal(7, u[2].Stats.CurrentHp);
            Assert.NotNull(u[2].FindStatus(StatusLibrary.CurseMarkId));
        }

        // 기본 피해가 보호막에 모두 흡수돼도 표식은 발동한다
        [Fact]
        public void CurseMark_TriggersEvenWhenBaseDamageIsFullyAbsorbed()
        {
            var (state, u) = Game()
                .Place(Team.Player1, 3, 0, Scythe(range: 2))
                .Place(Team.Player2, 3, 2)
                .WithRules(r => r.Ap.StartAp = 6)
                .Start();
            Use(state, u[0], ScythePiece.ShadowCloneId, 3, 1);
            new AttackAction(CloneOf(state, u[0]), u[1]).Execute(state);
            EndTurn(state);
            EndTurn(state);
            DamageSystem.AddShield(state, u[1], "TEST", 10, source: null);

            AttackResult result = new AttackAction(u[0], u[1]).Execute(state);

            Assert.Equal(10, u[1].Stats.CurrentHp);
            Assert.Equal(10 - 3 - 2, u[1].Stats.Shield); // 기본 3 과 표식 2 모두 보호막이 흡수
            Assert.Null(u[1].FindStatus(StatusLibrary.CurseMarkId));
            Assert.Contains(result.Events, e => e is UnitDamagedEvent d && d.Type == DamageType.MarkBonus);
        }

        // 호위자가 기본 피해를 모두 대신 받아도 표식은 발동하고, 추가 피해는 호위하지 않으므로 대상이 받는다
        [Fact]
        public void CurseMark_TriggersWhenGuardTakesTheHit_AndBonusHitsTheTarget()
        {
            var (state, u) = Game()
                .Place(Team.Player1, 3, 0, Scythe(range: 2))
                .Place(Team.Player2, 3, 2)
                .Place(Team.Player2, 4, 3)
                .WithRules(r => r.Ap.StartAp = 6)
                .Start();
            Use(state, u[0], ScythePiece.ShadowCloneId, 3, 1);
            new AttackAction(CloneOf(state, u[0]), u[1]).Execute(state);
            EndTurn(state);
            EndTurn(state);
            Statuses.StatusSystem.Apply(state, StatusLibrary.Guard(2), u[1], u[2]);

            new AttackAction(u[0], u[1]).Execute(state);

            Assert.Equal(10 - 2, u[1].Stats.CurrentHp);
            Assert.Equal(10 - 3, u[2].Stats.CurrentHp);
            Assert.Null(u[1].FindStatus(StatusLibrary.CurseMarkId));
        }

        #endregion

        #region Clone swap

        private static UnitBaseStats ScytheWithSwap() =>
            TestGame.Stats("scythe", skills: new[] { ScythePiece.SlashId, ScythePiece.ShadowCloneId, ScythePiece.CloneSwapId });

        [Fact]
        public void CloneSwap_IsAnExtraAbility_NotASkillSlot()
        {
            CharacterDefinition scythe = PieceModules.CreateDefinitions().Single(c => c.Id == ScythePiece.PieceId);

            Assert.DoesNotContain(ScythePiece.CloneSwapId, scythe.SkillSlots);
            Assert.Contains(ScythePiece.CloneSwapId, scythe.ExtraSkillIds);
        }

        // AP 1, 거리 무제한, 교환 후 본체 공격 가능
        [Fact]
        public void CloneSwap_SwapsWithFarClone_ThenOwnerCanStillAttack()
        {
            var (state, u) = Game()
                .Place(Team.Player1, 3, 0, ScytheWithSwap())
                .Place(Team.Player2, 3, 5)
                .WithRules(r => r.Ap.StartAp = 6)
                .Start();
            Use(state, u[0], ScythePiece.ShadowCloneId, 3, 1);
            Unit clone = CloneOf(state, u[0]);
            new MoveAction(clone, new Position(3, 4)).Execute(state);
            EndTurn(state);
            EndTurn(state);
            int apBefore = state.CurrentPlayer.Ap.Current;

            Use(state, u[0], ScythePiece.CloneSwapId, 3, 4);

            Assert.Equal(new Position(3, 4), u[0].Position);
            Assert.Equal(new Position(3, 0), clone.Position);
            Assert.Equal(apBefore - 1, state.CurrentPlayer.Ap.Current);
            Assert.Equal(AttackFailReason.None, new AttackAction(u[0], u[1]).Validate(state));
        }

        // 분신이 행동한 뒤에도 교환할 수 있고, 분신의 행동 기록은 그대로다
        [Fact]
        public void CloneSwap_AfterCloneActed_KeepsClonesActionRecord()
        {
            var (state, u) = Game()
                .Place(Team.Player1, 3, 0, ScytheWithSwap())
                .Place(Team.Player2, 3, 2, TestGame.Stats(hp: 20))
                .WithRules(r => r.Ap.StartAp = 6)
                .Start();
            Use(state, u[0], ScythePiece.ShadowCloneId, 3, 1);
            Unit clone = CloneOf(state, u[0]);
            new AttackAction(clone, u[1]).Execute(state);

            Use(state, u[0], ScythePiece.CloneSwapId, 3, 1);

            Assert.Equal(new Position(3, 1), u[0].Position);
            Assert.Equal(new Position(3, 0), clone.Position);
            Assert.True(clone.TurnState.BasicAttackUsed);
        }

        // 분신은 점령을 유지하지 못한다: 점령 칸의 본체가 분신과 자리를 바꾸면 진행도가 바로 0 이 되고, 분신은 진행하지 못한다
        [Fact]
        public void CloneSwap_OwnerLeavesCaptureTile_CloneCannotKeepIt()
        {
            var (state, u) = Game()
                .WithMap(".......", ".......", ".......", "...C...", ".......", ".......", ".......")
                .Place(Team.Player1, 3, 3, ScytheWithSwap())
                .Place(Team.Player2, 6, 6)
                .WithRules(r => r.Ap.StartAp = 6)
                .Start();
            Assert.Equal(1, state.Capture.GetProgress(Team.Player1));

            Use(state, u[0], ScythePiece.ShadowCloneId, 3, 2);
            Use(state, u[0], ScythePiece.CloneSwapId, 3, 2);

            Assert.Equal(new Position(3, 3), CloneOf(state, u[0]).Position);
            Assert.Equal(0, state.Capture.GetProgress(Team.Player1));
            EndTurn(state);
            EndTurn(state);
            Assert.Equal(0, state.Capture.GetProgress(Team.Player1));
        }

        // 소환한 턴에도 바로 교환할 수 있고, 공격 후에도 교환할 수 있다
        [Fact]
        public void CloneSwap_AllowedOnSummonTurn_AndAfterAttacking()
        {
            var (state, u) = Game()
                .Place(Team.Player1, 3, 0, ScytheWithSwap())
                .Place(Team.Player2, 4, 1)
                .WithRules(r => r.Ap.StartAp = 6)
                .Start();
            Use(state, u[0], ScythePiece.ShadowCloneId, 3, 1);
            Assert.Equal(SkillFailReason.None, Check(state, u[0], ScythePiece.CloneSwapId, 3, 1));

            EndTurn(state);
            EndTurn(state);
            new AttackAction(u[0], u[1]).Execute(state);

            Assert.Equal(SkillFailReason.None, Check(state, u[0], ScythePiece.CloneSwapId, 3, 1));
        }

        [Fact]
        public void CloneSwap_RequiresLivingClone_AndUnrootedOwner()
        {
            var (state, u) = Game()
                .Place(Team.Player1, 3, 0, ScytheWithSwap())
                .Place(Team.Player2, 6, 6)
                .Start();
            Assert.Equal(SkillFailReason.InvalidTarget, Check(state, u[0], ScythePiece.CloneSwapId, 3, 1)); // 분신 없음

            Use(state, u[0], ScythePiece.ShadowCloneId, 3, 1);
            EndTurn(state);
            EndTurn(state);
            Statuses.StatusSystem.Apply(state, StatusLibrary.Root(targetTurns: 1, blocksExternalMoves: false), u[0], u[1]);

            Assert.Equal(SkillFailReason.ConditionNotMet, Check(state, u[0], ScythePiece.CloneSwapId, 3, 1));
        }

        #endregion

        #region Clone blink

        // 분신 전용 그림자 도약: 사거리 4(대각선 포함) 안의 빈 칸으로 순간이동하고, 벽을 넘는다. 소환한 턴에도 쓸 수 있다
        [Fact]
        public void CloneBlink_WarpsCloneToEmptyCellInRange_OverWalls()
        {
            var (state, u) = Game()
                .WithMap(".......", ".......", ".......", ".......", "##.####", ".......", ".......")
                .Place(Team.Player1, 3, 0, Scythe())
                .Place(Team.Player2, 0, 4)
                .WithRules(r => r.Ap.StartAp = 6)
                .Start();
            Use(state, u[0], ScythePiece.ShadowCloneId, 3, 1);
            Unit clone = CloneOf(state, u[0]);

            Assert.Contains(ScythePiece.CloneBlinkId, clone.Stats.Base.SkillIds);
            Assert.Equal(SkillFailReason.None, Check(state, clone, ScythePiece.CloneBlinkId, 6, 5));          // 대각선 4칸
            Assert.Equal(SkillFailReason.InvalidTarget, Check(state, clone, ScythePiece.CloneBlinkId, 3, 6)); // 5칸
            Assert.Equal(SkillFailReason.InvalidTarget, Check(state, clone, ScythePiece.CloneBlinkId, 0, 4)); // 유닛
            Assert.Equal(SkillFailReason.InvalidTarget, Check(state, clone, ScythePiece.CloneBlinkId, 3, 2)); // 벽
            Assert.Equal(SkillFailReason.SkillNotOwned, Check(state, u[0], ScythePiece.CloneBlinkId, 3, 3));  // 본체는 못 씀

            Use(state, clone, ScythePiece.CloneBlinkId, 3, 5);

            Assert.Equal(new Position(3, 5), clone.Position);
            Assert.Equal(2, state.CurrentPlayer.Ap.Current); // 6 - 소환 3 - 도약 1
            UnitMovedEvent moved = state.Events.All.OfType<UnitMovedEvent>().Last();
            Assert.Equal(MoveKind.Warp, moved.Kind);
            Assert.Equal(clone.Id, moved.InitiatorId);
            Assert.Equal(SkillFailReason.AlreadyUsedThisTurn, Check(state, clone, ScythePiece.CloneBlinkId, 3, 3));
        }

        [Fact]
        public void CloneBlink_BlockedWhileCloneIsRooted()
        {
            var (state, u) = Game()
                .Place(Team.Player1, 3, 0, Scythe())
                .Place(Team.Player2, 6, 6)
                .Start();
            Use(state, u[0], ScythePiece.ShadowCloneId, 3, 1);
            Unit clone = CloneOf(state, u[0]);
            EndTurn(state);
            EndTurn(state);

            Statuses.StatusSystem.Apply(state, StatusLibrary.Root(targetTurns: 1, blocksExternalMoves: false), clone, u[1]);

            Assert.Equal(SkillFailReason.ConditionNotMet, Check(state, clone, ScythePiece.CloneBlinkId, 3, 3));
        }

        #endregion
    }
}
