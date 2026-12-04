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
    /// 구현된 캐릭터 스킬 동작 검증. 수치는 PrototypeTestPreset 의 임시값을 사용한다(규칙은 TestGame 의 AP 6/4/4).
    /// </summary>
    public class CharacterSkillTests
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

        #region Single target

        [Fact]
        public void WarriorSmash_HitsAdjacentEnemyOnly()
        {
            var (state, u) = Game()
                .Place(Team.Player1, 2, 2, With(WarriorPiece.SmashId))
                .Place(Team.Player2, 3, 3)
                .Place(Team.Player2, 4, 2)
                .Start();

            Assert.Equal(SkillFailReason.InvalidTarget, Check(state, u[0], WarriorPiece.SmashId, 4, 2));

            Use(state, u[0], WarriorPiece.SmashId, 3, 3);

            Assert.Equal(5, u[1].Stats.CurrentHp);
        }

        [Fact]
        public void ArcherAimedShot_ReachesItsRange()
        {
            var (state, u) = Game()
                .Place(Team.Player1, 0, 0, With(ArcherPiece.AimedShotId))
                .Place(Team.Player2, 5, 5)
                .Place(Team.Player2, 6, 6)
                .Start();

            Assert.Equal(SkillFailReason.InvalidTarget, Check(state, u[0], ArcherPiece.AimedShotId, 6, 6));

            Use(state, u[0], ArcherPiece.AimedShotId, 5, 5);

            Assert.Equal(7, u[1].Stats.CurrentHp);
        }

        // 명세 14: "압축열탄 화상" → 대상 소유자 Turn End 에 피해
        [Fact]
        public void FlameCompressedShell_ImpactThenBurnOnTargetOwnersTurnEnds()
        {
            var (state, u) = Game()
                .Place(Team.Player1, 0, 0, With(FlamePiece.CompressedShellId))
                .Place(Team.Player2, 2, 2)
                .Start();

            Use(state, u[0], FlamePiece.CompressedShellId, 2, 2);
            Assert.Equal(7, u[1].Stats.CurrentHp);

            EndTurn(state); // P1 종료: 화상 없음
            Assert.Equal(7, u[1].Stats.CurrentHp);

            EndTurn(state); // P2 종료: 화상 1회
            Assert.Equal(6, u[1].Stats.CurrentHp);

            EndTurn(state);
            EndTurn(state); // P2 종료: 화상 2회째, 만료
            Assert.Equal(5, u[1].Stats.CurrentHp);
            Assert.Empty(u[1].Statuses);
        }

        [Fact]
        // 사용자 확정: 화상은 출처별. 다른 유닛이 건 화상은 따로 걸리고, 같은 유닛이 같은 스킬로 다시 걸면 갱신
        public void FlameCompressedShell_OtherCasterStacksSeparately_SameCasterRefreshes()
        {
            var (state, u) = Game()
                .Place(Team.Player1, 0, 0, With(FlamePiece.CompressedShellId))
                .Place(Team.Player1, 1, 0, With(FlamePiece.CompressedShellId))
                .Place(Team.Player2, 2, 2, TestGame.Stats(hp: 20))
                .WithRules(r => r.Ap.StartAp = 6)
                .Start();

            Use(state, u[0], FlamePiece.CompressedShellId, 2, 2);
            Use(state, u[1], FlamePiece.CompressedShellId, 2, 2);

            Assert.Equal(2, u[2].Statuses.Count);
            EndTurn(state);
            EndTurn(state);
            Assert.Equal(12, u[2].Stats.CurrentHp); // 즉시 3 × 2, 화상 1 × 2건

            Use(state, u[0], FlamePiece.CompressedShellId, 2, 2); // 같은 유닛·스킬: 갱신
            Assert.Equal(new[] { 2, 1 }, u[2].Statuses.Select(s => s.Remaining));
        }

        [Fact]
        public void ChainBind_RootsTargetForItsNextTurn_ButAllowsAttack()
        {
            var (state, u) = Game()
                .Place(Team.Player1, 0, 0, With(ChainGuardPiece.ChainBindId))
                .Place(Team.Player2, 1, 1, TestGame.Stats(hp: 20))
                .Start();

            Use(state, u[0], ChainGuardPiece.ChainBindId, 1, 1);
            EndTurn(state);

            Assert.Equal(MoveFailReason.Rooted, new MoveAction(u[1], new Position(1, 2)).Validate(state));
            Assert.Equal(AttackFailReason.None, new AttackAction(u[1], u[0]).Validate(state));

            EndTurn(state);
            EndTurn(state);
            Assert.Equal(MoveFailReason.None, new MoveAction(u[1], new Position(1, 2)).Validate(state));
        }

        #endregion

        #region Root trap

        [Fact]
        public void RootTrap_StopsEnemyMove_DamagesRoots_AndIsConsumed()
        {
            var (state, u) = Game()
                .Place(Team.Player1, 0, 0, With(ChemistPiece.RootTrapId))
                .Place(Team.Player2, 0, 4)
                .Start();

            Use(state, u[0], ChemistPiece.RootTrapId, 0, 2);
            EndTurn(state);

            MovementResult move = new MoveAction(u[1], new Position(0, 1)).Execute(state);

            Assert.Equal(new Position(0, 2), move.StoppedAt);
            Assert.Equal(6, u[1].Stats.CurrentHp);
            Assert.NotNull(u[1].FindStatus(StatusLibrary.RootId));
            Assert.Null(state.Board.GetCell(new Position(0, 2)).GetEffect(CellEffectLayer.Trap));
            Assert.Equal(MoveFailReason.Rooted, new MoveAction(u[1], new Position(1, 2)).Validate(state));
        }

        // 자기 턴에 덫을 밟으면 남은 턴 + 다음 자기 턴까지 속박 (부여 턴 종료는 세지 않음)
        [Fact]
        public void RootTrap_TriggeredOnOwnTurn_RootsThroughNextOwnTurn()
        {
            var (state, u) = Game()
                .Place(Team.Player1, 0, 0, With(ChemistPiece.RootTrapId))
                .Place(Team.Player2, 0, 4)
                .Start();
            Use(state, u[0], ChemistPiece.RootTrapId, 0, 2);
            EndTurn(state);
            new MoveAction(u[1], new Position(0, 1)).Execute(state);

            EndTurn(state); // P2 종료 (부여 턴, 세지 않음)
            EndTurn(state); // P1 종료
            Assert.Equal(MoveFailReason.Rooted, new MoveAction(u[1], new Position(1, 2)).Validate(state));

            EndTurn(state); // P2 종료: 만료
            EndTurn(state);
            Assert.Equal(MoveFailReason.None, new MoveAction(u[1], new Position(1, 2)).Validate(state));
        }

        [Fact]
        public void RootTrap_IsNotTriggeredByAllies()
        {
            var (state, u) = Game()
                .WithRules(r => r.Ap.StartAp = 6)
                .Place(Team.Player1, 0, 0, With(ChemistPiece.RootTrapId))
                .Place(Team.Player1, 1, 4)
                .Start();
            Use(state, u[0], ChemistPiece.RootTrapId, 1, 2);

            MovementResult move = new MoveAction(u[1], new Position(1, 1)).Execute(state);

            Assert.Equal(new Position(1, 1), move.StoppedAt);
            Assert.NotNull(state.Board.GetCell(new Position(1, 2)).GetEffect(CellEffectLayer.Trap));
        }

        // 명세 14: "점령 타일에 덫 생성" → 거부 (지정 단계에서 제외)
        [Fact]
        public void RootTrap_CannotTargetCaptureTile()
        {
            var (state, u) = Game()
                .WithMap(".......", ".......", ".......", ".......", "C......", ".......", ".......")
                .Place(Team.Player1, 0, 0, With(ChemistPiece.RootTrapId))
                .Start();

            Assert.Equal(SkillFailReason.InvalidTarget, Check(state, u[0], ChemistPiece.RootTrapId, 0, 2));
            Assert.DoesNotContain(new Position(0, 2), SkillQueries.GetValidTargets(state, u[0], ChemistPiece.RootTrapId));
        }

        [Fact]
        public void RootTrap_RespectsMaxActive_AndExpiresAfterLifetime()
        {
            var (state, u) = Game()
                .Place(Team.Player1, 3, 3, With(ChemistPiece.RootTrapId))
                .Place(Team.Player2, 6, 6)
                .Start();

            Use(state, u[0], ChemistPiece.RootTrapId, 3, 5); // 턴 1
            EndTurn(state); EndTurn(state);
            Use(state, u[0], ChemistPiece.RootTrapId, 3, 1); // 턴 3
            EndTurn(state); EndTurn(state);

            Assert.Equal(SkillFailReason.ConditionNotMet, Check(state, u[0], ChemistPiece.RootTrapId, 5, 3)); // 턴 5: 최대 2개

            // 첫 덫(수명 3): 턴 3, 5, 7 의 P1 종료에 감소 → 턴 7 종료에 만료
            EndTurn(state); EndTurn(state);
            Assert.NotNull(state.Board.GetCell(new Position(3, 5)).GetEffect(CellEffectLayer.Trap));
            EndTurn(state);
            Assert.Null(state.Board.GetCell(new Position(3, 5)).GetEffect(CellEffectLayer.Trap));
            Assert.Contains(state.Events.All, e => e is CellEffectRemovedEvent r && r.Reason == CellEffectRemoveReason.Expired);
        }

        #endregion

        #region Fields

        // 사용자 확정: 독 장판은 피해가 없고, 설치 순간 범위 안의 적을 중독시킨다. 중독은 화상과 같은 시점에 1 × 2턴
        [Fact]
        public void PoisonGas_PoisonsEnemiesInAreaOnPlacement_ZoneItselfDealsNoDamage()
        {
            var (state, u) = Game()
                .Place(Team.Player1, 0, 0, With(ChemistPiece.PoisonGasId))
                .Place(Team.Player2, 3, 3)
                .Start();

            SkillResult result = Use(state, u[0], ChemistPiece.PoisonGasId, 2, 2);
            Assert.Equal(
                new[] { new Position(2, 2), new Position(3, 2), new Position(2, 3), new Position(3, 3) }.ToHashSet(),
                result.AffectedCells.ToHashSet());
            Assert.NotNull(u[1].FindStatus(StatusLibrary.PoisonId));

            EndTurn(state); // P1 종료: 적 소유자 턴 아님
            Assert.Equal(10, u[1].Stats.CurrentHp);
            EndTurn(state); // P2 종료: 중독 1
            Assert.Equal(9, u[1].Stats.CurrentHp);
            Assert.Equal(SkillFailReason.ConditionNotMet, Check(state, u[0], ChemistPiece.PoisonGasId, 0, 2));
            EndTurn(state); // P1 종료: 장판 수명 2 → 1
            EndTurn(state); // P2 종료: 중독 2. 장판 위에 머물러 다시 걸림(남은 횟수 갱신)
            Assert.Equal(8, u[1].Stats.CurrentHp);
            Assert.Equal(2, u[1].FindStatus(StatusLibrary.PoisonId).Remaining);
            EndTurn(state); // P1 종료: 장판 수명 0, 전체 제거
            Assert.Null(state.Board.GetCell(new Position(2, 2)).GetEffect(CellEffectLayer.AreaEffect));
            EndTurn(state); // P2 종료: 마지막 갱신분 1회째
            EndTurn(state);
            EndTurn(state); // P2 종료: 2회째, 만료
            Assert.Equal(6, u[1].Stats.CurrentHp);
            Assert.Null(u[1].FindStatus(StatusLibrary.PoisonId));
            Assert.Equal(SkillFailReason.None, Check(state, u[0], ChemistPiece.PoisonGasId, 0, 2));
        }

        // 사용자 확정: 모든 범위기는 모양과 무관하게 회전 가능. 2×2 독가스는 기준점(모서리)을 중심으로 돈다.
        [Fact]
        public void PoisonGas_RotatesAroundAnchorCorner()
        {
            var (state, u) = Game()
                .Place(Team.Player1, 0, 0, With(ChemistPiece.PoisonGasId))
                .Place(Team.Player2, 6, 6)
                .Start();

            Assert.True(SkillQueries.CanRotate(state, ChemistPiece.PoisonGasId));

            SkillResult result = new UseSkillAction(u[0], ChemistPiece.PoisonGasId, new Position(2, 2), AreaRotation.R180).Execute(state);
            Assert.Equal(
                new[] { new Position(2, 2), new Position(1, 2), new Position(2, 1), new Position(1, 1) }.ToHashSet(),
                result.AffectedCells.ToHashSet());
        }

        // 사용자 확정: 독 장판을 지나가기만 해도 중독. 걸린 그 턴은 세지 않는다(화상과 동일)
        [Fact]
        public void PoisonGas_EnemyPassingThroughGetsPoisoned_AllyDoesNot()
        {
            var (state, u) = Game()
                .WithRules(r => r.Ap.StartAp = 6)
                .Place(Team.Player1, 0, 0, With(ChemistPiece.PoisonGasId))
                .Place(Team.Player1, 3, 4)
                .Place(Team.Player2, 2, 1)
                .Start();
            Use(state, u[0], ChemistPiece.PoisonGasId, 2, 2);
            new MoveAction(u[1], new Position(3, 1)).Execute(state);
            EndTurn(state);

            new MoveAction(u[2], new Position(2, 4)).Execute(state); // (2,2), (2,3) 통과
            EndTurn(state); // 걸린 턴의 종료: 피해 없음

            Assert.Null(u[1].FindStatus(StatusLibrary.PoisonId));
            Assert.NotNull(u[2].FindStatus(StatusLibrary.PoisonId));
            Assert.Equal(10, u[2].Stats.CurrentHp);

            EndTurn(state);
            EndTurn(state);
            Assert.Equal(9, u[2].Stats.CurrentHp);
        }

        // 사용자 확정: 독 장판 위에 머무는 적은 자기 턴 종료(장판 단계)마다 다시 중독된다. 정화로 지워져도 계속 서 있으면 다시 걸린다
        [Fact]
        public void PoisonGas_EnemyStayingAfterPurify_GetsPoisonedAgainAtTurnEnd()
        {
            var (state, u) = Game()
                .Place(Team.Player1, 0, 0, With(ChemistPiece.PoisonGasId))
                .Place(Team.Player2, 3, 3, Inquisitor())
                .Start();
            Use(state, u[0], ChemistPiece.PoisonGasId, 2, 2);
            EndTurn(state);

            Use(state, u[1], InquisitorPiece.PurifyId, 3, 3); // 자기 정화
            Assert.Null(u[1].FindStatus(StatusLibrary.PoisonId));

            EndTurn(state); // P2 종료: DoT 단계엔 중독 없음 → 장판 단계에 다시 걸림
            Assert.Equal(10, u[1].Stats.CurrentHp);
            Assert.Equal(2, u[1].FindStatus(StatusLibrary.PoisonId).Remaining);

            EndTurn(state);
            EndTurn(state); // P2 종료: 다시 걸린 중독 1회
            Assert.Equal(9, u[1].Stats.CurrentHp);
        }

        // 사용자 확정: 중독 상태로 독 장판 위에 머물면 매 턴 남은 횟수가 갱신되고, 떠나면 갱신이 멈춘다
        [Fact]
        public void PoisonGas_PoisonedEnemyStaying_RefreshesEachTurn_StopsAfterLeaving()
        {
            var (state, u) = Game()
                .WithRules(r => r.Ap.StartAp = 6)
                .Place(Team.Player1, 0, 0, With(ChemistPiece.PoisonGasId))
                .Place(Team.Player2, 3, 3)
                .Start();
            Use(state, u[0], ChemistPiece.PoisonGasId, 2, 2);
            EndTurn(state);

            EndTurn(state); // P2 종료: 중독 1 → 장판 단계 갱신(그 턴 감소 없음)
            Assert.Equal(9, u[1].Stats.CurrentHp);
            Assert.Equal(2, u[1].FindStatus(StatusLibrary.PoisonId).Remaining);

            EndTurn(state);
            new MoveAction(u[1], new Position(4, 3)).Execute(state); // 장판 밖으로
            EndTurn(state); // P2 종료: 중독 1, 갱신 없이 감소
            Assert.Equal(8, u[1].Stats.CurrentHp);
            Assert.Equal(1, u[1].FindStatus(StatusLibrary.PoisonId).Remaining);
        }

        // 이미 중독된 유닛이 장판 칸을 다시 밟아도 예정된 이번 턴 DoT가 밀리면 안 된다.
        [Theory]
        [InlineData(2, 2)] // 장판 안에서 이동: 턴 종료 장판 단계에서 남은 횟수 갱신
        [InlineData(1, 1)] // 장판을 지나 밖으로 이동: 이번 피해 후 남은 횟수 감소
        public void PoisonGas_AlreadyPoisoned_MovingThroughField_DoesNotPostponeDamage(int destinationX, int remaining)
        {
            var (state, u) = Game()
                .Place(Team.Player1, 0, 0, With(ChemistPiece.PoisonGasId))
                .Place(Team.Player2, 3, 3)
                .Start();
            Use(state, u[0], ChemistPiece.PoisonGasId, 2, 2);
            EndTurn(state);

            var move = new MoveAction(u[1], new Position(destinationX, 3));
            Assert.Equal(MoveFailReason.None, move.Validate(state));
            move.Execute(state);
            EndTurn(state);

            Assert.Equal(9, u[1].Stats.CurrentHp);
            Assert.Equal(remaining, u[1].FindStatus(StatusLibrary.PoisonId).Remaining);
            var damaged = Assert.Single(state.Events.All.OfType<UnitDamagedEvent>());
            Assert.Equal(u[1].Id, damaged.TargetId);
            Assert.Equal(DamageType.DoT, damaged.Type);
            Assert.Equal(1, damaged.AppliedAmount);
        }

        [Fact]
        public void PoisonGas_MovingInsideEveryTurn_StillTakesDamageEveryTurn()
        {
            var (state, u) = Game()
                .Place(Team.Player1, 0, 0, With(ChemistPiece.PoisonGasId))
                .Place(Team.Player2, 3, 3)
                .Start();
            Use(state, u[0], ChemistPiece.PoisonGasId, 2, 2);
            EndTurn(state);

            for (int turn = 0; turn < 2; turn++)
            {
                var move = new MoveAction(u[1], new Position(turn == 0 ? 2 : 3, 3));
                Assert.Equal(MoveFailReason.None, move.Validate(state));
                move.Execute(state);
                EndTurn(state);

                Assert.Equal(9 - turn, u[1].Stats.CurrentHp);
                Assert.Equal(2, u[1].FindStatus(StatusLibrary.PoisonId).Remaining);
                if (turn == 0) EndTurn(state);
            }
            Assert.Equal(2, state.Events.All.OfType<UnitDamagedEvent>().Count(e => e.Type == DamageType.DoT));
        }

        // 아군은 독 장판 위에 머물러도 중독되지 않는다
        [Fact]
        public void PoisonGas_AllyStaying_NeverPoisoned()
        {
            var (state, u) = Game()
                .Place(Team.Player1, 0, 0, With(ChemistPiece.PoisonGasId))
                .Place(Team.Player1, 2, 2)
                .Place(Team.Player2, 6, 6)
                .Start();
            Use(state, u[0], ChemistPiece.PoisonGasId, 2, 2);
            EndTurn(state);
            EndTurn(state);
            EndTurn(state);

            Assert.Null(u[1].FindStatus(StatusLibrary.PoisonId));
        }

        // 사용자 확정: 화염지대는 십자 5칸. 설치 즉시 피해 후 장판 피해, 상태이상 없음
        [Fact]
        public void FlameZone_HitsOnPlacement_ThenDamagesEnemiesInCrossOnTheirTurnEnd()
        {
            var (state, u) = Game()
                .Place(Team.Player1, 0, 0, With(FlamePiece.FlameZoneId))
                .Place(Team.Player2, 3, 4) // 범위 안 (십자 끝)
                .Place(Team.Player2, 4, 4) // 범위 밖 (대각선)
                .WithRules(r => r.Ap.StartAp = 6)
                .Start();

            Assert.Equal(SkillFailReason.InvalidTarget, Check(state, u[0], FlamePiece.FlameZoneId, 4, 4)); // 사거리 3 초과

            SkillResult result = Use(state, u[0], FlamePiece.FlameZoneId, 3, 3);
            Assert.Equal(5, result.AffectedCells.Count);
            Assert.Equal(8, u[1].Stats.CurrentHp); // 설치 즉시 2

            EndTurn(state); // P1 종료: 적 소유자 턴 아님
            Assert.Equal(8, u[1].Stats.CurrentHp);
            EndTurn(state); // P2 종료: 장판 3
            Assert.Equal(5, u[1].Stats.CurrentHp);
            Assert.Equal(10, u[2].Stats.CurrentHp);
            Assert.Empty(u[1].Statuses);

            Assert.Equal(SkillFailReason.ConditionNotMet, Check(state, u[0], FlamePiece.FlameZoneId, 1, 1));
        }

        // 명세 14: "턴 시작 회복 초원" → 지정한 Turn Start 에만 회복
        [Fact]
        public void HealingMeadow_HealsAlliesAtTheirTurnStart()
        {
            var (state, u) = Game()
                .Place(Team.Player1, 1, 1, With(GardenerPiece.HealingMeadowId))
                .Place(Team.Player1, 2, 2)
                .Place(Team.Player2, 0, 0, TestGame.Stats(hp: 10))
                .Start();
            DamageSystem.Apply(state, new DamageRequest(null, u[1], 5, DamageType.Direct));
            DamageSystem.Apply(state, new DamageRequest(null, u[2], 5, DamageType.Direct));

            Use(state, u[0], GardenerPiece.HealingMeadowId, 1, 1); // 자기 칸 중심 3×3
            EndTurn(state); // P1 종료: 회복 없음
            Assert.Equal(5, u[1].Stats.CurrentHp);

            EndTurn(state); // P2 종료 → P1 시작: 아군 회복, 적은 회복 안 됨
            Assert.Equal(7, u[1].Stats.CurrentHp);
            Assert.Equal(5, u[2].Stats.CurrentHp);
        }

        // 테스트 규칙 "장판 개수 제한 없음": 켜진 팀만 동시 설치 한도(회복 초원 1)를 넘어 설치한다
        [Theory]
        [InlineData(true, Team.Player1, SkillFailReason.None, 2)]
        [InlineData(false, Team.Player1, SkillFailReason.ConditionNotMet, 1)]
        [InlineData(true, Team.Player2, SkillFailReason.ConditionNotMet, 1)]
        public void TestRule_UnlimitedZones_IgnoresMaxActiveOnlyForAppliedTeam(bool unlimitedZones, Team appliedTeam, SkillFailReason second, int activeZones)
        {
            var (state, u) = Game()
                .Place(Team.Player1, 1, 1, With(GardenerPiece.HealingMeadowId))
                .Place(Team.Player2, 6, 6)
                .WithRules(r => r.Test = new TestRuleData { UnlimitedZones = unlimitedZones, Teams = new[] { appliedTeam } })
                .Start();

            Use(state, u[0], GardenerPiece.HealingMeadowId, 1, 1);
            EndTurn(state); EndTurn(state); // 다음 자기 턴(턴당 1회 제한을 피한다). 첫 초원은 아직 남아 있다

            Assert.Equal(second, Check(state, u[0], GardenerPiece.HealingMeadowId, 3, 3));
            if (second == SkillFailReason.None)
                Use(state, u[0], GardenerPiece.HealingMeadowId, 3, 3);

            Assert.Equal(activeZones, Skills.Conditions.MaxActiveZonesCondition.CountActiveZones(state, u[0], GardenerPiece.HealingMeadowId));
        }

        // 명세 14: "3×3 회복지대 일부에 독가스 설치" → 겹치는 타일의 회복지대가 교체됨
        [Fact]
        public void PoisonGas_OverwritesOverlappingMeadowTiles_OthersRemain()
        {
            var (state, u) = Game()
                .Place(Team.Player1, 1, 1, With(GardenerPiece.HealingMeadowId))
                .Place(Team.Player1, 5, 5, With(ChemistPiece.PoisonGasId))
                .Place(Team.Player2, 6, 0)
                .Start();
            Use(state, u[0], GardenerPiece.HealingMeadowId, 1, 1); // (0..2, 0..2)
            EndTurn(state); EndTurn(state);

            Use(state, u[1], ChemistPiece.PoisonGasId, 2, 2); // (2..3, 2..3)

            Assert.IsType<PoisonField>(state.Board.GetCell(new Position(2, 2)).GetEffect(CellEffectLayer.AreaEffect));
            Assert.IsType<HealField>(state.Board.GetCell(new Position(0, 0)).GetEffect(CellEffectLayer.AreaEffect));
            Assert.IsType<HealField>(state.Board.GetCell(new Position(2, 1)).GetEffect(CellEffectLayer.AreaEffect));
        }

        // 사용자 확정: 회복 초원은 시전자당 동시 1개. 앞 초원이 만료되면(수명 2: 턴 3, 5 의 P1 종료) 다시 깔 수 있다.
        [Fact]
        public void HealingMeadow_OnlyOneActivePerCaster()
        {
            var (state, u) = Game()
                .Place(Team.Player1, 1, 1, With(GardenerPiece.HealingMeadowId))
                .Place(Team.Player2, 6, 6)
                .Start();

            Use(state, u[0], GardenerPiece.HealingMeadowId, 1, 1); // 턴 1
            EndTurn(state); EndTurn(state);
            Assert.Equal(SkillFailReason.ConditionNotMet, Check(state, u[0], GardenerPiece.HealingMeadowId, 2, 2)); // 턴 3

            EndTurn(state); EndTurn(state); EndTurn(state); EndTurn(state); // 턴 5 종료에 만료 → 턴 7
            Assert.Equal(SkillFailReason.None, Check(state, u[0], GardenerPiece.HealingMeadowId, 2, 2));
        }

        #endregion

        #region Shield

        [Fact]
        public void SingleShield_ShieldsAlly_SpendsAp_AndMarksSkillUsed()
        {
            var (state, u) = Game()
                .Place(Team.Player1, 1, 1, With(GardenerPiece.SingleShieldId))
                .Place(Team.Player1, 3, 3)
                .Place(Team.Player2, 6, 6)
                .Start();

            Use(state, u[0], GardenerPiece.SingleShieldId, 3, 3);

            Assert.Equal(3, u[1].Stats.FindShield(GardenerPiece.SingleShieldId).Amount);
            Assert.Same(u[0], u[1].Stats.FindShield(GardenerPiece.SingleShieldId).Source);
            Assert.Equal(1, state.GetPlayer(Team.Player1).Ap.Current);
            Assert.True(u[0].TurnState.HasUsedSkill(GardenerPiece.SingleShieldId));
        }

        [Fact]
        public void SingleShield_CanTargetSelf_ButNotEnemy()
        {
            var (state, u) = Game()
                .Place(Team.Player1, 1, 1, With(GardenerPiece.SingleShieldId))
                .Place(Team.Player2, 2, 2)
                .Start();

            Assert.Equal(SkillFailReason.InvalidTarget, Check(state, u[0], GardenerPiece.SingleShieldId, 2, 2));

            Use(state, u[0], GardenerPiece.SingleShieldId, 1, 1);
            Assert.Equal(3, u[0].Stats.Shield);
        }

        [Fact]
        public void SingleShield_RecastOnSameTarget_RechargesWithoutStacking()
        {
            var (state, u) = Game()
                .Place(Team.Player1, 1, 1, With(GardenerPiece.SingleShieldId))
                .Place(Team.Player2, 6, 6)
                .Start();
            Use(state, u[0], GardenerPiece.SingleShieldId, 1, 1);
            DamageSystem.Apply(state, new DamageRequest(null, u[0], 1, DamageType.Direct)); // 3 → 2
            EndTurn(state); EndTurn(state);

            Use(state, u[0], GardenerPiece.SingleShieldId, 1, 1);

            Assert.Equal(3, u[0].Stats.Shield);
            Assert.Single(u[0].Stats.Shields);
        }

        [Fact]
        public void SingleShield_AddsToShieldWithDifferentId()
        {
            var (state, u) = Game()
                .Place(Team.Player1, 1, 1, With(GardenerPiece.SingleShieldId))
                .Place(Team.Player2, 6, 6)
                .Start();
            DamageSystem.AddShield(state, u[0], ShieldReward.ShieldId, 3, source: null);

            Use(state, u[0], GardenerPiece.SingleShieldId, 1, 1);

            Assert.Equal(6, u[0].Stats.Shield);
            Assert.Equal(new[] { ShieldReward.ShieldId, GardenerPiece.SingleShieldId }, u[0].Stats.Shields.Select(s => s.Id));
        }

        #endregion

        #region Bola

        // 명세 14: "볼라 대상이 이동 명령을 나누어 사용" → 누적 합산, 명령 분할로 우회 불가
        [Fact]
        public void Bola_Damages_AndLimitsAccumulatedVoluntaryMovesOnTargetsNextTurn()
        {
            var (state, u) = Game()
                .Place(Team.Player1, 0, 0, With(ArcherPiece.BolaId))
                .Place(Team.Player2, 2, 2, TestGame.Stats(hp: 10))
                .Start();

            Use(state, u[0], ArcherPiece.BolaId, 2, 2);
            Assert.Equal(9, u[1].Stats.CurrentHp);
            EndTurn(state);

            // 프리셋 누적 1칸: 2칸 이동은 막히고, 1칸 이동 뒤에는 추가 1칸도 막힌다.
            Assert.Equal(MoveFailReason.DistanceLimited, new MoveAction(u[1], new Position(2, 4)).Validate(state));
            Assert.Equal(MoveFailReason.None, new MoveAction(u[1], new Position(2, 3)).Validate(state));
            new MoveAction(u[1], new Position(2, 3)).Execute(state);
            Assert.Equal(MoveFailReason.DistanceLimited, new MoveAction(u[1], new Position(2, 4)).Validate(state));
        }

        [Fact]
        public void Bola_DoesNotLimitExternalMoves()
        {
            var (state, u) = Game()
                .Place(Team.Player1, 0, 0, With(ArcherPiece.BolaId))
                .Place(Team.Player2, 2, 2)
                .Start();
            Use(state, u[0], ArcherPiece.BolaId, 2, 2);

            MovementResult result = MovementResolver.Resolve(
                state, u[1], u[0], MoveKind.Knockback, new[] { new Position(3, 2), new Position(4, 2), new Position(5, 2) });

            Assert.Equal(3, result.CellsMoved);
        }

        [Fact]
        public void Bola_ExpiresAfterTargetsNextTurn()
        {
            var (state, u) = Game()
                .Place(Team.Player1, 0, 0, With(ArcherPiece.BolaId))
                .Place(Team.Player2, 2, 2)
                .Start();
            Use(state, u[0], ArcherPiece.BolaId, 2, 2);
            EndTurn(state); // P1 종료 → P2 턴: 제한 중
            Assert.NotNull(u[1].FindStatus(StatusLibrary.DistanceLimitId));

            EndTurn(state); // P2 종료: 1 감소 → 해제
            EndTurn(state); // P1 종료 → P2 턴

            Assert.Null(u[1].FindStatus(StatusLibrary.DistanceLimitId));
            Assert.Equal(MoveFailReason.None, new MoveAction(u[1], new Position(2, 5)).Validate(state));
        }

        [Fact]
        // 사용자 확정: 이동 제한은 출처별. 다른 궁수의 볼라는 따로 걸린다(효과는 겹쳐도 한 번)
        public void Bola_FromOtherCaster_StacksSeparately()
        {
            var (state, u) = Game()
                .Place(Team.Player1, 0, 0, With(ArcherPiece.BolaId))
                .Place(Team.Player1, 0, 1, With(ArcherPiece.BolaId))
                .Place(Team.Player2, 2, 2, TestGame.Stats(hp: 10))
                .Start();
            state.GetPlayer(Team.Player1).Ap.Recover(6);

            Use(state, u[0], ArcherPiece.BolaId, 2, 2);
            Use(state, u[1], ArcherPiece.BolaId, 2, 2);

            Assert.Equal(
                new[] { u[0], u[1] },
                u[2].Statuses.Where(s => s.Definition.Id == StatusLibrary.DistanceLimitId).Select(s => s.Source));
        }

        #endregion

        #region Dash

        [Fact]
        public void Dash_MovesStraight_ThenHitsOnlyTheEnemyDirectlyAhead_AndBasicAttackStaysAvailable()
        {
            var (state, u) = Game()
                .WithRules(r => { r.Ap.MaxAp = 12; r.Ap.StartAp = 12; })
                .Place(Team.Player1, 0, 0, With(WarriorPiece.DashId))
                .Place(Team.Player2, 0, 4) // 전방
                .Place(Team.Player2, 1, 4) // 대각선 앞
                .Start();

            Use(state, u[0], WarriorPiece.DashId, 0, 3);

            Assert.Equal(new Position(0, 3), u[0].Position);
            Assert.Equal(7, u[1].Stats.CurrentHp);
            Assert.Equal(10, u[2].Stats.CurrentHp);
            Assert.Equal(AttackFailReason.None, new AttackAction(u[0], u[1]).Validate(state));
        }

        [Fact]
        public void Dash_WithoutEnemyAhead_JustMoves()
        {
            var (state, u) = Game()
                .Place(Team.Player1, 0, 0, With(WarriorPiece.DashId))
                .Place(Team.Player2, 6, 6)
                .Start();

            SkillResult result = Use(state, u[0], WarriorPiece.DashId, 0, 2);

            Assert.Equal(new Position(0, 2), u[0].Position);
            Assert.DoesNotContain(result.Events, e => e is UnitDamagedEvent);
        }

        [Fact]
        public void Dash_TargetsOnlyStraightClearCellsInRange()
        {
            var (state, u) = Game()
                .Place(Team.Player1, 0, 0, With(WarriorPiece.DashId))
                .Place(Team.Player1, 0, 2)
                .Place(Team.Player2, 6, 6)
                .Start();

            Assert.Equal(SkillFailReason.None, Check(state, u[0], WarriorPiece.DashId, 0, 1));
            Assert.Equal(SkillFailReason.InvalidTarget, Check(state, u[0], WarriorPiece.DashId, 0, 3)); // 유닛에 막힘
            Assert.Equal(SkillFailReason.InvalidTarget, Check(state, u[0], WarriorPiece.DashId, 1, 1)); // 대각선
            Assert.Equal(SkillFailReason.InvalidTarget, Check(state, u[0], WarriorPiece.DashId, 4, 0)); // 사거리 초과
        }

        // 사용자 확정: 돌진 중 제어기에 걸려도 피해/상태는 받되 도착 지점까지 간다
        [Fact]
        public void Dash_ThroughRootTrap_TakesDamageAndRoot_ButReachesDestination()
        {
            var (state, u) = Game()
                .Place(Team.Player1, 0, 0, With(WarriorPiece.DashId))
                .Place(Team.Player2, 2, 2, With(ChemistPiece.RootTrapId))
                .Place(Team.Player2, 0, 4)
                .Start();
            EndTurn(state);
            Use(state, u[1], ChemistPiece.RootTrapId, 0, 2);
            EndTurn(state);

            Use(state, u[0], WarriorPiece.DashId, 0, 3);

            Assert.Equal(new Position(0, 3), u[0].Position);
            Assert.Equal(6, u[0].Stats.CurrentHp);
            Assert.NotNull(u[0].FindStatus(StatusLibrary.RootId));
            Assert.Equal(7, u[2].Stats.CurrentHp);
        }

        [Fact]
        public void Dash_DyingOnTheWay_StopsThere_WithoutAttacking()
        {
            var (state, u) = Game()
                .Place(Team.Player1, 0, 0, With(WarriorPiece.DashId, hp: 1))
                .Place(Team.Player1, 6, 0)
                .Place(Team.Player2, 2, 2, With(ChemistPiece.RootTrapId))
                .Place(Team.Player2, 0, 4)
                .Start();
            EndTurn(state);
            Use(state, u[2], ChemistPiece.RootTrapId, 0, 2);
            EndTurn(state);

            Use(state, u[0], WarriorPiece.DashId, 0, 3);

            Assert.False(u[0].IsAlive);
            Assert.Equal(10, u[3].Stats.CurrentHp);
        }

        // 사용자 확정: 돌진은 이동 제약(속박, 이동 거리 제한)을 무시하고 이동한다. 걸린 속박은 그대로 남는다.
        [Fact]
        public void Dash_IgnoresRootAndDistanceLimit()
        {
            var (state, u) = Game()
                .Place(Team.Player1, 0, 0, With(WarriorPiece.DashId))
                .Place(Team.Player2, 6, 6)
                .Start();

            Statuses.StatusSystem.Apply(state, StatusLibrary.DistanceLimit(maxCells: 1, targetTurns: 1), u[0], u[1]);
            Statuses.StatusSystem.Apply(state, StatusLibrary.Root(targetTurns: 1, blocksExternalMoves: true), u[0], u[1]);
            Assert.Equal(SkillFailReason.None, Check(state, u[0], WarriorPiece.DashId, 0, 3));

            Use(state, u[0], WarriorPiece.DashId, 0, 3);

            Assert.Equal(new Position(0, 3), u[0].Position);
            Assert.NotNull(u[0].FindStatus(StatusLibrary.RootId));
        }

        // 사용자 확정: 행동 자체를 막는 상태(봉인, 기절)에서는 돌진도 쓸 수 없다
        [Fact]
        public void Dash_BlockedBySealOrStun()
        {
            foreach (Statuses.StatusDefinition blocker in new[] { StatusLibrary.Sealed(), StatusLibrary.Stunned(1) })
            {
                var (state, u) = Game()
                    .Place(Team.Player1, 0, 0, With(WarriorPiece.DashId))
                    .Place(Team.Player2, 6, 6)
                    .Start();

                Statuses.StatusSystem.Apply(state, blocker, u[0], u[1]);

                Assert.Equal(SkillFailReason.BlockedByStatus, Check(state, u[0], WarriorPiece.DashId, 0, 3));
            }
        }

        #endregion

        #region Stun

        // 사용자 확정: 기절 중에는 스스로 하는 행동(이동, 기본 공격, 스킬)을 아무것도 할 수 없다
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

        // 사용자 확정: 다른 유닛이 일으키는 일(강제 이동, 피해, 대상 지정)은 그대로 받는다
        [Fact]
        public void Stunned_StillReceivesExternalMovesDamageAndTargeting()
        {
            var (state, u) = Game()
                .Place(Team.Player1, 0, 0)
                .Place(Team.Player2, 0, 1)
                .Start();

            Statuses.StatusSystem.Apply(state, StatusLibrary.Stunned(1), u[0], u[1]);

            foreach (MoveKind kind in new[] { MoveKind.Knockback, MoveKind.Pull, MoveKind.Swap, MoveKind.Warp })
                Assert.Equal(MoveBlockReason.None, MovementControl.Check(state, u[0], u[1], kind, 1));
            Assert.Equal(MoveBlockReason.Stunned, MovementControl.Check(state, u[0], u[0], MoveKind.Warp, 1));
            Assert.True(u[0].IsTargetable);

            int hp = u[0].Stats.CurrentHp;
            DamageSystem.Apply(state, new DamageRequest(u[1], u[0], 2, DamageType.Direct));
            Assert.Equal(hp - 2, u[0].Stats.CurrentHp);
        }

        // 사용자 확정: 모든 상태이상의 지속은 걸린 유닛의 턴 종료로 센다(걸린 그 턴은 세지 않음)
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

        #region Guard

        private static readonly Statuses.StatusDefinition GuardStatus = StatusLibrary.Guard(maxDistance: 2);

        private static void Hit(GameState state, Unit target, int amount, DamageType type = DamageType.Direct) =>
            DamageSystem.Apply(state, new DamageRequest(null, target, amount, type));

        // 사용자 확정: 비율 분담 없이 대상이 받을 직접 피해를 호위자가 전부 대신 받는다. 호위자는 프리셋 감소량(1)만큼 덜 받는다
        [Fact]
        public void Guard_GuardianTakesAllDirectDamageInsteadOfAlly()
        {
            var (state, u) = Game()
                .Place(Team.Player1, 0, 0, With(ChainGuardPiece.GuardId))
                .Place(Team.Player1, 1, 1)
                .Place(Team.Player2, 2, 2)
                .Start();

            Use(state, u[0], ChainGuardPiece.GuardId, 1, 1);
            EndTurn(state);
            new AttackAction(u[2], u[1]).Execute(state);

            Assert.Equal(10, u[1].Stats.CurrentHp);
            Assert.Equal(8, u[0].Stats.CurrentHp); // 공격 3 - 감소 1
            Assert.Contains(state.Events.Since(0), e => e is UnitDamagedEvent d && d.TargetId == u[0].Id && d.Type == DamageType.Redirected);
        }

        // 사용자 확정: 호위자는 대신 받는 피해를 감소량만큼 덜 받고, 0 까지 줄어든다(보호 대상은 그대로 0)
        [Theory]
        [InlineData(3, 1, 2)]
        [InlineData(1, 1, 0)]
        [InlineData(1, 2, 0)]
        public void Guard_GuardianTakesReducedDamage_DownToZero(int amount, int reduction, int expectedTaken)
        {
            var (state, u) = Game()
                .Place(Team.Player1, 0, 0)
                .Place(Team.Player1, 1, 0)
                .Place(Team.Player2, 6, 6)
                .Start();
            Statuses.StatusSystem.Apply(state, StatusLibrary.Guard(maxDistance: 2, damageReduction: reduction), u[1], u[0]);

            Hit(state, u[1], amount);

            Assert.Equal(10, u[1].Stats.CurrentHp);
            Assert.Equal(10 - expectedTaken, u[0].Stats.CurrentHp);
            var redirected = Assert.Single(state.Events.All.OfType<UnitDamagedEvent>(), d => d.Type == DamageType.Redirected);
            Assert.Equal(u[0].Id, redirected.TargetId);
            Assert.Equal(expectedTaken, redirected.AppliedAmount);
        }

        [Fact]
        public void Guard_CannotTargetSelfOrEnemy()
        {
            var (state, u) = Game()
                .Place(Team.Player1, 0, 0, With(ChainGuardPiece.GuardId))
                .Place(Team.Player2, 1, 1)
                .Start();

            Assert.Equal(SkillFailReason.InvalidTarget, Check(state, u[0], ChainGuardPiece.GuardId, 0, 0));
            Assert.Equal(SkillFailReason.InvalidTarget, Check(state, u[0], ChainGuardPiece.GuardId, 1, 1));
        }

        [Fact]
        public void Guard_OnlyRedirectsWhileWithinMaxDistanceAtHitTime()
        {
            var (state, u) = Game()
                .Place(Team.Player1, 0, 0)
                .Place(Team.Player1, 2, 0)
                .Place(Team.Player2, 6, 6)
                .Start();
            Statuses.StatusSystem.Apply(state, GuardStatus, u[1], u[0]);

            new MoveAction(u[1], new Position(3, 0)).Execute(state); // 거리 3
            Hit(state, u[1], 2);
            Assert.Equal(8, u[1].Stats.CurrentHp);

            new MoveAction(u[1], new Position(2, 0)).Execute(state); // 다시 거리 2
            Hit(state, u[1], 2);
            Assert.Equal(8, u[1].Stats.CurrentHp);
            Assert.Equal(8, u[0].Stats.CurrentHp);
        }

        [Theory]
        [InlineData(DamageType.DoT)]
        [InlineData(DamageType.Area)]
        public void Guard_DoesNotRedirectNonDirectDamage(DamageType type)
        {
            var (state, u) = Game()
                .Place(Team.Player1, 0, 0)
                .Place(Team.Player1, 1, 0)
                .Place(Team.Player2, 6, 6)
                .Start();
            Statuses.StatusSystem.Apply(state, GuardStatus, u[1], u[0]);

            Hit(state, u[1], 2, type);

            Assert.Equal(8, u[1].Stats.CurrentHp);
            Assert.Equal(10, u[0].Stats.CurrentHp);
        }

        [Fact]
        public void Guard_LastsThroughEnemyTurn_AndEndsAtGuardiansNextTurnStart()
        {
            var (state, u) = Game()
                .Place(Team.Player1, 0, 0, With(ChainGuardPiece.GuardId))
                .Place(Team.Player1, 1, 1)
                .Place(Team.Player2, 6, 6)
                .Start();

            Use(state, u[0], ChainGuardPiece.GuardId, 1, 1);
            EndTurn(state); // P2 턴: 유지
            Assert.NotNull(u[1].FindStatus(StatusLibrary.GuardId));

            EndTurn(state); // P1 턴 시작: 해제
            Assert.Null(u[1].FindStatus(StatusLibrary.GuardId));
            Assert.Empty(state.DamageInterceptors);
        }

        [Fact]
        public void Guard_EndsImmediatelyWhenGuardianDies()
        {
            var (state, u) = Game()
                .Place(Team.Player1, 0, 0, TestGame.Stats(hp: 2))
                .Place(Team.Player1, 1, 0)
                .Place(Team.Player1, 6, 0)
                .Place(Team.Player2, 6, 6)
                .Start();
            Statuses.StatusSystem.Apply(state, GuardStatus, u[1], u[0]);

            Hit(state, u[1], 5); // 호위자가 대신 받고 사망

            Assert.False(u[0].IsAlive);
            Assert.Equal(10, u[1].Stats.CurrentHp);
            Assert.Null(u[1].FindStatus(StatusLibrary.GuardId));
            Assert.Empty(state.DamageInterceptors);

            Hit(state, u[1], 2);
            Assert.Equal(8, u[1].Stats.CurrentHp);
        }

        // 사용자 확정: 호위자당 1명, 대상당 1명
        [Fact]
        public void Guard_OneTargetPerGuardian_AndOneGuardianPerTarget()
        {
            var (state, u) = Game()
                .Place(Team.Player1, 0, 0)
                .Place(Team.Player1, 1, 0)
                .Place(Team.Player1, 2, 0)
                .Place(Team.Player2, 6, 6)
                .Start();

            Statuses.StatusSystem.Apply(state, GuardStatus, u[1], u[0]);
            Statuses.StatusSystem.Apply(state, GuardStatus, u[2], u[0]); // 같은 호위자가 다른 대상에게
            Assert.Null(u[1].FindStatus(StatusLibrary.GuardId));
            Assert.Single(state.DamageInterceptors);

            Statuses.StatusSystem.Apply(state, GuardStatus, u[2], u[1]); // 다른 호위자가 같은 대상에게
            Assert.Same(u[1], u[2].FindStatus(StatusLibrary.GuardId).Source);
            Assert.Single(state.DamageInterceptors);
        }

        // 명세 12.2 [설계안]: 전가된 피해는 다시 다른 호위에 전가하지 않는다
        [Fact]
        public void Guard_RedirectedDamageIsNotRedirectedAgain()
        {
            var (state, u) = Game()
                .Place(Team.Player1, 0, 0)
                .Place(Team.Player1, 1, 0)
                .Place(Team.Player1, 2, 0)
                .Place(Team.Player2, 6, 6)
                .Start();
            Statuses.StatusSystem.Apply(state, GuardStatus, u[1], u[0]); // u0 가 u1 호위
            Statuses.StatusSystem.Apply(state, GuardStatus, u[0], u[2]); // u2 가 u0 호위

            Hit(state, u[1], 3);

            Assert.Equal(10, u[1].Stats.CurrentHp);
            Assert.Equal(7, u[0].Stats.CurrentHp);
            Assert.Equal(10, u[2].Stats.CurrentHp);
        }

        #endregion

        #region Warp (실 관문)

        private static UseSkillAction Warp(Unit caster, params (int X, int Y)[] targets) =>
            new UseSkillAction(caster, SeamstressPiece.WarpId, targets.Select(t => new Position(t.X, t.Y)).ToList());

        // 사용자 확정: 사거리 안의 아군 하나를 사거리 안의 빈 칸으로 순간이동시킨다
        [Fact]
        public void Warp_MovesAllyToEmptyCellInRange()
        {
            var (state, u) = Game()
                .Place(Team.Player1, 0, 0, With(SeamstressPiece.WarpId))
                .Place(Team.Player1, 1, 1)
                .Place(Team.Player2, 6, 6)
                .Start();

            SkillResult result = Warp(u[0], (1, 1), (3, 0)).Execute(state);

            Assert.Equal(new Position(3, 0), u[1].Position);
            Assert.Equal(new Position(0, 0), u[0].Position);
            UnitMovedEvent moved = result.Events.OfType<UnitMovedEvent>().Single();
            Assert.Equal((MoveKind.Warp, u[0].Id, false), (moved.Kind, moved.InitiatorId.Value, moved.IsVoluntary));

            // 지정 칸 전부가 결과와 시전 이벤트에 남는다
            var targets = new[] { new Position(1, 1), new Position(3, 0) };
            Assert.Equal(targets, result.Targets);
            Assert.Equal(targets, result.Events.OfType<SkillUsedEvent>().Single().Targets);
        }

        // 사용자 확정: 재봉사 자신도 옮길 수 있다(자발적 이동)
        [Fact]
        public void Warp_CanMoveCasterItself()
        {
            var (state, u) = Game()
                .Place(Team.Player1, 0, 0, With(SeamstressPiece.WarpId))
                .Place(Team.Player2, 6, 6)
                .Start();

            SkillResult result = Warp(u[0], (0, 0), (2, 2)).Execute(state);

            Assert.Equal(new Position(2, 2), u[0].Position);
            Assert.True(result.Events.OfType<UnitMovedEvent>().Single().IsVoluntary);
        }

        // 경로 없이 옮기므로 사이의 벽/유닛을 넘는다: (0,0) → (3,0), 사이에 벽 (1,0) 과 적 (2,0)
        [Fact]
        public void Warp_JumpsOverWallsAndUnits()
        {
            var (state, u) = Game()
                .WithMap(".......", ".......", ".......", ".......", ".......", ".......", ".#.....")
                .Place(Team.Player1, 0, 0, With(SeamstressPiece.WarpId))
                .Place(Team.Player2, 2, 0)
                .Start();
            Assert.True(state.Board.GetCell(new Position(1, 0)).IsWall);

            Warp(u[0], (0, 0), (3, 0)).Execute(state);

            Assert.Equal(new Position(3, 0), u[0].Position);
        }

        [Fact]
        public void Warp_RejectsEnemyOccupiedOrOutOfRangeCellOrWrongCount()
        {
            var (state, u) = Game()
                .Place(Team.Player1, 0, 0, With(SeamstressPiece.WarpId))
                .Place(Team.Player1, 1, 0)
                .Place(Team.Player1, 4, 0)
                .Place(Team.Player2, 2, 0)
                .Start();

            Assert.Equal(SkillFailReason.InvalidTarget, Warp(u[0], (2, 0), (0, 1)).Validate(state)); // 적
            Assert.Equal(SkillFailReason.InvalidTarget, Warp(u[0], (4, 0), (0, 1)).Validate(state)); // 사거리 밖 아군
            Assert.Equal(SkillFailReason.InvalidTarget, Warp(u[0], (1, 0), (4, 1)).Validate(state)); // 사거리 밖 칸
            Assert.Equal(SkillFailReason.InvalidTarget, Warp(u[0], (1, 0), (2, 0)).Validate(state)); // 유닛이 있는 칸
            Assert.Equal(SkillFailReason.InvalidTarget, Warp(u[0], (1, 0)).Validate(state));         // 하나만
            Assert.Equal(SkillFailReason.None, Warp(u[0], (1, 0), (0, 1)).Validate(state));
        }

        [Fact]
        public void Warp_StepwiseCandidates_UnitsThenEmptyCellsInRange()
        {
            var (state, u) = Game()
                .Place(Team.Player1, 0, 0, With(SeamstressPiece.WarpId))
                .Place(Team.Player1, 1, 0)
                .Place(Team.Player2, 2, 0)
                .Start();

            var first = SkillQueries.GetValidTargets(state, u[0], SeamstressPiece.WarpId);
            var second = SkillQueries.GetValidTargets(state, u[0], SeamstressPiece.WarpId, new[] { new Position(1, 0) });
            var done = SkillQueries.GetValidTargets(state, u[0], SeamstressPiece.WarpId, new[] { new Position(1, 0), new Position(0, 1) });

            Assert.Equal(new[] { new Position(0, 0), new Position(1, 0) }.ToHashSet(), first.ToHashSet());
            Assert.Contains(new Position(0, 1), second);
            Assert.Contains(new Position(3, 3), second);
            Assert.DoesNotContain(new Position(0, 0), second);
            Assert.DoesNotContain(new Position(1, 0), second);
            Assert.DoesNotContain(new Position(2, 0), second);
            Assert.DoesNotContain(new Position(4, 0), second);
            Assert.Empty(done);
        }

        // 명세 11.2: 이미 공격한 아군도 옮길 수 있고, 쓴 기본 공격은 회복되지 않는다
        [Fact]
        public void Warp_MovesAllyThatAlreadyAttacked_WithoutRestoringItsBasicAttack()
        {
            var (state, u) = Game()
                .Place(Team.Player1, 0, 0, With(SeamstressPiece.WarpId))
                .Place(Team.Player1, 1, 1)
                .Place(Team.Player2, 2, 2)
                .WithRules(r => r.Ap.StartAp = 6)
                .Start();
            new AttackAction(u[1], u[2]).Execute(state);

            Warp(u[0], (1, 1), (1, 2)).Execute(state);

            Assert.Equal(new Position(1, 2), u[1].Position);
            Assert.Equal(AttackFailReason.AlreadyUsedThisTurn, new AttackAction(u[1], u[2]).Validate(state));
        }

        [Fact]
        public void Warp_TriggersCellEffectAtDestination()
        {
            var (state, u) = Game()
                .Place(Team.Player1, 0, 0, With(SeamstressPiece.WarpId))
                .Place(Team.Player1, 1, 0)
                .Place(Team.Player2, 6, 6)
                .Start();
            var atDestination = new TestCellEffect();
            CellEffectSystem.Place(state, new Position(3, 0), atDestination);

            Warp(u[0], (1, 0), (3, 0)).Execute(state);

            Assert.Equal((1, 1), (atDestination.EnterCount, atDestination.StopCount));
        }

        [Fact]
        public void Warp_RootedCasterCannotMoveItself_ButRootedAllyCanBeMoved()
        {
            var (state, u) = Game()
                .Place(Team.Player1, 0, 0, With(SeamstressPiece.WarpId))
                .Place(Team.Player1, 1, 0)
                .Place(Team.Player2, 6, 6)
                .Start();
            Statuses.StatusDefinition root = StatusLibrary.Root(targetTurns: 1, blocksExternalMoves: false);
            Statuses.StatusSystem.Apply(state, root, u[0], u[2]);
            Statuses.StatusSystem.Apply(state, root, u[1], u[2]);

            Assert.Equal(SkillFailReason.InvalidTarget, Warp(u[0], (0, 0), (2, 0)).Validate(state));
            Assert.Equal(SkillFailReason.None, Warp(u[0], (1, 0), (2, 0)).Validate(state));
        }

        #endregion

        #region Slash

        // 사용자 확정: 사거리 안(대각선 포함) 선택 칸 기준 가로 4칸, 플레이어가 시계 방향으로 회전, 범위 안 적 전원, 벽에 막히지 않음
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

        #endregion

        #region Mortar - Bombard

        private static UnitBaseStats Mortar() =>
            TestGame.Stats("mortar", skills: new[] { MortarPiece.BombardId, MortarPiece.ShockShellId, MortarPiece.UninstallId });

        /// <summary>박격포를 설치 중으로 만든다(보호막 없이 값만).</summary>
        private static void InstallMortar(Unit mortar) => mortar.IsInstalled = true;

        // 사용자 확정: 해체 상태에서 포격하면 설치 + 보호막, 다음 내 턴 시작에 착탄
        [Fact]
        public void Bombard_WhenNotInstalled_InstallsWithShield_AndLandsAtNextTurnStart()
        {
            var (state, u) = Game()
                .Place(Team.Player1, 0, 0, Mortar())
                .Place(Team.Player2, 3, 3)
                .Place(Team.Player2, 3, 4) // 범위 안 (십자 위)
                .Place(Team.Player2, 4, 4) // 범위 밖 (대각선)
                .Place(Team.Player1, 2, 3) // 범위 안 아군
                .Start();

            SkillResult result = Use(state, u[0], MortarPiece.BombardId, 3, 3);

            // 설치는 상태효과가 아니다: 상태 목록에 없고 설치 이벤트만 남는다
            Assert.True(u[0].IsInstalled);
            Assert.Empty(u[0].Statuses);
            Assert.Equal(u[0].Id, Assert.Single(result.Events.OfType<UnitInstallChangedEvent>(), e => e.IsInstalled).UnitId);
            Assert.Equal(2, u[0].Stats.Shield);
            Assert.Equal(10, u[1].Stats.CurrentHp);
            Assert.Single(state.ScheduledStrikes);

            EndTurn(state); // P2 턴: 아직 착탄 안 함
            Assert.Equal(10, u[1].Stats.CurrentHp);

            EndTurn(state); // P1 턴 시작: 착탄
            Assert.Equal(5, u[1].Stats.CurrentHp);
            Assert.Equal(5, u[2].Stats.CurrentHp);
            Assert.Equal(10, u[3].Stats.CurrentHp);
            Assert.Equal(10, u[4].Stats.CurrentHp);
            Assert.Empty(state.ScheduledStrikes);
            Assert.Contains(state.Events.Since(0), e => e is UnitDamagedEvent d && d.TargetId == u[1].Id && d.Type == DamageType.Area);
        }

        // 사용자 확정: 착탄한 턴에는 다시 포격 또는 해체만 남는다. 다시 포격해도 보호막은 재충전되지 않는다
        [Fact]
        public void Bombard_LandingTurn_LeavesOnlyBombardOrUninstall()
        {
            var (state, u) = Game()
                .Place(Team.Player1, 0, 0, Mortar())
                .Place(Team.Player2, 1, 1)
                .Start();
            Use(state, u[0], MortarPiece.BombardId, 4, 4);
            EndTurn(state);
            Hit(state, u[0], 1); // 보호막 2 → 1
            EndTurn(state); // 착탄

            Assert.Empty(u[0].TurnState.UsedSkillIds); // 착탄은 행동이 아니다
            Assert.Equal(SkillFailReason.None, Check(state, u[0], MortarPiece.BombardId, 4, 4));
            Assert.Equal(SkillFailReason.None, Check(state, u[0], MortarPiece.UninstallId, 0, 0));
            Assert.Equal(SkillFailReason.ConditionNotMet, Check(state, u[0], MortarPiece.ShockShellId, 1, 1));
            Assert.Equal(MoveFailReason.Installed, new MoveAction(u[0], new Position(0, 1)).Validate(state));
            Assert.Equal(AttackFailReason.Installed, new AttackAction(u[0], u[1]).Validate(state));

            SkillResult again = Use(state, u[0], MortarPiece.BombardId, 4, 4);
            Assert.Equal(1, u[0].Stats.Shield);
            Assert.Empty(again.Events.OfType<UnitInstallChangedEvent>()); // 이미 설치 중이면 바뀌지 않는다
        }

        // 사용자 확정: 착탄 위치는 조준한 칸에 고정, 예상하고 움직이면 피할 수 있다
        [Fact]
        public void Bombard_EnemyMovingOutOfAimedArea_Dodges()
        {
            var (state, u) = Game()
                .Place(Team.Player1, 0, 0, Mortar())
                .Place(Team.Player2, 3, 3)
                .Start();

            Use(state, u[0], MortarPiece.BombardId, 3, 3);
            EndTurn(state);
            new MoveAction(u[1], new Position(3, 6)).Execute(state);
            EndTurn(state);

            Assert.Equal(10, u[1].Stats.CurrentHp);
        }

        // 사용자 확정: 착탄 전에 시전자가 죽어도 예약은 취소되지 않고 그대로 착탄한다
        [Fact]
        public void Bombard_StillLandsWhenCasterDiesBeforeImpact()
        {
            var (state, u) = Game()
                .Place(Team.Player1, 0, 0, Mortar())
                .Place(Team.Player1, 6, 0)
                .Place(Team.Player2, 3, 3)
                .Start();

            Use(state, u[0], MortarPiece.BombardId, 3, 3);
            EndTurn(state);
            DamageSystem.Apply(state, new DamageRequest(u[2], u[0], 99, DamageType.Direct));

            Assert.False(u[0].IsAlive);
            Assert.Single(state.ScheduledStrikes);

            EndTurn(state);
            Assert.Empty(state.ScheduledStrikes);
            Assert.Equal(5, u[2].Stats.CurrentHp);
        }

        [Fact]
        public void Bombard_AllowsOneActiveStrikePerCaster()
        {
            var (state, u) = Game()
                .Place(Team.Player1, 0, 0, Mortar())
                .Place(Team.Player2, 6, 6)
                .Start();
            var condition = new Skills.Conditions.MaxActiveStrikesCondition(MortarPiece.BombardId, 1);

            Assert.True(condition.IsMet(state, u[0]));
            Use(state, u[0], MortarPiece.BombardId, 3, 3);
            Assert.False(condition.IsMet(state, u[0]));
        }

        #endregion

        #region Mortar - Uninstall

        // 사용자 확정: 해체는 설치 중에만 가능. 설치와 보호막이 사라지고, 해체한 턴에도 이동/충격탄 가능
        [Fact]
        public void Uninstall_RemovesInstallAndShield_ThenMoveAndShockShellAreAllowed()
        {
            var (state, u) = Game()
                .WithRules(r => { r.Ap.MaxAp = 12; r.Ap.StartAp = 12; })
                .Place(Team.Player1, 0, 0, Mortar())
                .Place(Team.Player2, 1, 2)
                .Start();
            Assert.Equal(SkillFailReason.ConditionNotMet, Check(state, u[0], MortarPiece.UninstallId, 0, 0));

            Use(state, u[0], MortarPiece.BombardId, 4, 4);
            EndTurn(state);
            EndTurn(state);

            SkillResult result = Use(state, u[0], MortarPiece.UninstallId, 0, 0);
            Assert.False(u[0].IsInstalled);
            Assert.False(Assert.Single(result.Events.OfType<UnitInstallChangedEvent>()).IsInstalled);
            Assert.Equal(0, u[0].Stats.Shield);
            Assert.Equal(SkillFailReason.None, Check(state, u[0], MortarPiece.ShockShellId, 1, 2));
            Assert.Equal(MoveFailReason.None, new MoveAction(u[0], new Position(0, 1)).Validate(state));

            EndTurn(state);
            EndTurn(state);
            Assert.Equal(SkillFailReason.None, Check(state, u[0], MortarPiece.ShockShellId, 1, 2));
            Assert.Equal(MoveFailReason.None, new MoveAction(u[0], new Position(0, 1)).Validate(state));
        }

        // 사용자 확정: 설치 중에도 외부 강제 이동(실 관문 등)은 허용
        [Fact]
        public void Installed_MortarCanStillBeWarpedByAlly()
        {
            var (state, u) = Game()
                .Place(Team.Player1, 0, 0, With(SeamstressPiece.WarpId))
                .Place(Team.Player1, 1, 0, Mortar())
                .Place(Team.Player2, 6, 6)
                .Start();
            InstallMortar(u[1]);

            Warp(u[0], (1, 0), (2, 0)).Execute(state);

            Assert.Equal(new Position(2, 0), u[1].Position);
        }

        #endregion

        #region Mortar - Shock shell / Knockback

        // 사용자 확정(코어 규칙): 세로 차이 >= 가로 차이면 상하, 가로 차이가 더 크면 좌우. 미는 쪽에서 멀어지는 방향
        [Theory]
        [InlineData(5, 4, 1, 0)]   // 가로 2 > 세로 1 → 오른쪽
        [InlineData(4, 5, 0, 1)]   // 세로 2 > 가로 1 → 위
        [InlineData(5, 5, 0, 1)]   // 같으면 상하 → 위
        [InlineData(1, 1, 0, -1)]  // 같으면 상하 → 아래
        [InlineData(0, 4, -1, 0)]  // 가로 3 > 세로 1 → 왼쪽
        public void Knockback_Direction_FollowsAxisWithLargerGap_TiesGoVertical(int targetX, int targetY, int expectedX, int expectedY)
        {
            Assert.Equal((expectedX, expectedY), Knockback.GetDirection(new Position(3, 3), new Position(targetX, targetY)));
        }

        [Fact]
        public void ShockShell_DamagesAndPushesEnemyAway()
        {
            var (state, u) = Game()
                .Place(Team.Player1, 3, 1, Mortar())
                .Place(Team.Player2, 4, 2)
                .Start();

            SkillResult result = Use(state, u[0], MortarPiece.ShockShellId, 4, 2);

            Assert.Equal(9, u[1].Stats.CurrentHp);
            Assert.Equal(new Position(4, 4), u[1].Position); // 가로 1 = 세로 1 → 위로 2칸
            Assert.All(result.Events.OfType<UnitMovedEvent>(), e => Assert.Equal(MoveKind.Knockback, e.Kind));
        }

        // 사용자 확정: 밀어낸 뒤 이동 거리 제한(누적 2칸)을 건다. [가정] 지속은 대상의 다음 턴(볼라와 같음)
        [Fact]
        public void ShockShell_LimitsTargetMoveDistanceAfterPush()
        {
            var (state, u) = Game()
                .Place(Team.Player1, 3, 1, Mortar())
                .Place(Team.Player2, 4, 2)
                .Start();

            Use(state, u[0], MortarPiece.ShockShellId, 4, 2);
            Assert.NotNull(u[1].FindStatus(StatusLibrary.DistanceLimitId));

            EndTurn(state); // 대상의 턴
            Assert.Equal(MoveFailReason.DistanceLimited, new MoveAction(u[1], new Position(1, 4)).Validate(state)); // 3칸
            Assert.Equal(MoveFailReason.None, new MoveAction(u[1], new Position(2, 4)).Validate(state));            // 2칸

            EndTurn(state); // 대상의 턴 종료: 해제
            Assert.Null(u[1].FindStatus(StatusLibrary.DistanceLimitId));
        }

        // 사용자 확정: 벽/유닛/장애물/보드 끝에 막히면 그 앞에서 멈추고 추가 피해 없음
        [Fact]
        public void ShockShell_StopsBeforeBlocker_WithoutExtraDamage()
        {
            var (state, u) = Game()
                .WithMap(".......", ".......", "...#...", ".......", ".......", ".......", ".......")
                .WithRules(r => r.Ap.StartAp = 6)
                .Place(Team.Player1, 3, 1, Mortar())
                .Place(Team.Player2, 3, 2)
                .Place(Team.Player1, 0, 4, Mortar())
                .Place(Team.Player2, 0, 5)
                .Start();

            Use(state, u[0], MortarPiece.ShockShellId, 3, 2); // 벽 (3,4) 앞
            Use(state, u[2], MortarPiece.ShockShellId, 0, 5); // 보드 끝 (0,6)

            Assert.Equal(new Position(3, 3), u[1].Position);
            Assert.Equal(new Position(0, 6), u[3].Position);
            Assert.Equal(9, u[1].Stats.CurrentHp);
            Assert.Equal(9, u[3].Stats.CurrentHp);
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

        #region Obstacle

        // 명세 11.3: 장애물은 이동을 막지만 공격/스킬 사거리는 막지 않는다
        [Fact]
        public void Obstacle_BlocksMovementAndDash_ButNotAttackRange()
        {
            var (state, u) = Game()
                .Place(Team.Player1, 0, 0, With(SeamstressPiece.ObstacleId))
                .Place(Team.Player2, 0, 3, TestGame.Stats(range: 3))
                .Place(Team.Player2, 0, 5, With(WarriorPiece.DashId))
                .Start();

            Use(state, u[0], SeamstressPiece.ObstacleId, 0, 2);
            EndTurn(state);

            Assert.True(state.Board.GetCell(new Position(0, 2)).HasObstacle);
            Assert.Equal(MoveFailReason.PathBlocked, new MoveAction(u[1], new Position(0, 1)).Validate(state));
            Assert.Equal(AttackFailReason.None, new AttackAction(u[1], u[0]).Validate(state));

            new MoveAction(u[1], new Position(1, 3)).Execute(state); // 돌진 경로 비우기
            Assert.Equal(SkillFailReason.InvalidTarget, Check(state, u[2], WarriorPiece.DashId, 0, 2)); // 장애물 칸
            Assert.Equal(SkillFailReason.None, Check(state, u[2], WarriorPiece.DashId, 0, 3));
        }

        private static Obstacle ObstacleAt(GameState state, int x, int y) =>
            state.Board.GetCell(new Position(x, y)).GetEffect(CellEffectLayer.Obstacle) as Obstacle;

        // 장애물은 체력 4. 양 팀 모두 기본 공격으로 공격력만큼 깎고, 0 이 되면 부서진다. AP 와 그 턴의 기본 공격을 쓴다
        [Fact]
        public void Obstacle_BasicAttack_DealsAttackDamage_AndBreaksAtZeroHp_FromEitherTeam()
        {
            var (state, u) = Game()
                .Place(Team.Player1, 0, 0, With(SeamstressPiece.ObstacleId))
                .Place(Team.Player1, 1, 1)
                .Place(Team.Player2, 1, 3)
                .WithRules(r => r.Ap.StartAp = 6)
                .Start();
            Use(state, u[0], SeamstressPiece.ObstacleId, 0, 2);
            Assert.Equal(4, ObstacleAt(state, 0, 2).Hp);
            Assert.Equal(AttackFailReason.None, new AttackObstacleAction(u[1], new Position(0, 2)).Validate(state)); // 아군

            EndTurn(state);
            int apBefore = state.CurrentPlayer.Ap.Current;
            AttackObstacleResult result = new AttackObstacleAction(u[2], new Position(0, 2)).Execute(state); // 적, 공격력 3

            Assert.False(result.Destroyed);
            Assert.Equal(1, ObstacleAt(state, 0, 2).Hp);
            Assert.Equal(u[2].Id, Assert.Single(result.Events.OfType<ObstacleHitEvent>()).AttackerId);
            var damaged = Assert.Single(result.Events.OfType<ObstacleDamagedEvent>());
            Assert.Equal((3, 1, 4), (damaged.AppliedAmount, damaged.HpAfter, damaged.MaxHp));
            Assert.Equal(apBefore - 2, state.CurrentPlayer.Ap.Current);
            Assert.Equal(AttackFailReason.AlreadyUsedThisTurn, new AttackAction(u[2], u[1]).Validate(state)); // 장애물 공격도 기본 공격

            var snapshot = new MiniChess.Core.Controller.GameController(state).GetSnapshot(Team.Player1);
            var cell = snapshot.CellEffects.Single(e => e.Position == new Position(0, 2) && e.Kind == CellEffectKinds.Obstacle);
            Assert.Equal((1, 4), (cell.Hp, cell.MaxHp));

            EndTurn(state);
            EndTurn(state);
            result = new AttackObstacleAction(u[2], new Position(0, 2)).Execute(state);

            Assert.True(result.Destroyed);
            Assert.Equal(1, result.Events.OfType<ObstacleDamagedEvent>().Single().AppliedAmount); // 남은 체력까지만
            Assert.False(state.Board.GetCell(new Position(0, 2)).HasObstacle);
            Assert.Contains(result.Events, e => e is CellEffectRemovedEvent removed && removed.Reason == CellEffectRemoveReason.Destroyed);
        }

        // 장애물 = 체력만 있는 중립 유닛: 피해를 주는 단일 대상 스킬로 지정할 수 있고(양 팀 모두), 피해만 받는다
        [Fact]
        public void Obstacle_CanBeTargetedByDamagingSingleTargetSkill_OfEitherTeam_TakingOnlyDamage()
        {
            var (state, u) = Game()
                .Place(Team.Player1, 0, 0, With(SeamstressPiece.ObstacleId))
                .Place(Team.Player1, 0, 3, With(InquisitorPiece.JudgmentId))
                .Place(Team.Player2, 6, 6)
                .WithRules(r => r.Ap.StartAp = 6)
                .Start();
            Use(state, u[0], SeamstressPiece.ObstacleId, 0, 2);

            Assert.Equal(SkillFailReason.None, Check(state, u[1], InquisitorPiece.JudgmentId, 0, 2)); // 우리 팀 장애물
            SkillResult result = Use(state, u[1], InquisitorPiece.JudgmentId, 0, 2);

            Assert.Equal(1, ObstacleAt(state, 0, 2).Hp); // 심판 피해 3
            Assert.Single(result.Events.OfType<ObstacleDamagedEvent>());
            Assert.DoesNotContain(result.Events, e => e is UnitMovedEvent || e is StatusAppliedEvent);
            Assert.Equal(new Position(0, 3), u[1].Position);
        }

        // 피해가 없는 단일 대상 스킬(사슬 속박 피해 0, 봉인)은 장애물을 지정할 수 없다
        [Fact]
        public void Obstacle_CannotBeTargetedBySkillWithoutDamage()
        {
            var (state, u) = Game()
                .Place(Team.Player1, 0, 0, With(SeamstressPiece.ObstacleId))
                .Place(Team.Player1, 0, 3, With(ChainGuardPiece.ChainBindId))
                .Place(Team.Player1, 1, 3, Sculptor())
                .Place(Team.Player2, 6, 6)
                .WithRules(r => { r.Ap.MaxAp = 8; r.Ap.StartAp = 8; })
                .Start();
            Use(state, u[0], SeamstressPiece.ObstacleId, 0, 2);

            Assert.Equal(SkillFailReason.InvalidTarget, Check(state, u[1], ChainGuardPiece.ChainBindId, 0, 2));
            Assert.Equal(SkillFailReason.InvalidTarget, Check(state, u[2], SculptorPiece.SealId, 1, 2));
        }

        // 연속 베기도 예외 없이 장애물을 대상으로 고를 수 있다
        [Fact]
        public void Obstacle_CanBeChainSlashed()
        {
            var (state, u) = Game()
                .Place(Team.Player1, 0, 0, With(SeamstressPiece.ObstacleId))
                .Place(Team.Player1, 0, 3, Assassin())
                .Place(Team.Player2, 6, 6)
                .WithRules(r => { r.Ap.MaxAp = 8; r.Ap.StartAp = 8; })
                .Start();
            Use(state, u[0], SeamstressPiece.ObstacleId, 0, 2); // (0,2), (1,2)

            UseChain(state, u[1], new Position(0, 2), new Position(1, 2), new Position(2, 2)); // 두 칸 각 3

            Assert.Equal(1, ObstacleAt(state, 0, 2).Hp);
            Assert.Equal(1, ObstacleAt(state, 1, 2).Hp);
            Assert.Equal(new Position(2, 2), u[1].Position);
        }

        // 범위 스킬 피해와 장판 피해도 받는다(양 팀 모두). 장판은 적 유닛과 같은 박자(장판 주인의 상대 턴 종료)에 들어간다
        [Fact]
        public void Obstacle_TakesAreaSkillDamage_AndFieldDamage()
        {
            var (state, u) = Game()
                .Place(Team.Player1, 0, 0, With(SeamstressPiece.ObstacleId))
                .Place(Team.Player1, 3, 0, With(FlamePiece.FlameZoneId))
                .Place(Team.Player2, 6, 6)
                .WithRules(r => { r.Ap.MaxAp = 8; r.Ap.StartAp = 8; })
                .Start();
            Use(state, u[0], SeamstressPiece.ObstacleId, 0, 2); // (0,2), (1,2)

            Use(state, u[1], FlamePiece.FlameZoneId, 0, 2); // 우리 팀 화염지대: 십자 안 (0,2), (1,2)
            Assert.Equal(2, ObstacleAt(state, 0, 2).Hp); // 설치 즉시 피해 2
            Assert.Equal(2, ObstacleAt(state, 1, 2).Hp);

            EndTurn(state); // 장판 주인(P1) 턴 종료: 피해 없음
            Assert.Equal(2, ObstacleAt(state, 0, 2).Hp);

            EndTurn(state); // P2 턴 종료: 장판 피해 → 파괴
            Assert.Null(ObstacleAt(state, 0, 2));
            Assert.Null(ObstacleAt(state, 1, 2));
        }

        // 포격 착탄도 받는다
        [Fact]
        public void Obstacle_TakesScheduledStrikeDamage()
        {
            var (state, u) = Game()
                .Place(Team.Player1, 6, 0, With(SeamstressPiece.ObstacleId))
                .Place(Team.Player1, 0, 0, Mortar())
                .Place(Team.Player2, 6, 6)
                .WithRules(r => { r.Ap.MaxAp = 8; r.Ap.StartAp = 8; })
                .Start();
            Use(state, u[0], SeamstressPiece.ObstacleId, 3, 3); // (3,3), (4,3)
            Use(state, u[1], MortarPiece.BombardId, 3, 3);
            EndTurn(state);
            EndTurn(state); // P1 턴 시작: 착탄 5

            Assert.Null(ObstacleAt(state, 3, 3));
            Assert.Null(ObstacleAt(state, 4, 3));
            Assert.Contains(state.Events.Since(0), e => e is ObstacleDamagedEvent d && d.Type == DamageType.Area && d.Position == new Position(3, 3));
        }

        // 피로도와 돌진 전방 공격도 받는다
        [Fact]
        public void Obstacle_TakesFatigueAndDashFrontStrikeDamage()
        {
            var (state, u) = Game()
                .Place(Team.Player1, 1, 0, With(SeamstressPiece.ObstacleId))
                .Place(Team.Player1, 0, 0, With(WarriorPiece.DashId))
                .Place(Team.Player2, 6, 6)
                .WithRules(r =>
                {
                    r.Ap.StartAp = 6;
                    r.Fatigue = new FatigueRuleData { StartRound = 1, InitialDamage = 1, DamageIncreasePerRound = 0 };
                })
                .Start();
            Use(state, u[0], SeamstressPiece.ObstacleId, 0, 2); // (0,2), (1,2)

            Use(state, u[1], WarriorPiece.DashId, 0, 1); // 앞 칸 (0,2) 장애물에 3
            Assert.Equal(1, ObstacleAt(state, 0, 2).Hp);

            EndTurn(state); // 피로도 1
            Assert.Null(ObstacleAt(state, 0, 2));
            Assert.Equal(3, ObstacleAt(state, 1, 2).Hp);
        }

        [Fact]
        public void Obstacle_AttackRequiresRangeAndAnObstacle()
        {
            var (state, u) = Game()
                .Place(Team.Player1, 0, 0, With(SeamstressPiece.ObstacleId))
                .Place(Team.Player1, 6, 0)
                .Place(Team.Player2, 6, 6)
                .WithRules(r => r.Ap.StartAp = 6)
                .Start();
            Use(state, u[0], SeamstressPiece.ObstacleId, 0, 2);

            Assert.Equal(AttackFailReason.OutOfRange, new AttackObstacleAction(u[1], new Position(0, 2)).Validate(state));
            Assert.Equal(AttackFailReason.InvalidTarget, new AttackObstacleAction(u[1], new Position(5, 0)).Validate(state));
        }

        // 명세 11.3: 점령 칸에는 생성 불가. 유닛이 있는 칸에도 불가
        [Fact]
        public void Obstacle_CannotBePlacedOnCaptureTileOrOccupiedCell()
        {
            var (state, u) = Game()
                .WithMap(".......", ".......", ".......", "...C...", ".......", ".......", ".......")
                .Place(Team.Player1, 3, 1, With(SeamstressPiece.ObstacleId))
                .Place(Team.Player2, 3, 2)
                .Start();

            Assert.Equal(SkillFailReason.InvalidTarget, Check(state, u[0], SeamstressPiece.ObstacleId, 3, 3)); // 점령 칸
            Assert.Equal(SkillFailReason.InvalidTarget, Check(state, u[0], SeamstressPiece.ObstacleId, 3, 2)); // 유닛
            Assert.Equal(SkillFailReason.None, Check(state, u[0], SeamstressPiece.ObstacleId, 2, 2));
        }

        [Fact]
        public void Obstacle_AllowsOneActive_AndExpiresAfterLifetime()
        {
            var (state, u) = Game()
                .Place(Team.Player1, 0, 0, With(SeamstressPiece.ObstacleId))
                .Place(Team.Player2, 6, 6)
                .Start();
            Use(state, u[0], SeamstressPiece.ObstacleId, 0, 2);
            EndTurn(state); // P1 종료: 설치 턴은 세지 않음
            EndTurn(state);

            Assert.Equal(SkillFailReason.ConditionNotMet, Check(state, u[0], SeamstressPiece.ObstacleId, 2, 0));

            EndTurn(state); // P1 종료: 수명 2 → 1
            EndTurn(state);
            EndTurn(state); // P1 종료: 수명 0, 제거
            Assert.False(state.Board.GetCell(new Position(0, 2)).HasObstacle);
            Assert.False(state.Board.GetCell(new Position(1, 2)).HasObstacle);
        }

        // 사용자 확정: 기준 칸 + 옆 1칸, 일자 베기처럼 회전
        [Theory]
        [InlineData(AreaRotation.R0, 3, 2)]
        [InlineData(AreaRotation.R90, 2, 1)]
        [InlineData(AreaRotation.R180, 1, 2)]
        [InlineData(AreaRotation.R270, 2, 3)]
        public void Obstacle_PlacesTwoCells_Rotated(AreaRotation rotation, int x, int y)
        {
            var (state, u) = Game()
                .Place(Team.Player1, 0, 0, With(SeamstressPiece.ObstacleId))
                .Place(Team.Player2, 6, 6)
                .Start();

            var action = new UseSkillAction(u[0], SeamstressPiece.ObstacleId, new Position(2, 2), rotation);
            Assert.Equal(SkillFailReason.None, action.Validate(state));
            action.Execute(state);

            var obstacles = state.Board.AllCells().Where(c => c.HasObstacle).Select(c => c.Position).ToList();
            Assert.Equal(new[] { new Position(2, 2), new Position(x, y) }.OrderBy(p => p.Y).ThenBy(p => p.X), obstacles.OrderBy(p => p.Y).ThenBy(p => p.X));
        }

        // 사용자 확정: 옆 칸이 벽/점령 칸/유닛/보드 밖이면 그 칸만 건너뛰고 기준 칸에는 세운다
        [Theory]
        [InlineData(2, 2, AreaRotation.R0)]   // (3,2) 벽
        [InlineData(2, 2, AreaRotation.R180)] // (1,2) 점령 칸
        [InlineData(2, 2, AreaRotation.R270)] // (2,3) 유닛
        [InlineData(6, 1, AreaRotation.R0)]   // (7,1) 보드 밖
        public void Obstacle_SkipsUnplaceableSecondCell(int x, int y, AreaRotation rotation)
        {
            var (state, u) = Game()
                .WithMap(".......", ".......", ".......", ".......", ".C.#...", ".......", ".......")
                .Place(Team.Player1, 4, 0, With(SeamstressPiece.ObstacleId))
                .Place(Team.Player2, 2, 3)
                .Start();

            var action = new UseSkillAction(u[0], SeamstressPiece.ObstacleId, new Position(x, y), rotation);
            Assert.Equal(SkillFailReason.None, action.Validate(state));
            action.Execute(state);

            Assert.Equal(new[] { new Position(x, y) }, state.Board.AllCells().Where(c => c.HasObstacle).Select(c => c.Position));
        }

        #endregion

        #region Shadow clone

        private static UnitBaseStats Scythe(int range = 1) =>
            TestGame.Stats("scythe", range: range, skills: new[] { ScythePiece.SlashId, ScythePiece.ShadowCloneId });

        private static Unit CloneOf(GameState state, Unit owner) =>
            state.GetPlayer(owner.Team).Units.Single(unit => unit.SummonOwner == owner && unit.IsAlive);

        // 명세 4.3 + 사용자 확정: 소환한 턴에도 본체는 계속 행동할 수 있고, 분신은 그 턴부터 팀 AP 로 이동/공격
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
            Assert.Equal(1, state.CurrentPlayer.Ap.Current); // 6 - 소환 3 - 이동 0(분신) - 공격 2
        }

        // 사용자 확정: 분신은 이동에 AP 를 쓰지 않는다(이동 AP 배율 0). 본체는 그대로 칸마다 쓴다.
        [Fact]
        public void ShadowClone_MovesWithoutAp_OwnerStillPaysPerCell()
        {
            var (state, u) = Game()
                .Place(Team.Player1, 3, 0, Scythe())
                .Place(Team.Player2, 6, 6)
                .WithRules(r => r.Ap.StartAp = 6)
                .Start();
            Use(state, u[0], ScythePiece.ShadowCloneId, 3, 1);
            Unit clone = CloneOf(state, u[0]);

            new MoveAction(clone, new Position(3, 4)).Execute(state);
            Assert.Equal(3, state.CurrentPlayer.Ap.Current); // 6 - 소환 3 - 분신 3칸 0

            new MoveAction(u[0], new Position(1, 0)).Execute(state);
            Assert.Equal(1, state.CurrentPlayer.Ap.Current); // 본체 2칸 2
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

        // 사용자 확정: 본체가 죽으면 분신도 사라진다. 분신이 죽어도 이미 건 표식은 유지(명세 4.5)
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

        // 사용자 확정: 분신은 점령을 진행하지 못한다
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

        #endregion

        #region Curse mark

        // 사용자 확정: 저주 표식은 지속 제한이 없고 발동할 때까지 남는다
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

        // 명세 4.5 설계안 + 사용자 확정: 본체의 유효 타격 시 표식 소모, 추가 피해 1회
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

        // 명세 4.4 + 사용자 확정: AP 1, 거리 무제한, 교환 후 본체 공격 가능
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

        // 사용자 확정: 소환한 턴에도 바로 교환할 수 있고, 공격 후에도 교환할 수 있다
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

        // [가정] 수리검: 사거리 3(정사각형) 안 적 한 명 피해 2. 벽은 막지 않는다
        [Fact]
        public void Shuriken_DamagesOneEnemyInSquareRange()
        {
            var (state, u) = Game()
                .WithMap(".......", ".......", ".......", ".......", ".......", "#######", ".......")
                .Place(Team.Player1, 0, 0, Assassin())
                .Place(Team.Player2, 3, 3)
                .Place(Team.Player2, 4, 0)
                .Start();

            Assert.Equal(SkillFailReason.InvalidTarget, Check(state, u[0], AssassinPiece.ShurikenId, 4, 0)); // 사거리 초과

            Use(state, u[0], AssassinPiece.ShurikenId, 3, 3); // 대각선 3칸, 벽 줄 너머
            Assert.Equal(8, u[1].Stats.CurrentHp);
        }

        // 사용자 확정: 한 명만 고르면 높은 피해, 마지막 대상 주변 1칸(대각선 포함) 중 고른 칸에 순간이동해 착지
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

        // 사용자 확정: 첫 대상의 연쇄 거리(2, 정사각형) 안 다른 적까지 고를 수 있고, 두 명이면 각자 낮은 피해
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

        // 사용자 확정: 착지할 칸(벽/유닛 없는 주변 1칸)이 없는 대상은 고를 수 없다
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

        // 사용자 확정: 시전자가 서 있는 칸도 착지 칸(제자리, 이동 없음)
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

        // 사용자 확정: 대상이 죽어도 지정한 착지 칸으로 간다. 첫 대상이 죽어도 두 번째 대상은 벤다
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

        #endregion

        #region Sculptor

        private static UnitBaseStats Sculptor() =>
            TestGame.Stats("sculptor", skills: new[] { SculptorPiece.SealId, SculptorPiece.CorrectionId });

        private static void Seal(GameState state, Unit target, Unit source) =>
            Statuses.StatusSystem.Apply(state, StatusLibrary.Sealed(), target, source);

        private static UseSkillAction Correction(Unit caster, Position target, Position direction) =>
            new UseSkillAction(caster, SculptorPiece.CorrectionId, new[] { target, direction });

        // 기획 확정: 봉인 중 이동/기본 공격/스킬 불가, 아군·적 모두 대상으로 지정 불가
        [Fact]
        public void Seal_BlocksActions_AndMakesUntargetable()
        {
            var (state, u) = Game()
                .WithRules(r => { r.Ap.MaxAp = 12; r.Ap.StartAp = 12; })
                .Place(Team.Player1, 3, 3, Sculptor())
                .Place(Team.Player1, 2, 4, Sculptor())
                .Place(Team.Player2, 3, 4, Sculptor())
                .Start();

            Use(state, u[0], SculptorPiece.SealId, 3, 4);

            Assert.NotNull(u[2].FindStatus(StatusLibrary.SealedId));
            Assert.Equal(AttackFailReason.InvalidTarget, new AttackAction(u[1], u[2]).Validate(state));
            Assert.Equal(SkillFailReason.InvalidTarget, Check(state, u[1], SculptorPiece.SealId, 3, 4));
            Assert.Equal(SkillFailReason.InvalidTarget, Correction(u[1], new Position(3, 4), new Position(4, 4)).Validate(state));

            EndTurn(state);

            Assert.Equal(MoveFailReason.Sealed, new MoveAction(u[2], new Position(3, 5)).Validate(state));
            Assert.Equal(AttackFailReason.BlockedByStatus, new AttackAction(u[2], u[0]).Validate(state));
            Assert.Equal(SkillFailReason.BlockedByStatus, Check(state, u[2], SculptorPiece.SealId, 3, 3));
        }

        // 기획 확정: 장판/지속 피해를 포함한 모든 피해 무효. 회복도 받지 않는다(사용자 확정)
        [Fact]
        public void Seal_BlocksAllDamageAndHealing()
        {
            var (state, u) = Game()
                .Place(Team.Player1, 3, 3, Sculptor())
                .Place(Team.Player2, 3, 4, TestGame.Stats(hp: 10))
                .Start();
            DamageSystem.Apply(state, new DamageRequest(u[0], u[1], 3, DamageType.Direct));
            Statuses.StatusSystem.Apply(state, StatusLibrary.Burn(damagePerTrigger: 2, triggers: 2), u[1], u[0]);
            Seal(state, u[1], u[0]);

            DamageSystem.Apply(state, new DamageRequest(u[0], u[1], 5, DamageType.Direct));
            DamageSystem.Heal(state, u[0], u[1], 3);
            EndTurn(state);
            EndTurn(state); // 대상(P2) 턴 종료: 화상 발동은 무효, 봉인 해제

            Assert.Equal(7, u[1].Stats.CurrentHp);
            Assert.Null(u[1].FindStatus(StatusLibrary.SealedId));
            Assert.NotNull(u[1].FindStatus(StatusLibrary.BurnId)); // 다른 상태의 지속시간은 정상 감소
        }

        // 기획 제안: 대상 소유자의 다음 턴 종료에 해제. 자신/아군에게 걸면 상대 턴을 지나 내 다음 턴 끝까지
        [Fact]
        public void Seal_ReleasesAtEndOfTargetOwnersNextTurn()
        {
            var (state, u) = Game()
                .WithRules(r => { r.Ap.MaxAp = 12; r.Ap.StartAp = 12; })
                .Place(Team.Player1, 3, 3, Sculptor())
                .Place(Team.Player1, 0, 0, Sculptor())
                .Place(Team.Player2, 3, 4)
                .Start();
            Use(state, u[0], SculptorPiece.SealId, 3, 4);
            Use(state, u[1], SculptorPiece.SealId, 0, 0);

            EndTurn(state);
            Assert.NotNull(u[2].FindStatus(StatusLibrary.SealedId));
            EndTurn(state);
            Assert.Null(u[2].FindStatus(StatusLibrary.SealedId));
            Assert.NotNull(u[1].FindStatus(StatusLibrary.SealedId));
            EndTurn(state);
            Assert.Null(u[1].FindStatus(StatusLibrary.SealedId));
        }

        // 사용자 확정: 봉인된 호위자는 호위하지 못한다(피해는 원래 대상이 받음)
        [Fact]
        public void Seal_SealedGuardianDoesNotGuard()
        {
            var (state, u) = Game()
                .Place(Team.Player1, 3, 3, TestGame.Stats(hp: 10))
                .Place(Team.Player1, 3, 2, TestGame.Stats(hp: 10))
                .Place(Team.Player2, 3, 4, TestGame.Stats(attack: 3))
                .Start();
            Statuses.StatusSystem.Apply(state, StatusLibrary.Guard(maxDistance: 2), u[0], u[1]);
            Seal(state, u[1], u[2]);

            DamageSystem.Apply(state, new DamageRequest(u[2], u[0], 3, DamageType.Direct));

            Assert.Equal(7, u[0].Stats.CurrentHp);
            Assert.Equal(10, u[1].Stats.CurrentHp);
        }

        // 사용자 확정: 점령 칸 위에서 봉인되면 점령하지 않은 것으로 보고 진행도가 0 이 된다
        [Fact]
        public void Seal_OnCaptureTile_ResetsCaptureProgress()
        {
            var (state, u) = Game()
                .WithMap(".......", ".......", ".......", "...C...", ".......", ".......", ".......")
                .Place(Team.Player1, 3, 0, Sculptor())
                .Place(Team.Player2, 3, 3)
                .Start();
            EndTurn(state);
            Assert.Equal(1, state.Capture.GetProgress(Team.Player2));
            EndTurn(state);

            Use(state, u[0], SculptorPiece.SealId, 3, 3);
            EndTurn(state);

            Assert.Equal(0, state.Capture.GetProgress(Team.Player2));
            Assert.True(state.Capture.IsActive);
        }

        // 사용자 확정: 상하좌우로 2칸 안의 칸을 골라 그 칸까지(1칸 또는 2칸) 강제 이동. 결과 예측 지원
        [Theory]
        [InlineData(4, 5)] // 1칸
        [InlineData(5, 5)] // 2칸
        public void Correction_PushesEnemyToChosenCell_OneOrTwoCells_WithPreview(int x, int y)
        {
            var (state, u) = Game()
                .Place(Team.Player1, 3, 3, Sculptor())
                .Place(Team.Player2, 3, 5, TestGame.Stats(hp: 10))
                .Start();
            Position target = new Position(3, 5), chosen = new Position(x, y);

            // 위 1칸(보드 끝), 오른쪽/아래/왼쪽 각 2칸
            Assert.Equal(7, SkillQueries.GetValidTargets(state, u[0], SculptorPiece.CorrectionId, new[] { target }).Count);
            Assert.Equal(chosen, SkillQueries.PredictPush(state, u[0], SculptorPiece.CorrectionId, new[] { target, chosen }));

            SkillResult result = Correction(u[0], target, chosen).Execute(state);

            Assert.Equal(chosen, u[1].Position);
            Assert.Equal(8, u[1].Stats.CurrentHp);
            Assert.All(result.Events.OfType<UnitMovedEvent>(), moved => Assert.Equal(MoveKind.Knockback, moved.Kind));
        }

        // 사용자 확정: 2칸을 골라도 도중에 막히면 그 앞에서 멈춘다
        [Fact]
        public void Correction_TwoCells_StopsBeforeBlocker()
        {
            var (state, u) = Game()
                .WithMap(".......", ".....#.", ".......", ".......", ".......", ".......", ".......")
                .Place(Team.Player1, 3, 3, Sculptor())
                .Place(Team.Player2, 3, 5, TestGame.Stats(hp: 10))
                .Start();
            Position target = new Position(3, 5), wall = new Position(5, 5), stop = new Position(4, 5);

            Assert.Equal(stop, SkillQueries.PredictPush(state, u[0], SculptorPiece.CorrectionId, new[] { target, wall }));
            Correction(u[0], target, wall).Execute(state);

            Assert.Equal(stop, u[1].Position);
        }

        // 사용자 확정: 막힌 방향도 고를 수 있다(밀기 시도). 밀리지 않고 피해만, 다른 방향으로 바꾸지 않음
        [Fact]
        public void Correction_TowardBlockedCell_OnlyDamages()
        {
            var (state, u) = Game()
                .WithMap(".......", "..#....", ".......", ".......", ".......", ".......", ".......")
                .Place(Team.Player1, 3, 3, Sculptor())
                .Place(Team.Player2, 3, 5, TestGame.Stats(hp: 10))
                .Start();
            Position target = new Position(3, 5), wall = new Position(2, 5);
            int apBefore = state.GetPlayer(Team.Player1).Ap.Current;

            Assert.Equal(target, SkillQueries.PredictPush(state, u[0], SculptorPiece.CorrectionId, new[] { target, wall }));
            SkillResult result = Correction(u[0], target, wall).Execute(state);

            Assert.Equal(target, u[1].Position);
            Assert.Equal(8, u[1].Stats.CurrentHp);
            Assert.Empty(result.Events.OfType<UnitMovedEvent>());
            Assert.True(state.GetPlayer(Team.Player1).Ap.Current < apBefore);
        }

        #endregion

        #region Inquisitor

        private static UnitBaseStats Inquisitor() =>
            TestGame.Stats("inquisitor", skills: new[] { InquisitorPiece.PurifyId, InquisitorPiece.JudgmentId });

        // 사용자 확정: 정화는 상대 팀이 건 상태를 모두 지운다. 우리 팀이 건 상태는 종류와 상관없이 남는다
        [Fact]
        public void Purify_RemovesEveryStatusAppliedByEnemyTeam_AndKeepsOwnTeams()
        {
            var (state, u) = Game()
                .Place(Team.Player1, 3, 3, Inquisitor())
                .Place(Team.Player1, 3, 4)
                .Place(Team.Player2, 6, 6)
                .Start();
            Statuses.StatusSystem.Apply(state, StatusLibrary.Root(1, blocksExternalMoves: false), u[1], u[2]);
            Statuses.StatusSystem.Apply(state, StatusLibrary.Burn(damagePerTrigger: 1, triggers: 2), u[1], u[2]);
            Statuses.StatusSystem.Apply(state, StatusLibrary.Stunned(1), u[1], u[2]);
            Statuses.StatusSystem.Apply(state, StatusLibrary.DistanceLimit(maxCells: 1, targetTurns: 1), u[1], u[0]);
            Statuses.StatusSystem.Apply(state, StatusLibrary.Guard(2), u[1], u[0]);

            SkillResult result = Use(state, u[0], InquisitorPiece.PurifyId, 3, 4);

            Assert.Equal(new[] { StatusLibrary.DistanceLimitId, StatusLibrary.GuardId }, u[1].Statuses.Select(s => s.Definition.Id));
            Assert.Equal(3, result.Events.OfType<StatusRemovedEvent>().Count(e => e.Reason == StatusRemoveReason.Removed));
        }

        // [가정] 대상은 자신을 포함한 아군. 적은 지정할 수 없다
        [Fact]
        public void Purify_TargetsSelfOrAlly_NotEnemy()
        {
            var (state, u) = Game()
                .Place(Team.Player1, 3, 3, Inquisitor())
                .Place(Team.Player2, 3, 4)
                .Start();
            Statuses.StatusSystem.Apply(state, StatusLibrary.Poison(damagePerTrigger: 1, triggers: 2), u[0], u[1]);

            Assert.Equal(SkillFailReason.InvalidTarget, Check(state, u[0], InquisitorPiece.PurifyId, 3, 4));
            Use(state, u[0], InquisitorPiece.PurifyId, 3, 3);
            Assert.Empty(u[0].Statuses);
        }

        // 사용자 확정: 가까운 적 하나를 뒤로 밀어낸다. 기절은 걸지 않는다(기절 제거)
        [Fact]
        public void Judgment_PushesEnemyBack_WithoutStun()
        {
            var (state, u) = Game()
                .Place(Team.Player1, 3, 3, Inquisitor())
                .Place(Team.Player2, 3, 4)
                .Start();

            SkillResult result = Use(state, u[0], InquisitorPiece.JudgmentId, 3, 4);

            Assert.Equal(new Position(3, 6), u[1].Position); // 2칸
            Assert.Null(u[1].FindStatus(StatusLibrary.StunnedId));
            Assert.DoesNotContain(result.Events, e => e is StatusAppliedEvent);
        }

        // 사용자 확정: 심판은 피해 3 을 준 뒤 밀어낸다
        [Fact]
        public void Judgment_DealsDamage_ThenPushes()
        {
            var (state, u) = Game()
                .Place(Team.Player1, 3, 3, Inquisitor())
                .Place(Team.Player2, 3, 4)
                .Start();

            SkillResult result = Use(state, u[0], InquisitorPiece.JudgmentId, 3, 4);

            Assert.Equal(7, u[1].Stats.CurrentHp);
            Assert.Equal(new Position(3, 6), u[1].Position);
            List<GameEvent> events = result.Events.ToList();
            Assert.True(events.FindIndex(e => e is UnitDamagedEvent) < events.FindIndex(e => e is UnitMovedEvent));
        }

        // [가정] 피해로 죽으면 밀기는 일어나지 않는다
        [Fact]
        public void Judgment_KillingBlow_NoPush()
        {
            var (state, u) = Game()
                .Place(Team.Player1, 3, 3, Inquisitor())
                .Place(Team.Player2, 3, 4, TestGame.Stats(hp: 1))
                .Start();

            SkillResult result = Use(state, u[0], InquisitorPiece.JudgmentId, 3, 4);

            Assert.False(u[1].IsAlive);
            Assert.DoesNotContain(result.Events, e => e is UnitMovedEvent);
        }

        // [가정] "가까운 적" = 사거리 1(대각선 포함)
        [Fact]
        public void Judgment_OnlyReachesNearbyEnemy()
        {
            var (state, u) = Game()
                .Place(Team.Player1, 3, 3, Inquisitor())
                .Place(Team.Player2, 3, 5)
                .Place(Team.Player2, 4, 4)
                .Start();

            Assert.Equal(SkillFailReason.InvalidTarget, Check(state, u[0], InquisitorPiece.JudgmentId, 3, 5));
            Use(state, u[0], InquisitorPiece.JudgmentId, 4, 4);

            Assert.Equal(new Position(4, 6), u[2].Position); // 대각선은 세로 차이 >= 가로 차이 규칙으로 위쪽
        }

        #endregion
    }
}
