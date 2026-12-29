using System;
using System.Collections.Generic;
using MiniChess.Core.Common;
using MiniChess.Core.Data;
using MiniChess.Core.Events;
using MiniChess.Core.Spells;
using MiniChess.Core.State;
using MiniChess.Core.Turns;

namespace MiniChess.Core.Actions
{
    /// <summary>
    /// 플레이어가 배치 때 고른 스펠을 쓰는 명령. 유닛이 쓰는 것이 아니라서 아군이 모두 행동 불가여도 쓸 수 있다.
    /// 처리 순서: 검사 → SpellCastEvent → AP 차감 → 사용 기록(쿨타임 시작) → 효과.
    /// </summary>
    internal class CastSpellAction
    {
        // 전체 턴 번호는 양 팀의 턴을 모두 세므로 자기 턴 하나가 2 만큼이다.
        private const int TurnsPerRound = 2;

        public Team Team { get; }
        public IReadOnlyList<Position> Targets { get; }

        public CastSpellAction(Team team, IReadOnlyList<Position> targets)
        {
            Team = team;
            Targets = targets ?? throw new ArgumentNullException(nameof(targets));
        }

        public SpellFailReason Validate(GameState state)
        {
            SpellFailReason reason = ValidateUsable(state, Team);
            if (reason != SpellFailReason.None) return reason;

            return FindSpell(state, Team).IsValid(state, Team, Targets) ? SpellFailReason.None : SpellFailReason.InvalidTarget;
        }

        /// <summary>지정과 무관하게 지금 스펠을 쓸 수 있는지(스펠 버튼 활성화 판단용). None 이어도 지정할 칸이 없을 수 있다.</summary>
        public static SpellFailReason ValidateUsable(GameState state, Team team)
        {
            if (state.Phase != GamePhase.Battle) return SpellFailReason.NotBattlePhase;
            if (team != state.CurrentTeam) return SpellFailReason.NotYourTurn;

            SpellDefinition spell = FindSpell(state, team);
            if (spell == null) return SpellFailReason.NoSpell;

            if (!state.Rules.HasUnlimitedActions(team))
            {
                if (TurnSystem.RoundOf(state.TurnNumber) < state.Rules.Spell.UnlockRound) return SpellFailReason.SpellLocked;
                if (GetCooldownLeft(state, team) > 0) return SpellFailReason.SpellOnCooldown;
            }

            if (!state.GetPlayer(team).Ap.CanSpend(state.Rules.GetSpellCost(team, spell))) return SpellFailReason.NotEnoughAp;

            return SpellFailReason.None;
        }

        /// <summary>팀이 고른 스펠. 고르지 않았으면 null.</summary>
        public static SpellDefinition FindSpell(GameState state, Team team)
        {
            return state.Spells.Find(state.GetPlayer(team).SpellId);
        }

        /// <summary>다시 쓸 수 있을 때까지 남은 자기 턴 수. 쓴 턴에 쿨타임 전체가 남고 자기 턴이 시작될 때마다 1 줄어든다. 쓸 수 있으면 0.</summary>
        public static int GetCooldownLeft(GameState state, Team team)
        {
            SpellRuleData rule = state.Rules.Spell;
            int? castTurn = state.GetPlayer(team).SpellCastTurn;
            if (rule == null || castTurn == null)
                return 0;

            return Math.Max(0, rule.CooldownTurns - (state.TurnNumber - castTurn.Value) / TurnsPerRound);
        }

        public SpellResult Execute(GameState state)
        {
            SpellFailReason reason = Validate(state);
            if (reason != SpellFailReason.None)
                throw new InvalidOperationException($"스펠 사용 불가({Team}): {reason}");

            SpellDefinition spell = FindSpell(state, Team);
            PlayerState player = state.GetPlayer(Team);
            int eventStart = state.Events.Count;

            state.Events.Record(new SpellCastEvent(Team, spell.Id, Targets));
            player.Ap.TrySpend(state.Rules.GetSpellCost(Team, spell));
            player.SpellCastTurn = state.TurnNumber;
            spell.Apply(new SpellContext(state, Team, Targets));

            return new SpellResult(Team, spell, Targets, state.Events.Since(eventStart));
        }
    }
}
