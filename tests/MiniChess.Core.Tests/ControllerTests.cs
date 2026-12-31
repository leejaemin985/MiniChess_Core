using MiniChess.Core.Actions;
using MiniChess.Core.Characters.Pieces;
using MiniChess.Core.Common;
using MiniChess.Core.Controller;
using MiniChess.Core.Effects;
using MiniChess.Core.Effects.Zones;
using MiniChess.Core.Events;
using MiniChess.Core.Presets;
using MiniChess.Core.Skills.Areas;
using MiniChess.Core.State;
using Xunit;

namespace MiniChess.Core.Tests
{
    /// <summary>컨트롤러(단일 진입점)만으로 경기를 진행한다. 프리셋 규칙/맵/캐릭터/스킬 사용.</summary>
    public class ControllerTests
    {
        private static readonly string[] Lineup =
        {
            WarriorPiece.PieceId, ArcherPiece.PieceId, GardenerPiece.PieceId, ScythePiece.PieceId,
        };

        private static GameController NewGame()
        {
            return GameController.Create(new GameConfig
            {
                Rules = PrototypeTestPreset.CreateRules(),
                Map = PrototypeTestPreset.CreateTestMap(),
                Characters = PrototypeTestPreset.CreateCharacters(),
                Skills = PrototypeTestPreset.CreateSkills(),
            });
        }

        private static List<UnitPlacement> Row(int y)
        {
            return Lineup.Select((id, x) => new UnitPlacement(id, new Position(x, y))).ToList();
        }

        /// <summary>Player1: (0..3, 1), Player2: (0..3, 5). 각 팀 유닛 Id 는 [전사, 궁수, 정원사, 낫] 순.</summary>
        private static (GameController Game, int[] P1, int[] P2) StartedGame()
        {
            GameController game = NewGame().WithLineups(Lineup);
            int[] p1 = game.PlaceUnits(new PlaceUnitsRequest(Team.Player1, Row(1))).Result.Units.Select(u => u.Id).ToArray();
            int[] p2 = game.PlaceUnits(new PlaceUnitsRequest(Team.Player2, Row(5))).Result.Units.Select(u => u.Id).ToArray();
            return (game, p1, p2);
        }

        private static int Ap(GameController game, Team team) => game.State.GetPlayer(team).Ap.Current;

        [Fact]
        public void Create_StartsInLineup_AndRejectsBattleCommands()
        {
            GameController game = NewGame();

            Assert.Equal(GamePhase.Lineup, game.State.Phase);
            Assert.Equal(14, game.GetPlacementCells(Team.Player1).Count);
            Assert.Equal(12, game.GetCharacters().Count);
            Assert.Equal(EndTurnFailReason.NotBattlePhase, game.EndTurn(new EndTurnRequest(Team.Player1)).Reason);
        }

        [Fact]
        public void Placement_ThroughController_StartsBattle()
        {
            GameController game = NewGame().WithLineups(Lineup);

            var first = game.PlaceUnits(new PlaceUnitsRequest(Team.Player2, Row(5)));
            var again = game.PlaceUnits(new PlaceUnitsRequest(Team.Player2, Row(6)));
            var second = game.PlaceUnits(new PlaceUnitsRequest(Team.Player1, Row(1)));

            Assert.True(first.Success);
            Assert.False(again.Success);
            Assert.Equal(PlaceFailReason.AlreadyPlaced, again.Reason);
            Assert.Null(again.Result);
            Assert.Empty(again.Events);
            Assert.True(second.Result.BattleStarted);
            Assert.Equal(GamePhase.Battle, game.State.Phase);
        }

        [Fact]
        public void Requests_ForUnknownOrOtherTeamsUnit_AreRejected_WithoutChangingState()
        {
            var (game, p1, p2) = StartedGame();
            int apBefore = Ap(game, Team.Player1);
            int eventsBefore = game.State.Events.Count;

            Assert.Equal(MoveFailReason.UnknownUnit, game.Move(new MoveRequest(Team.Player1, 999, new Position(0, 2))).Reason);
            Assert.Equal(MoveFailReason.NotYourUnit, game.Move(new MoveRequest(Team.Player1, p2[0], new Position(0, 4))).Reason);
            Assert.Equal(AttackFailReason.NotYourUnit, game.Attack(new AttackRequest(Team.Player1, p2[1], p1[1])).Reason);
            Assert.Equal(SkillFailReason.NotYourUnit, game.UseSkill(new UseSkillRequest(Team.Player2, p1[3], ScythePiece.SlashId, new Position(3, 3))).Reason);
            Assert.Equal(EndTurnFailReason.NotYourTurn, game.EndTurn(new EndTurnRequest(Team.Player2)).Reason);

            Assert.Equal(apBefore, Ap(game, Team.Player1));
            Assert.Equal(eventsBefore, game.State.Events.Count);
        }

        [Fact]
        public void OneTurn_MoveAttackSkillEndTurn_ThroughRequestsOnly()
        {
            var (game, p1, p2) = StartedGame();
            int archer = p1[1];
            int apStart = Ap(game, Team.Player1);

            // 이동: 궁수 (1,1) → (1,2)
            Assert.Contains(new Position(1, 2), game.GetMoveDestinations(archer));
            var move = game.Move(new MoveRequest(Team.Player1, archer, new Position(1, 2)));
            Assert.True(move.Success);
            Assert.Contains(move.Events, e => e is UnitMovedEvent);

            // 공격: 사거리 3 안의 적 궁수 (1,5)
            Unit enemyArcher = game.State.FindUnit(p2[1]);
            Assert.Contains(enemyArcher, game.GetAttackTargets(archer));
            var attack = game.Attack(new AttackRequest(Team.Player1, archer, enemyArcher.Id));
            Assert.True(attack.Success);
            Assert.Equal(enemyArcher.Stats.MaxHp - game.State.FindUnit(archer).Stats.Attack, enemyArcher.Stats.CurrentHp);

            // 스킬: 낫 일자 베기, 시계 90도 회전
            int scythe = p1[3];
            Assert.Contains(new Position(3, 3), game.GetSkillTargets(scythe, ScythePiece.SlashId));
            IReadOnlyList<Position> preview = game.GetSkillArea(scythe, ScythePiece.SlashId, new Position(3, 3), AreaRotation.R90);
            var skill = game.UseSkill(new UseSkillRequest(Team.Player1, scythe, ScythePiece.SlashId, new Position(3, 3), AreaRotation.R90));
            Assert.True(skill.Success);
            Assert.Equal(preview, skill.Result.AffectedCells);
            var cost = PrototypeTestPreset.CreateRules().ActionCost;
            int slashCost = PrototypeTestPreset.CreateSkillTuning().Scythe.Slash.ApCost.Value;
            Assert.Equal(apStart - cost.MoveCostPerCell - cost.BasicAttackCost - slashCost, Ap(game, Team.Player1));

            // 턴 종료
            var end = game.EndTurn(new EndTurnRequest(Team.Player1));
            Assert.True(end.Success);
            Assert.Equal(Team.Player2, end.Result.NextTeam);
            Assert.Contains(end.Events, e => e is TurnStartedEvent started && started.Team == Team.Player2);
        }

        [Fact]
        public void Queries_DescribeWhatTheUnitCanDoNow()
        {
            var (game, p1, p2) = StartedGame();

            // 전사 (0,1): 위 (0,4) 까지((0,5) 는 적), 아래 (0,0), 오른쪽은 아군
            Assert.Equal(new[] { new Position(0, 0), new Position(0, 2), new Position(0, 3), new Position(0, 4) }.ToHashSet(),
                game.GetMoveDestinations(p1[0]).ToHashSet());
            // (2,1): 바로 위가 벽 (2,2), 양옆은 아군이라 아래로만
            Assert.Equal(new[] { new Position(2, 0) }, game.GetMoveDestinations(p1[2]));
            Assert.Empty(game.GetMoveDestinations(p2[0])); // 상대 턴의 유닛
            Assert.Empty(game.GetAttackTargets(p1[0]));    // 사거리 안에 적 없음

            List<SkillInfo> skills = game.GetSkills(p1[3]);
            Assert.Equal(new[] { ScythePiece.SlashId, ScythePiece.ShadowCloneId, ScythePiece.CloneSwapId }, skills.Select(s => s.Id));
            Assert.True(skills.Single(s => s.Id == ScythePiece.CloneSwapId).IsExtra);
            Assert.True(skills.Single(s => s.Id == ScythePiece.SlashId).CanRotate);
            Assert.Equal(SkillFailReason.None, skills.Single(s => s.Id == ScythePiece.SlashId).Usable);
            Assert.Empty(game.GetSkillTargets(p1[3], ScythePiece.CloneSwapId)); // 분신이 없어 지정할 칸 없음
        }

        [Fact]
        public void SkillFailReason_MatchesUseSkill()
        {
            var (game, p1, _) = StartedGame();
            int scythe = p1[3];

            // 지정 가능한 칸은 사용 가능, 회전과 무관하게 명령과 같은 결과
            Position target = game.GetSkillTargets(scythe, ScythePiece.SlashId)[0];
            Assert.Equal(SkillFailReason.None, game.GetSkillFailReason(scythe, ScythePiece.SlashId, new[] { target }, AreaRotation.R90));
            Assert.Equal(SkillFailReason.InvalidTarget, game.GetSkillFailReason(scythe, ScythePiece.SlashId, new[] { new Position(6, 6) }));
            Assert.Equal(SkillFailReason.UnknownUnit, game.GetSkillFailReason(-1, ScythePiece.SlashId, new[] { target }));
            Assert.Equal(SkillFailReason.InvalidRequest, game.GetSkillFailReason(scythe, ScythePiece.SlashId, new Position[0]));
            Assert.True(game.UseSkill(new UseSkillRequest(Team.Player1, scythe, ScythePiece.SlashId, target, AreaRotation.R90)).Success);
        }

        [Fact]
        public void SkillLandingCells_AreEmpty_ForSkillsThatMoveToTheChosenCellItself()
        {
            var (game, p1, _) = StartedGame();
            int warrior = p1[0];

            // 돌진의 도착 칸은 지정 대상 자체라 착지 칸이 아니다
            Assert.NotEmpty(game.GetSkillTargets(warrior, WarriorPiece.DashId));
            Assert.Empty(game.GetSkillLandingCells(warrior, WarriorPiece.DashId));
            Assert.Empty(game.GetSkillLandingCells(-1, WarriorPiece.DashId));
        }

        [Fact]
        public void BasicAttackFailReason_MatchesAttackCommand()
        {
            var (game, p1, p2) = StartedGame();
            int archer = p1[1];

            Assert.Equal(AttackFailReason.None, game.GetBasicAttackFailReason(archer));
            Assert.Equal(AttackFailReason.NotYourTurn, game.GetBasicAttackFailReason(p2[1]));
            Assert.Equal(AttackFailReason.UnknownUnit, game.GetBasicAttackFailReason(-1));

            // 한 번 치면 대상과 상관없이 이번 턴에는 다시 칠 수 없다
            Assert.True(game.Move(new MoveRequest(Team.Player1, archer, new Position(1, 2))).Success);
            Assert.True(game.Attack(new AttackRequest(Team.Player1, archer, p2[1])).Success);
            Assert.Equal(AttackFailReason.AlreadyUsedThisTurn, game.GetBasicAttackFailReason(archer));

            // AP 가 없으면 대상과 상관없이 칠 수 없다
            ApPool ap = game.State.GetPlayer(Team.Player1).Ap;
            Assert.True(ap.TrySpend(ap.Current));
            Assert.Equal(AttackFailReason.NotEnoughAp, game.GetBasicAttackFailReason(p1[0]));
        }

        [Fact]
        public void AttackObstacleFailReason_MatchesAttackObstacleCommand()
        {
            var (game, p1, _) = StartedGame();
            int warrior = p1[0];
            Unit owner = game.State.FindUnit(warrior);
            var near = new Position(0, 2);
            var far = new Position(2, 3);
            foreach (Position cell in new[] { near, far })
                CellEffectSystem.Place(game.State, cell, new Obstacle(new FieldZone(SeamstressPiece.ObstacleId, owner, 99, game.State.TurnNumber), 4));
            Assert.DoesNotContain(far, game.GetAttackReach(warrior));

            Assert.Equal(AttackFailReason.OutOfRange, game.GetAttackObstacleFailReason(warrior, far));
            Assert.Equal(AttackFailReason.InvalidTarget, game.GetAttackObstacleFailReason(warrior, new Position(0, 0))); // 장애물 없음
            Assert.Equal(AttackFailReason.UnknownUnit, game.GetAttackObstacleFailReason(-1, near));

            Assert.Equal(AttackFailReason.None, game.GetAttackObstacleFailReason(warrior, near));
            Assert.Equal(new[] { near }, game.GetAttackableObstacles(warrior));
            Assert.True(game.AttackObstacle(new AttackObstacleRequest(Team.Player1, warrior, near)).Success);
            Assert.Equal(AttackFailReason.AlreadyUsedThisTurn, game.GetAttackObstacleFailReason(warrior, far));
        }

        [Fact]
        public void AttackReach_CoversTargets()
        {
            var (game, p1, _) = StartedGame();

            // 궁수 (1,1): 대상 유무와 상관없이 사거리 칸을 돌려주고, 공격 가능한 적은 모두 그 안에 있다
            List<Position> reach = game.GetAttackReach(p1[1]);
            Assert.Contains(new Position(1, 2), reach);
            Assert.All(game.GetAttackTargets(p1[1]), target => Assert.Contains(target.Position.Value, reach));
            Assert.Empty(game.GetAttackReach(-1));
        }

        [Fact]
        public void MovePreview_MatchesMoveCommand()
        {
            var (game, p1, p2) = StartedGame();
            int before = Ap(game, Team.Player1);

            // 전사 (0,1) → (0,2): 한 칸, 이동 가능
            MovePreview preview = game.GetMovePreview(p1[0], new Position(0, 2));
            Assert.Equal(MoveFailReason.None, preview.FailReason);
            Assert.Equal(new[] { new Position(0, 2) }, preview.Path);

            // (2,1) 에서 벽 (2,2) 너머: 경로는 보여주되 막혔다고 알린다
            MovePreview blocked = game.GetMovePreview(p1[2], new Position(2, 3));
            Assert.Equal(MoveFailReason.PathBlocked, blocked.FailReason);
            Assert.Equal(2, blocked.Path.Count);

            Assert.Equal(MoveFailReason.NotStraightLine, game.GetMovePreview(p1[0], new Position(1, 2)).FailReason);
            Assert.Equal(MoveFailReason.NotYourTurn, game.GetMovePreview(p2[0], new Position(0, 4)).FailReason);
            Assert.Equal(MoveFailReason.UnknownUnit, game.GetMovePreview(-1, new Position(0, 2)).FailReason);

            // 미리본 비용만큼 차감된다
            Assert.True(game.Move(new MoveRequest(Team.Player1, p1[0], new Position(0, 2))).Success);
            Assert.Equal(before - preview.Cost, Ap(game, Team.Player1));
            Assert.True(preview.Cost > 0);
        }
    }
}
