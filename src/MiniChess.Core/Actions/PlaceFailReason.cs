namespace MiniChess.Core.Actions
{
    public enum PlaceFailReason
    {
        None,
        NotSetupPhase,

        /// <summary>이 팀은 이미 배치했다(다시 배치 불가).</summary>
        AlreadyPlaced,

        /// <summary>편성한 캐릭터를 한 번씩 모두 놓은 배치가 아니다(빠뜨렸거나, 겹쳤거나, 편성에 없는 캐릭터).</summary>
        LineupMismatch,

        /// <summary>자기 팀 시작 위치가 아닌 칸.</summary>
        NotSpawnCell,

        /// <summary>같은 칸에 둘 이상 배치했다.</summary>
        DuplicatePosition,

        /// <summary>요청 형식이 잘못됨(요청 없음, 존재하지 않는 팀 등).</summary>
        InvalidRequest,
    }
}
