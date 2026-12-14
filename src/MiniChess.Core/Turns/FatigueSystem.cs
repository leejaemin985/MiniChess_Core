using System;
using System.Collections.Generic;
using System.Linq;
using MiniChess.Core.Combat;
using MiniChess.Core.Common;
using MiniChess.Core.Data;
using MiniChess.Core.Effects;
using MiniChess.Core.Effects.Zones;
using MiniChess.Core.Events;
using MiniChess.Core.Skills.Areas;
using MiniChess.Core.Snapshots;
using MiniChess.Core.State;

namespace MiniChess.Core.Turns
{
    /// <summary>
    /// 피로도와 안전지대.
    ///   - 안전지대: 피로도가 있는 라운드의 시작(선공 턴 시작)에 맵의 단계(MapData.SafeZoneStages)대로 판 가운데 기준 대칭인 구역 쌍을 새로 뽑는다.
    ///     그 라운드의 두 턴은 같은 구역을 쓴다. 숨긴 정보(덫, 포격 조준)가 구역 위치로 새지 않도록 지형만 보고 뽑는다.
    ///   - 피해: 턴 종료에 그 턴 팀의 보드 위 유닛(소환물 포함) 중 안전지대 밖에 있는 유닛과, 그 팀이 세운 장애물 중 안전지대 밖에 있는 것에 준다.
    /// 피해량은 따로 저장하지 않고 전체 턴 번호로 계산한다. 안전지대는 GameState.SafeZones 에 두고 복사와 스냅샷이 함께 옮긴다.
    /// </summary>
    public static class FatigueSystem
    {
        /// <summary>라운드 = (전체 턴 - 1) / 2 + 1. StartRound 부터 InitialDamage, 이후 라운드마다 DamageIncreasePerRound 씩 늘어난다. 시작 전이나 비활성이면 0.</summary>
        public static int GetDamage(FatigueRuleData rule, int turnNumber)
        {
            if (rule == null || rule.StartRound <= 0 || turnNumber <= 0)
                return 0;

            int round = (turnNumber - 1) / 2 + 1;
            if (round < rule.StartRound)
                return 0;

            long damage = rule.InitialDamage + (long)(round - rule.StartRound) * rule.DamageIncreasePerRound;
            return (int)Math.Min(int.MaxValue, Math.Max(0L, damage));
        }

        /// <summary>그 칸이 이번 라운드의 안전지대 안인지.</summary>
        public static bool IsSafe(GameState state, Position position)
        {
            return state.SafeZones.Any(zone => zone.Contains(position));
        }

        /// <summary>그 라운드에 쓰는 안전지대 단계. 피로도 전이거나 첫 단계 전이면 null.</summary>
        public static SafeZoneStageData StageFor(GameState state, int turnNumber)
        {
            FatigueRuleData rule = state.Rules.Fatigue;
            if (GetDamage(rule, turnNumber) <= 0)
                return null;

            int fatigueRound = (turnNumber - 1) / 2 + 1 - rule.StartRound + 1;
            return state.SafeZoneStages.LastOrDefault(stage => stage.FromFatigueRound <= fatigueRound);
        }

        /// <summary>턴 시작: 라운드의 첫 턴이고 피로도가 있는 라운드면 안전지대를 새로 뽑는다. 전에도 없고 지금도 없으면 아무것도 남기지 않는다.</summary>
        internal static void OnTurnStart(GameState state)
        {
            if (state.TurnNumber % 2 == 0 || GetDamage(state.Rules.Fatigue, state.TurnNumber) <= 0)
                return;

            SafeZoneStageData stage = StageFor(state, state.TurnNumber);
            List<SafeZone> zones = stage == null ? new List<SafeZone>() : CreateZones(state, stage);
            if (zones.Count == 0 && state.SafeZones.Count == 0)
                return;

            state.SafeZones = zones;
            state.Events.Record(new SafeZonesChangedEvent((state.TurnNumber - 1) / 2 + 1, zones.Select(SnapshotBuilder.SafeZone).ToList()));
        }

        internal static void OnTurnEnd(GameState state)
        {
            int damage = GetDamage(state.Rules.Fatigue, state.TurnNumber);
            if (damage <= 0 || state.IsGameOver)
                return;

            Team team = state.CurrentTeam;

            // 죽음/소환물 정리로 대상 목록이 바뀌어도 이번 피해 대상은 고정한다.
            DamageRequest[] requests = state.GetPlayer(team).Units
                .Where(unit => unit.IsOnBoard && !IsSafe(state, unit.Position.Value))
                .Select(unit => new DamageRequest(null, unit, damage, DamageType.Fatigue)).ToArray();
            DamageSystem.ApplyBatch(state, requests);

            List<Position> obstacles = state.Board.AllCells()
                .Where(cell => cell.GetEffect(CellEffectLayer.Obstacle) is Obstacle obstacle && obstacle.Zone.OwnerTeam == team && !IsSafe(state, cell.Position))
                .Select(cell => cell.Position)
                .ToList();
            ObstacleDamage.ApplyInCells(state, null, obstacles, damage, DamageType.Fatigue);
        }

        /// <summary>
        /// 대칭 구역 쌍을 뽑는다. 중심 후보는 벽이 아니고 대칭 칸도 벽이 아니며 자기 자신과 대칭이 아닌 칸이다(보드 칸 순서).
        /// 쌍마다 이미 고른 중심을 빼고 하나를 고르고, 짝은 대칭 칸에 180도 돌린 모양으로 둔다. 구역 범위끼리는 겹칠 수 있다.
        /// 후보가 모자라면 만들 수 있는 만큼만 만든다.
        /// </summary>
        private static List<SafeZone> CreateZones(GameState state, SafeZoneStageData stage)
        {
            var zones = new List<SafeZone>();
            if (stage.PairCount <= 0)
                return zones;

            Board board = state.Board;
            AreaShape shape = AreaShape.Parse(stage.Shape);
            List<Position> candidates = board.AllCells()
                .Where(cell => !cell.IsWall && Mirror(board, cell.Position) != cell.Position && !board.GetCell(Mirror(board, cell.Position)).IsWall)
                .Select(cell => cell.Position)
                .ToList();

            for (int i = 0; i < stage.PairCount; i++)
            {
                if (candidates.Count == 0)
                    break;

                Position center = candidates[state.Random.Next(candidates.Count)];
                Position twin = Mirror(board, center);
                candidates.Remove(center);
                candidates.Remove(twin);

                zones.Add(CreateZone(board, center, shape, AreaRotation.R0));
                zones.Add(CreateZone(board, twin, shape, AreaRotation.R180));
            }

            return zones;
        }

        private static SafeZone CreateZone(Board board, Position center, AreaShape shape, AreaRotation rotation)
        {
            IEnumerable<Position> cells = shape.GetOffsets(rotation)
                .Select(offset => new Position(center.X + offset.Dx, center.Y + offset.Dy))
                .Where(position => board.IsInBounds(position) && !board.GetCell(position).IsWall)
                .Distinct();
            return new SafeZone(center, cells);
        }

        /// <summary>판 가운데 기준 180도 대칭 칸.</summary>
        private static Position Mirror(Board board, Position position)
        {
            return new Position(board.Width - 1 - position.X, board.Height - 1 - position.Y);
        }
    }
}
