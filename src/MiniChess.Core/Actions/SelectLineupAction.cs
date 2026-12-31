using System;
using System.Collections.Generic;
using System.Linq;
using MiniChess.Core.Common;
using MiniChess.Core.Data;
using MiniChess.Core.Events;
using MiniChess.Core.State;
using MiniChess.Core.Turns;

namespace MiniChess.Core.Actions
{
    /// <summary>
    /// 한 팀의 편성(캐릭터와 스펠)을 확정하는 명령(팀 순서 없음, 다시 고를 수 없음, 팀 안에서 같은 캐릭터 불가).
    /// 두 팀이 모두 확정하면 서로에게 공개되고(GameProjection) 배치(Setup) 단계로 넘어간다.
    /// </summary>
    internal class SelectLineupAction
    {
        public Team Team { get; }
        public IReadOnlyList<string> CharacterIds { get; }

        /// <summary>고른 스펠. null 이면 스펠 없이 시작한다.</summary>
        public string SpellId { get; }

        public SelectLineupAction(Team team, IReadOnlyList<string> characterIds, string spellId = null)
        {
            Team = team;
            CharacterIds = characterIds ?? throw new ArgumentNullException(nameof(characterIds));
            SpellId = spellId;
        }

        public LineupFailReason Validate(GameState state)
        {
            if (state.Phase != GamePhase.Lineup) return LineupFailReason.NotLineupPhase;
            if (state.GetPlayer(Team).HasLineup) return LineupFailReason.AlreadySelected;
            if (CharacterIds.Count != state.Rules.Match.UnitsPerTeam) return LineupFailReason.WrongUnitCount;

            foreach (string characterId in CharacterIds)
            {
                CharacterDefinition character = state.Characters.Find(characterId);
                if (character == null) return LineupFailReason.UnknownCharacter;
                if (character.GetMissingFields().Count > 0) return LineupFailReason.CharacterNotConfigured;
            }

            if (CharacterIds.Distinct().Count() != CharacterIds.Count)
                return LineupFailReason.DuplicateCharacter;

            if (SpellId != null && state.Spells.Find(SpellId) == null)
                return LineupFailReason.UnknownSpell;

            return LineupFailReason.None;
        }

        /// <summary>편성을 기록하고, 상대도 확정했으면 배치 단계로 넘어간다.</summary>
        public SelectLineupResult Execute(GameState state)
        {
            LineupFailReason reason = Validate(state);
            if (reason != LineupFailReason.None)
                throw new InvalidOperationException($"편성 불가({Team}): {reason}");

            int eventStart = state.Events.Count;

            state.GetPlayer(Team).SetLineup(CharacterIds);
            state.GetPlayer(Team).SpellId = SpellId;
            state.Events.Record(new LineupSelectedEvent(Team, CharacterIds.ToList(), SpellId));

            bool revealed = state.GetPlayer(TurnSystem.GetOpponent(Team)).HasLineup;
            if (revealed)
                state.Phase = GamePhase.Setup;

            return new SelectLineupResult(Team, revealed, state.Events.Since(eventStart));
        }
    }

    public class SelectLineupResult
    {
        public Team Team { get; }

        /// <summary>이 편성으로 두 팀 편성이 끝나 서로에게 공개되고 배치 단계가 시작되었는지.</summary>
        public bool Revealed { get; }

        public IReadOnlyList<GameEvent> Events { get; }

        public SelectLineupResult(Team team, bool revealed, IReadOnlyList<GameEvent> events)
        {
            Team = team;
            Revealed = revealed;
            Events = events;
        }
    }
}
