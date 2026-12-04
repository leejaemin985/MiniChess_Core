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
        #region Flame zone

        // 화염지대는 십자 5칸. 설치 즉시 피해 후 장판 피해, 상태이상 없음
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

        // 설치 즉시 피해는 적에게만 들어간다. 설치자가 죽어도 장판은 남아 수명대로 동작하고, 수명이 끝나면 사라진다
        [Fact]
        public void FlameZone_PlacementHitsEnemiesOnly_OutlivesItsCaster_AndExpires()
        {
            var (state, u) = Game()
                .Place(Team.Player1, 0, 0, With(FlamePiece.FlameZoneId))
                .Place(Team.Player2, 3, 4)
                .Place(Team.Player1, 2, 3) // 범위 안 아군
                .Place(Team.Player2, 6, 6)
                .WithRules(r => r.Ap.StartAp = 6)
                .Start();

            Use(state, u[0], FlamePiece.FlameZoneId, 3, 3);
            Assert.Equal(8, u[1].Stats.CurrentHp);
            Assert.Equal(10, u[2].Stats.CurrentHp);
            DamageSystem.Apply(state, new DamageRequest(null, u[0], 100, DamageType.Direct));
            Assert.False(u[0].IsAlive);

            EndTurn(state); // P1 종료: 설치 턴이라 수명이 줄지 않는다
            EndTurn(state); // P2 종료: 장판 3
            Assert.Equal(5, u[1].Stats.CurrentHp);
            EndTurn(state); // P1 종료: 수명 2 → 1
            EndTurn(state); // P2 종료: 장판 3
            Assert.Equal(2, u[1].Stats.CurrentHp);
            Assert.NotNull(state.Board.GetCell(new Position(3, 3)).GetEffect(CellEffectLayer.AreaEffect));

            EndTurn(state); // P1 종료: 수명 1 → 0
            Assert.Null(state.Board.GetCell(new Position(3, 3)).GetEffect(CellEffectLayer.AreaEffect));
            Assert.Equal(10, u[2].Stats.CurrentHp);
        }

        #endregion

        #region Compressed shell

        // 압축열탄 화상은 대상 소유자의 Turn End 에 피해를 준다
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
        // 화상은 출처별. 다른 유닛이 건 화상은 따로 걸리고, 같은 유닛이 같은 스킬로 다시 걸면 갱신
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

        #endregion
    }
}
