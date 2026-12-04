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
        #region Healing meadow

        // 회복 초원은 지정한 Turn Start 에만 회복한다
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

        // 회복 초원은 시전자당 동시 1개. 앞 초원이 만료되면(수명 2: 턴 3, 5 의 P1 종료) 다시 깔 수 있다.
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

        // 중심으로 벽은 고를 수 없고, 자기 칸은 고를 수 있다
        [Fact]
        public void HealingMeadow_CenterCannotBeWall()
        {
            var (state, u) = Game()
                .WithMap(".......", ".......", ".......", ".......", ".#.....", ".......", ".......")
                .Place(Team.Player1, 1, 1, With(GardenerPiece.HealingMeadowId))
                .Place(Team.Player2, 6, 6)
                .Start();

            Assert.Equal(SkillFailReason.InvalidTarget, Check(state, u[0], GardenerPiece.HealingMeadowId, 1, 2));
            Assert.Equal(SkillFailReason.None, Check(state, u[0], GardenerPiece.HealingMeadowId, 1, 1));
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

        // 보호막 Id 가 같아서 여러 원예부가 걸어도 쌓이지 않는다
        [Fact]
        public void SingleShield_FromTwoGardeners_DoesNotStack()
        {
            var (state, u) = Game()
                .Place(Team.Player1, 0, 0, With(GardenerPiece.SingleShieldId))
                .Place(Team.Player1, 2, 0, With(GardenerPiece.SingleShieldId))
                .Place(Team.Player1, 1, 0)
                .Place(Team.Player2, 6, 6)
                .WithRules(r => r.Ap.StartAp = 6)
                .Start();

            Use(state, u[0], GardenerPiece.SingleShieldId, 1, 0);
            Use(state, u[1], GardenerPiece.SingleShieldId, 1, 0);

            Assert.Equal(3, u[2].Stats.Shield);
        }

        #endregion
    }
}
