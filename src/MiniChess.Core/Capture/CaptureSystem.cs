using MiniChess.Core.Common;
using MiniChess.Core.Data;
using MiniChess.Core.Events;
using MiniChess.Core.State;

namespace MiniChess.Core.Capture
{
    /// <summary>
    /// 점령 판정.
    ///   - 자기 턴 시작(시작 단계의 마지막)에 자기 유닛(소환물과 봉인된 유닛 제외)이 점령 칸에 서 있으면 진행도 +1.
    ///   - 점령 칸에서 그 팀의 유닛이 사라지는 순간 그 팀의 진행도는 0 으로 돌아간다(연속으로 올라가 있어야 함).
    ///   - 진행도는 팀별로 따로 센다. Required 에 도달하면 점령 완료.
    ///   - 점령 완료 시 보상 풀에서 하나를 무작위로 지급하고, 점령 칸은 소멸한다(이 경기에서 더 이상 점령 없음).
    ///   - 점령 뒤에는 점령한 팀의 턴 시작마다 보상의 지속 효과(재생 보호막 등)를 처리한다.
    /// </summary>
    public static class CaptureSystem
    {
        /// <summary>자기 턴 시작 판정. TurnSystem 이 시작 단계를 모두 처리한 뒤 호출한다.</summary>
        internal static void OnTurnStart(GameState state, Team team)
        {
            CaptureState capture = state.Capture;
            if (!capture.IsActive)
            {
                if (capture.CapturedBy == team)
                    capture.Reward?.OnOwnerTurnStart(state, team);
                return;
            }

            if (!IsHeldBy(state, team))
            {
                ResetProgress(state, team);
                return;
            }

            int progress = capture.GetProgress(team) + 1;
            capture.SetProgress(team, progress);
            state.Events.Record(new CaptureProgressChangedEvent(team, progress, capture.Required));

            if (progress >= capture.Required)
                Complete(state, team);
        }

        /// <summary>
        /// 유닛 배치가 바뀐 뒤(이동, 사망) 호출한다. 점령 칸에 자기 유닛(소환물 제외)이 없는 팀의 진행도를 0 으로 돌린다.
        /// 봉인된 유닛은 칸에 있으므로 여기서는 초기화하지 않고, 그 팀의 다음 턴 시작 판정(OnTurnStart)에서 0 이 된다.
        /// </summary>
        internal static void OnOccupancyChanged(GameState state)
        {
            if (!state.Capture.IsActive)
                return;

            ResetIfNotOnTile(state, Team.Player1);
            ResetIfNotOnTile(state, Team.Player2);
        }

        private static void ResetIfNotOnTile(GameState state, Team team)
        {
            if (!IsOnTile(state, team))
                ResetProgress(state, team);
        }

        private static void ResetProgress(GameState state, Team team)
        {
            CaptureState capture = state.Capture;
            if (capture.GetProgress(team) == 0)
                return;

            capture.SetProgress(team, 0);
            state.Events.Record(new CaptureProgressChangedEvent(team, 0, capture.Required));
        }

        /// <summary>그 팀의 유닛(소환물 제외)이 점령 칸에 있는지. 소환물(분신)은 점령을 진행하거나 유지하지 못한다.</summary>
        private static bool IsOnTile(GameState state, Team team)
        {
            Unit occupant = state.Board.GetLivingUnit(state.Capture.Tile.Value);
            return occupant != null && !occupant.IsSummon && occupant.Team == team;
        }

        /// <summary>점령 칸의 유닛이 점령을 진행할 수 있는지. 봉인된 유닛(대상 지정 불가)은 점령하지 않은 것으로 본다.</summary>
        private static bool IsHeldBy(GameState state, Team team)
        {
            return IsOnTile(state, team) && state.Board.GetLivingUnit(state.Capture.Tile.Value).IsTargetable;
        }

        private static void Complete(GameState state, Team team)
        {
            CaptureState capture = state.Capture;
            capture.IsActive = false;
            capture.CapturedBy = team;
            capture.SetProgress(Team.Player1, 0);
            capture.SetProgress(Team.Player2, 0);
            state.Board.GetCell(capture.Tile.Value).IsCaptureTile = false;

            CaptureReward reward = PickReward(state);
            capture.Reward = reward;
            state.Events.Record(new CaptureCompletedEvent(team, reward?.Id));

            reward?.Grant(state, team);
        }

        private static CaptureReward PickReward(GameState state)
        {
            CaptureRuleData rule = state.Rules.Capture;
            if (rule?.RewardPool == null || rule.RewardPool.Count == 0)
                return null;

            return rule.RewardPool[state.Random.Next(rule.RewardPool.Count)];
        }
    }
}
