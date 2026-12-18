using System;
using System.Collections.Generic;
using System.Linq;
using MiniChess.Core.Capture;
using MiniChess.Core.Combat;
using MiniChess.Core.Common;
using MiniChess.Core.Data;
using MiniChess.Core.Effects;
using MiniChess.Core.Effects.Scheduled;
using MiniChess.Core.Events;
using MiniChess.Core.State;
using MiniChess.Core.Statuses;
using MiniChess.Core.Tokens;

namespace MiniChess.Core.Turns
{
    /// <summary>
    /// Battle 단계의 턴 진행(시작/종료/교대)을 담당한다.
    /// 각 TurnStep 을 순서대로 처리하며, 단계마다 상태효과 → 칸 효과 → 예약 포격 순으로 훅을 실행한다.
    /// 처리 중 경기가 끝나면 남은 단계와 다음 턴 시작을 진행하지 않는다.
    /// 최대 턴(MatchRuleData.MaxTurns)이 끝나면 다음 턴 대신 판정으로 경기를 끝낸다.
    /// </summary>
    public static class TurnSystem
    {
        private static readonly TurnStep[] StartSteps =
        {
            TurnStep.StartPositiveEffects,
            TurnStep.StartRestrictionCheck,
            TurnStep.StartScheduledEffects,
        };

        private static readonly TurnStep[] EndSteps =
        {
            TurnStep.EndHeal,
            TurnStep.EndDamageOverTime,
            TurnStep.EndAreaEffects,
        };

        /// <summary>
        /// 전체 턴 번호의 라운드(1부터). 한 라운드는 양 팀이 한 턴씩 진행한 묶음이라 전체 턴 1·2 가 1 라운드다.
        /// 배치 단계(전체 턴 0)는 0.
        /// </summary>
        public static int RoundOf(int turnNumber)
        {
            return (turnNumber + 1) / 2;
        }

        /// <summary>Setup 단계를 끝내고 Battle 단계로 넘어가 선공 팀의 첫 턴을 시작한다.</summary>
        internal static void StartBattle(GameState state)
        {
            if (state.Phase != GamePhase.Setup)
                throw new InvalidOperationException($"Battle 은 Setup 단계에서만 시작할 수 있음. 현재: {state.Phase}");

            state.Phase = GamePhase.Battle;
            state.CurrentTeam = state.Rules.Match.FirstTeam;
            state.TurnNumber = 1;

            BeginTurn(state);
        }

        /// <summary>현재 팀의 턴을 끝내고(종료 단계 처리) 상대 팀의 턴을 시작한다.</summary>
        internal static void EndTurn(GameState state)
        {
            if (state.Phase != GamePhase.Battle)
                throw new InvalidOperationException($"턴 종료는 Battle 단계에서만 가능. 현재: {state.Phase}");

            Team endingTeam = state.CurrentTeam;

            TokenSystem.OnTurnEnd(state);

            foreach (TurnStep step in EndSteps)
            {
                RunHooks(state, step, endingTeam);
                if (state.IsGameOver)
                    return;
            }

            // 피로도는 회복/DoT/장판 뒤, 봉인 등 상태의 지속시간이 끝나기 전에 처리한다.
            FatigueSystem.OnTurnEnd(state);
            if (state.IsGameOver)
                return;

            RunHooks(state, TurnStep.EndDurationTick, endingTeam);
            if (state.IsGameOver)
                return;

            state.Events.Record(new TurnEndedEvent(endingTeam, state.TurnNumber));

            int maxTurns = state.Rules.Match.MaxTurns;
            if (maxTurns > 0 && state.TurnNumber >= maxTurns)
            {
                DeathSystem.EndGame(state, JudgeAtTurnLimit(state), GameEndReason.TurnLimit);
                return;
            }

            state.CurrentTeam = GetOpponent(endingTeam);
            state.TurnNumber++;

            BeginTurn(state);
        }

        public static Team GetOpponent(Team team)
        {
            return team == Team.Player1 ? Team.Player2 : Team.Player1;
        }

        /// <summary>
        /// 현재 팀의 턴 시작 처리.
        /// AP 회복(각 팀 첫 턴은 회복 없이 게임 시작 때 받은 AP 그대로) → 유닛 턴 상태 초기화 → 시작 단계 훅 → 토큰 생성 → 점령 판정.
        /// </summary>
        private static void BeginTurn(GameState state)
        {
            PlayerState player = state.CurrentPlayer;

            state.Events.Record(new TurnStartedEvent(state.CurrentTeam, state.TurnNumber));

            if (player.TurnsStarted > 0)
                RecoverAp(player.Ap, state.Rules.Ap);

            player.TurnsStarted++;

            foreach (Unit unit in player.Units)
                unit.ResetTurnState();

            foreach (TurnStep step in StartSteps)
            {
                RunHooks(state, step, state.CurrentTeam);
                if (state.IsGameOver)
                    return;
            }

            // 시작 효과(예약 포격 등)로 비워진 칸도 후보가 되도록 시작 단계 뒤에 만든다.
            TokenSystem.OnTurnStart(state);

            // TurnStep.StartCapture: 시작 효과(예약 포격 등)로 점령 칸의 유닛이 사라졌을 수 있어 마지막에 판정한다.
            CaptureSystem.OnTurnStart(state, state.CurrentTeam);
        }

        /// <summary>최대 턴 판정: 살아 있는 유닛 수 → 남은 체력 합. 소환물과 보호막은 제외. 모두 같으면 무승부(null).</summary>
        private static Team? JudgeAtTurnLimit(GameState state)
        {
            List<Unit> p1 = state.GetPlayer(Team.Player1).AliveUnits.Where(unit => !unit.IsSummon).ToList();
            List<Unit> p2 = state.GetPlayer(Team.Player2).AliveUnits.Where(unit => !unit.IsSummon).ToList();

            int compare = p1.Count.CompareTo(p2.Count);
            if (compare == 0)
                compare = p1.Sum(unit => unit.Stats.CurrentHp).CompareTo(p2.Sum(unit => unit.Stats.CurrentHp));

            if (compare == 0)
                return null;
            return compare > 0 ? Team.Player1 : Team.Player2;
        }

        private static void RunHooks(GameState state, TurnStep step, Team activeTeam)
        {
            var context = new TurnContext(state, step, activeTeam);

            StatusSystem.RunStep(context);
            if (state.IsGameOver)
                return;

            CellEffectSystem.RunStep(context);
            if (state.IsGameOver)
                return;

            ScheduledStrikeSystem.RunStep(context);
        }

        private static void RecoverAp(ApPool ap, ApRuleData rule)
        {
            if (!rule.CarryOver)
                ap.Clear();

            ap.Recover(rule.TurnRecoveryAp);
        }
    }
}
