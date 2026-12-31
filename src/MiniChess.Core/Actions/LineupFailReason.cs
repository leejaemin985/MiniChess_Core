namespace MiniChess.Core.Actions
{
    public enum LineupFailReason
    {
        None,
        NotLineupPhase,

        /// <summary>이 팀은 이미 편성을 확정했다(다시 고를 수 없다).</summary>
        AlreadySelected,

        /// <summary>캐릭터 수가 규칙의 팀당 유닛 수와 다르다.</summary>
        WrongUnitCount,

        /// <summary>경기 캐릭터 목록에 없는 Id.</summary>
        UnknownCharacter,

        /// <summary>캐릭터의 필수 수치가 비어 있다.</summary>
        CharacterNotConfigured,

        /// <summary>한 팀에 같은 캐릭터를 둘 이상 넣었다.</summary>
        DuplicateCharacter,

        /// <summary>경기 스펠 목록에 없는 Id.</summary>
        UnknownSpell,

        /// <summary>요청 형식이 잘못됨(요청 없음, 존재하지 않는 팀 등).</summary>
        InvalidRequest,
    }
}
