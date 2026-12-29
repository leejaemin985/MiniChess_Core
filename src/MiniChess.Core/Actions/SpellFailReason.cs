namespace MiniChess.Core.Actions
{
    public enum SpellFailReason
    {
        None,
        NotBattlePhase,
        NotYourTurn,

        /// <summary>이 팀이 고른 스펠이 없음.</summary>
        NoSpell,

        /// <summary>아직 스펠을 쓸 수 있는 라운드가 아님.</summary>
        SpellLocked,

        /// <summary>쿨타임이 끝나지 않음.</summary>
        SpellOnCooldown,

        NotEnoughAp,

        /// <summary>지정할 수 없는 칸이거나 지정 수가 다름. 아군 전원 스펠이면 적용할 아군이 없음.</summary>
        InvalidTarget,

        /// <summary>요청 형식이 잘못됨(요청 없음, 존재하지 않는 팀 등).</summary>
        InvalidRequest,
    }
}
