using System;
using System.Linq;
using MiniChess.Core.Combat;
using MiniChess.Core.Data;
using MiniChess.Core.State;

namespace MiniChess.Core.Turns
{
    /// <summary>
    /// 매 턴 종료에 양 팀의 보드 위 유닛(소환물 포함)과 장애물에게 같은 라운드의 피로도 피해를 준다.
    /// 피해량은 따로 저장하지 않고 전체 턴 번호로 계산하므로, 경기 복사(Fork)와 스냅샷 복원에 추가할 값이 없다.
    /// </summary>
    public static class FatigueSystem
    {
        /// <summary>전체 턴의 라운드(TurnSystem.RoundOf)가 StartRound 부터 InitialDamage, 이후 라운드마다 DamageIncreasePerRound 씩 늘어난다. 시작 전이나 비활성이면 0.</summary>
        public static int GetDamage(FatigueRuleData rule, int turnNumber)
        {
            if (rule == null || rule.StartRound <= 0 || turnNumber <= 0)
                return 0;

            int round = TurnSystem.RoundOf(turnNumber);
            if (round < rule.StartRound)
                return 0;

            long damage = rule.InitialDamage + (long)(round - rule.StartRound) * rule.DamageIncreasePerRound;
            return (int)Math.Min(int.MaxValue, Math.Max(0L, damage));
        }

        internal static void OnTurnEnd(GameState state)
        {
            int damage = GetDamage(state.Rules.Fatigue, state.TurnNumber);
            if (damage <= 0 || state.IsGameOver)
                return;

            // 죽음/소환물 정리로 대상 목록이 바뀌어도 이번 피해 대상은 고정한다.
            DamageRequest[] requests = state.AllUnits().Where(unit => unit.IsOnBoard)
                .Select(unit => new DamageRequest(null, unit, damage, DamageType.Fatigue)).ToArray();
            DamageSystem.ApplyBatch(state, requests);

            ObstacleDamage.ApplyInCells(state, null, ObstacleDamage.AllPositions(state), damage, DamageType.Fatigue);
        }
    }
}
