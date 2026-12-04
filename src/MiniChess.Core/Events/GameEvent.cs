namespace MiniChess.Core.Events
{
    /// <summary>
    /// 코어 상태 변화 한 건의 기록. 발생 순서대로 GameEventLog 에 쌓인다.
    /// 코어는 기록만 하며, 표현 계층은 이를 읽어 연출을 재생할 수 있다.
    /// 경기 전체 순번은 두지 않는다. 팀마다 숨기는 이벤트가 달라, 순번을 보내면 비는 번호로 숨긴 이벤트 수가 드러난다.
    /// </summary>
    public abstract class GameEvent
    {
    }
}
