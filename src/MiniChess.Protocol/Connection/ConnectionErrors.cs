using System.Collections.Generic;
using System.Linq;
using System.Reflection;

namespace MiniChess.Protocol.Connection
{
    /// <summary>
    /// 연결 오류: 접속, 짝짓기, 입장, 세션 수명에 대한 알림. 요청과 상관없이 ErrorMessage.Code 로 보낸다.
    /// 명령 하나가 거절된 이유는 여기가 아니라 요청 실패(Requests.RequestFailures), 계정 HTTP API 의 실패는 Accounts.AccountErrors 다.
    /// 코드의 이름을 바꾸거나 다른 뜻으로 다시 쓰지 않는다. 더는 보내지 않는 코드는 프로토콜 버전을 올리면서 지운다(옛 클라이언트는 참가 검사에서 걸러진다).
    /// 화면 문구는 클라이언트가 코드로 정한다.
    /// </summary>
    public static class ConnectionErrors
    {
        // 호환

        /// <summary>클라이언트가 서버와 맞지 않는다(첫 메시지 종류, 프로토콜 버전, 경기 설정 지문, 모르는 참가 방식).</summary>
        public const string UpdateRequired = "UpdateRequired";

        // 수용 한도

        /// <summary>서버의 연결 수나 동시 경기 수가 다 찼다.</summary>
        public const string ServerFull = "ServerFull";

        /// <summary>같은 주소(IP)에서 연 연결 수가 다 찼다.</summary>
        public const string TooManyConnections = "TooManyConnections";

        // 운영

        /// <summary>서버 점검(종료) 중이다. 접속 거절, 대기 취소, 경기 무효나 취소 모두 이것이다.</summary>
        public const string Maintenance = "Maintenance";

        // 로그인

        /// <summary>
        /// 로그인이 필요하다: 참가 메시지의 접속 토큰(JoinMatchMessage.AccessToken)이 없거나 맞지 않거나 만료됐다.
        /// 로그인한 수단으로 다시 로그인해 새 토큰으로 다시 참가한다. 계정 HTTP API 도 같은 코드를 쓴다(Accounts.AccountErrors.LoginRequired).
        /// </summary>
        public const string LoginRequired = "LoginRequired";

        /// <summary>
        /// 같은 계정이 다른 곳에서 로그인해 이 접속 토큰이 무효가 되었다(한 계정은 한 곳에서만 로그인한다. 나중 로그인이 이긴다).
        /// 무효가 된 토큰으로 참가하면 거절하고, 대기방이나 경기에 있는 동안 다른 곳에서 로그인하면 서버가 이 코드를 보내고 연결을 닫는다
        /// (경기는 새 로그인이 이어받으므로 재접속하지도 방으로 돌아가지도 않는다).
        /// 클라이언트는 자동으로 다시 로그인하지 않는다(두 곳이 서로를 계속 밀어낸다). 계정 HTTP API 도 같은 코드를 쓴다(Accounts.AccountErrors.LoggedInElsewhere).
        /// </summary>
        public const string LoggedInElsewhere = "LoggedInElsewhere";

        // 짝짓기

        /// <summary>
        /// 그 Id 의 방이 없다(잘못된 Id, 모두 나가 사라진 방). 방 복귀면 돌아갈 자리가 없다(복귀 시간이 지남, 맞지 않는 토큰, 그 자리의 계정이 아님).
        /// 경기 다시 들어가기(MatchMode.Rejoin)면 그 계정의 진행 중인 경기가 없다(그사이 끝남).
        /// </summary>
        public const string RoomNotFound = "RoomNotFound";

        /// <summary>그 Id 의 방에 들어갈 수 없다(자리가 다 참, 경기 중).</summary>
        public const string RoomFull = "RoomFull";

        // 입장

        /// <summary>인게임 입장 거절(없는 세션, 이미 끝난 경기, 맞지 않는 토큰).</summary>
        public const string EntryDenied = "EntryDenied";

        // 경기 중단. 경기 중이었으면 이 알림보다 먼저 GameEndedEvent(Aborted) 가 온다.

        /// <summary>상대가 정해진 시간 안에 입장하지 않아 경기가 취소되었다.</summary>
        public const string MatchCancelled = "MatchCancelled";

        /// <summary>서버 오류로 경기가 무효 처리되었다(승자 없음).</summary>
        public const string MatchAborted = "MatchAborted";

        // 메시지

        /// <summary>해석할 수 없거나 지금 받을 수 없는 메시지다. 요청 번호를 알 수 없어 요청 실패로 답하지 못한다. 연결은 그대로 둔다.</summary>
        public const string InvalidMessage = "InvalidMessage";

        /// <summary>모든 연결 오류 코드.</summary>
        public static readonly IReadOnlyList<string> All = typeof(ConnectionErrors)
            .GetFields(BindingFlags.Public | BindingFlags.Static)
            .Where(field => field.IsLiteral)
            .Select(field => (string)field.GetValue(null))
            .ToList();

        /// <summary>보낸 뒤 서버가 연결을 닫는 오류인지. InvalidMessage 만 연결을 그대로 둔다.</summary>
        public static bool ClosesConnection(string code) => code != InvalidMessage;
    }
}
