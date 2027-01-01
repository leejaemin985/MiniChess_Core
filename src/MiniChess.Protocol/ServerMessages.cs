using System.Collections.Generic;
using MiniChess.Core.Common;
using MiniChess.Core.Snapshots;
using Newtonsoft.Json.Linq;

namespace MiniChess.Protocol
{
    /// <summary>서버 → 클라이언트 메시지.</summary>
    public abstract class ServerMessage
    {
    }

    /// <summary>
    /// 대기방 상태. 방에 들어갔을 때(만들기, 입장, 복귀, 경기 다시 들어가기)와 방이 바뀔 때마다(사람이 들어오고 나감, 준비, 경기가 끝남) 방에 있는 사람 모두에게 온다.
    /// 경기가 배정되면 로비 연결이 닫히고, 경기가 끝나면 RoomToken 으로 이 방에 돌아온다(JoinMatchMessage.Mode 가 ReturnToRoom).
    /// 방은 사람이 모두 나가면 사라진다.
    /// </summary>
    public class RoomStateMessage : ServerMessage
    {
        /// <summary>방 Id(RoomIds 형식). 친구에게 알려 주면 그 Id 로 들어온다(JoinRoom).</summary>
        public string RoomId { get; set; }

        /// <summary>이 방의 내 자리 토큰. 경기가 끝난 뒤 돌아올 때 쓴다. 받는 사람마다 다르고, 남에게 보이지 않게 다룬다(로그에 남기지 않는다).</summary>
        public string RoomToken { get; set; }

        /// <summary>들어온 차례대로의 자리. 첫 자리가 경기의 Player1 이다.</summary>
        public List<RoomMember> Members { get; set; }

        /// <summary>Members 에서 내 자리.</summary>
        public int YourIndex { get; set; }

        /// <summary>
        /// 서버 자리 대기 순번(1 이 다음 차례). 두 사람이 준비했지만 서버의 경기 수가 다 차 시작하지 못하면 준비를 마친 순서대로 기다리고,
        /// 다른 경기가 끝나 자리가 나면 서버가 맨 앞 방의 경기를 배정한다. 순번이 바뀔 때마다 방 상태가 다시 온다. 준비를 풀면 대기열에서 빠진다.
        /// 기다리는 중이 아니면 0.
        /// </summary>
        public int SessionQueuePosition { get; set; }
    }

    /// <summary>대기방의 자리 하나.</summary>
    public class RoomMember
    {
        public string Nickname { get; set; }
        public string PlayerId { get; set; }

        /// <summary>준비했다. 두 사람이 모두 준비하면 경기가 배정된다.</summary>
        public bool Ready { get; set; }

        /// <summary>방에 있다. 경기가 끝나고 아직 돌아오지 않았으면 false 이고, 서버가 정한 시간 안에 돌아오지 않으면 자리에서 빠진다.</summary>
        public bool InRoom { get; set; }
    }

    /// <summary>
    /// 방 목록(HTTP GET ProtocolInfo.RoomsPath 의 답). 봉투 없는 JSON 이다(ProtocolJson.Encode, DecodeRoomList).
    /// 로그인 없이 누구나 보므로 방 Id, 인원, 상태만 싣고 닉네임은 싣지 않는다. 순서와 개수 상한은 서버가 정한다.
    /// </summary>
    public class RoomListResponse
    {
        public List<RoomSummary> Rooms { get; set; }
    }

    /// <summary>방 목록의 방 하나.</summary>
    public class RoomSummary
    {
        /// <summary>방 Id(RoomIds 형식). 이 Id 로 방 입장(MatchMode.JoinRoom)을 보낸다.</summary>
        public string RoomId { get; set; }

        /// <summary>자리에 있는 사람 수(경기 뒤 돌아오기를 기다리는 자리 포함).</summary>
        public int MemberCount { get; set; }

        /// <summary>방의 자리 수.</summary>
        public int Capacity { get; set; }

        /// <summary>경기 중이다.</summary>
        public bool Playing { get; set; }

        /// <summary>지금 들어갈 수 있다(서버의 입장 조건). false 면 방 입장이 거절된다(RoomFull). 목록을 받은 뒤에 바뀔 수 있다.</summary>
        public bool CanEnter { get; set; }
    }

    /// <summary>
    /// 방의 두 사람이 모두 준비해 경기가 배정되었다. 로비 연결의 마지막 메시지이고, 서버는 이어서 로비 연결을 닫는다(방의 자리는 남는다).
    /// 클라이언트는 인게임 연결(ProtocolInfo.GamePath)을 새로 열어 이 세션 Id 와 토큰으로 EnterGameMessage 를 보낸다.
    /// 두 사람이 모두 들어오면 MatchStartedMessage 가 온다. 서버가 정한 시간 안에 둘 다 들어오지 않으면 경기가 취소된다.
    /// 경기가 끝나거나 취소되면 방 토큰으로 방에 돌아온다.
    /// 경기 다시 들어가기(MatchMode.Rejoin)의 답이면 진행 중인 경기의 지금 좌석 토큰이다. 들어가면 그때의 상태로 MatchStartedMessage 가 온다.
    /// </summary>
    public class GameAssignedMessage : ServerMessage
    {
        /// <summary>들어갈 세션의 Id.</summary>
        public string SessionId { get; set; }

        /// <summary>내 좌석 토큰. 이 토큰을 가진 쪽이 그 좌석(팀)의 주인이다. 남에게 보이지 않게 다룬다(로그에 남기지 않는다).</summary>
        public string SessionToken { get; set; }
    }

    /// <summary>
    /// 두 사람이 모두 인게임 연결로 들어와 경기가 시작되었다(편성 단계). 클라이언트는 받은 팀과 스냅샷으로 화면을 만든다(OnlineMatch.Restore).
    /// 재접속(EnterGameMessage 를 같은 토큰으로 다시 보냄)하면 그때의 상태로 다시 온다. 그 연결의 요청 번호는 1부터 다시 센다.
    /// 재접속했을 때 상대도 끊겨 있으면 이어서 OpponentConnectionMessage 가 온다.
    /// </summary>
    public class MatchStartedMessage : ServerMessage
    {
        public Team YourTeam { get; set; }

        /// <summary>이 경기가 쓰는 콘텐츠(켜진 캐릭터와 스펠). 경기 중에 서버의 게시가 바뀌어도 그대로다. 이것으로 OnlineMatch.CreateConfig 를 만든다.</summary>
        public ContentRelease Content { get; set; }

        /// <summary>받는 팀 시점으로 거른 경기 상태.</summary>
        public GameSnapshot Snapshot { get; set; }

        /// <summary>지금 단계(편성, 배치)의 남은 시간(밀리초). 다 되면 서버가 아직 확정하지 않은 팀의 것을 무작위로 정한다. 제한이 없으면 null.</summary>
        public int? TurnTimeLeftMs { get; set; }

        /// <summary>두 팀의 플레이어(닉네임, PlayerId). 팀마다 하나다.</summary>
        public List<MatchPlayer> Players { get; set; }
    }

    /// <summary>경기의 플레이어 한 명(그 계정의 닉네임과 PlayerId). 닉네임은 겹칠 수 있고, PlayerId 로 구분한다(PlayerIds).</summary>
    public class MatchPlayer
    {
        public Team Team { get; set; }
        public string Nickname { get; set; }
        public string PlayerId { get; set; }
    }

    /// <summary>
    /// 명령 하나의 처리 결과. 보낸 쪽에게만 간다. 명령(요청 번호가 있는 메시지)에 대한 답은 언제나 이 메시지다.
    /// 성공이면 이 메시지보다 먼저 StateUpdateMessage 로 바뀐 상태가 와 있다.
    /// </summary>
    public class CommandResultMessage : ServerMessage
    {
        public int RequestId { get; set; }
        public bool Success { get; set; }

        /// <summary>실패 사유(Requests.RequestFailures 의 값). 성공이면 null.</summary>
        public string Reason { get; set; }
    }

    /// <summary>
    /// 경기 상태가 바뀌었다(명령 성공, 턴/배치 시간 초과, 연결 끊김이나 서버 오류로 인한 종료). 양쪽 모두에게 각자의 시점으로 걸러서 보낸다.
    /// 상태는 보통 이 연결로 마지막에 받은 스냅샷(경기 시작 또는 앞 상태 갱신)에서 바뀐 부분(Changes)으로 오고, 재동기화 요청의 답이면 전체(Snapshot)로 온다.
    /// 클라이언트는 그 상태로 경기를 다시 만들고(SnapshotReceiver), Events 로 연출(행동 아이콘 등)을 한다.
    /// </summary>
    public class StateUpdateMessage : ServerMessage
    {
        /// <summary>이번 변화로 생긴 일(받는 팀 시점으로 걸러진 것). 일어난 순서다.</summary>
        public List<EventEnvelope> Events { get; set; }

        /// <summary>변화가 끝난 뒤의 경기 상태 전체(받는 팀 시점으로 걸러진 것). 차이(Changes)로 보낼 때는 null.</summary>
        public GameSnapshot Snapshot { get; set; }

        /// <summary>앞 상태에서 바뀐 부분(SnapshotChanges 형식). 전체(Snapshot)를 보낼 때는 null.</summary>
        public JObject Changes { get; set; }

        /// <summary>Changes 를 적용한 상태의 해시(SnapshotChanges.Hash). 다르면 클라이언트가 ResyncMessage 로 전체를 다시 받는다.</summary>
        public string SnapshotHash { get; set; }

        /// <summary>
        /// 현재 턴(전투 전이면 편성이나 배치 단계)의 남은 시간(밀리초). 다 되면 서버가 그 팀의 턴을 끝낸다(전투 전이면 아직 확정하지 않은 팀의 편성이나 배치를 무작위로 정한다).
        /// 제한이 없으면(경기 종료) null.
        /// </summary>
        public int? TurnTimeLeftMs { get; set; }
    }

    /// <summary>
    /// 경기 중 상대의 연결 상태가 바뀌었다. 상대가 끊기면 Connected 가 false 이고 재접속을 기다리는 남은 시간이 온다.
    /// 그 안에 돌아오면 Connected 가 true 로 다시 오고, 돌아오지 않으면 연결 끊김으로 경기가 끝난다(GameEndReason.Disconnect).
    /// 끊긴 동안에도 턴 시간은 흐른다.
    /// </summary>
    public class OpponentConnectionMessage : ServerMessage
    {
        public bool Connected { get; set; }

        /// <summary>상대가 끊겼을 때 재접속을 기다리는 남은 시간(밀리초). 연결되어 있으면 null.</summary>
        public int? ReconnectTimeLeftMs { get; set; }
    }

    /// <summary>이벤트 한 건. Payload 는 Type 이름의 이벤트 클래스(EventTypes.Find)로 읽는다.</summary>
    public class EventEnvelope
    {
        /// <summary>이벤트 클래스 이름(예: "UnitMovedEvent").</summary>
        public string Type { get; set; }

        /// <summary>이벤트 본문. 직렬화 쪽이 Type 에 맞는 클래스로 쓰고 읽는다.</summary>
        public object Payload { get; set; }
    }

    /// <summary>PingMessage 에 대한 답.</summary>
    public class PongMessage : ServerMessage
    {
    }

    /// <summary>
    /// 연결 오류 알림(요청과 상관없는 접속, 짝짓기, 입장, 세션 수명의 알림). 코드만 싣고, 화면 문구는 클라이언트가 코드로 정한다.
    /// 요청(명령)에 대한 답은 이것이 아니라 CommandResultMessage 다. 코드마다 그 뒤 서버가 연결을 닫는지는 ConnectionErrors.ClosesConnection.
    /// </summary>
    public class ErrorMessage : ServerMessage
    {
        /// <summary>오류 종류(Connection.ConnectionErrors 의 값).</summary>
        public string Code { get; set; }
    }
}
