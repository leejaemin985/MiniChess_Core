using System;
using System.Collections.Generic;
using System.Linq;
using MiniChess.Core.Events;

namespace MiniChess.Protocol
{
    public static class ProtocolInfo
    {
        /// <summary>메시지 형식과 규칙 코드의 버전. 메시지/이벤트/스냅샷의 모양이나 ConfigHash 에 잡히지 않는 규칙 코드가 바뀌면 올린다.</summary>
        public const int Version = 33;

        /// <summary>
        /// 로비 연결의 경로(서버 주소의 경로, ws://host:5055/ws). 대기방 참가(JoinMatchMessage)를 보내는 곳이다.
        /// 아래의 인게임, 방 목록, 계정 API 경로는 모두 이 로비 주소에 대한 상대 경로다.
        /// </summary>
        public const string LobbyPath = "ws";

        /// <summary>
        /// 인게임 연결의 경로. 로비 연결 주소에 대한 상대 경로다(로비가 ws://host:5055/ws 면 ws://host:5055/game).
        /// 클라이언트는 GameAssignedMessage 를 받으면 이 주소로 새로 접속해 EnterGameMessage 를 보낸다.
        /// </summary>
        public const string GamePath = "game";

        /// <summary>
        /// 방 목록의 경로(HTTP GET). 로비 연결 주소에 대한 상대 경로이고 스킴은 ws → http, wss → https 다
        /// (로비가 ws://host:5055/ws 면 http://host:5055/rooms). 답은 RoomListResponse(ProtocolJson.Encode)다.
        /// 고른 방에는 로비 연결로 방 입장(MatchMode.JoinRoom)을 보낸다.
        /// </summary>
        public const string RoomsPath = "rooms";

        /// <summary>
        /// 지금 켜진 콘텐츠의 경로(HTTP GET). 경로와 스킴은 RoomsPath 와 같이 로비 주소에 대한 상대 경로다. 답은 ContentRelease(ProtocolJson.EncodeBody)다.
        /// 로비의 표시와 로컬 경기에 쓴다. 온라인 경기는 경기가 알려 주는 것(MatchStartedMessage.Content)을 쓴다.
        /// </summary>
        public const string ContentPath = "content";

        /// <summary>
        /// 수치의 경로(HTTP GET). 뒤에 "/" 와 해시(ContentRelease.BalanceHash)를 붙인다. 답은 그 해시의 GameBalance.Text 이고, 서버에 없는 해시면 404 다.
        /// 클라이언트는 가진 수치와 해시가 다를 때만 부른다. 내용이 해시로 정해지므로 답은 바뀌지 않는다.
        /// </summary>
        public const string BalancePath = "content/balance";

        // 계정 HTTP API(Accounts). 경로와 스킴은 RoomsPath 와 같이 로비 주소에 대한 상대 경로다. 요청과 답의 흐름은 Accounts.AccountMessages 위 주석.

        /// <summary>게스트 계정 만들기(HTTP POST): Accounts.GuestSignUpRequest → Accounts.GuestSignUpResponse.</summary>
        public const string GuestSignUpPath = "auth/guest";

        /// <summary>게스트 키로 로그인(HTTP POST): Accounts.GuestLoginRequest → Accounts.LoginResponse.</summary>
        public const string GuestLoginPath = "auth/guest/login";

        /// <summary>아이디/비밀번호 계정 만들기(HTTP POST): Accounts.PasswordSignUpRequest → Accounts.LoginResponse.</summary>
        public const string PasswordSignUpPath = "auth/password";

        /// <summary>아이디/비밀번호로 로그인(HTTP POST): Accounts.PasswordLoginRequest → Accounts.LoginResponse.</summary>
        public const string PasswordLoginPath = "auth/password/login";

        /// <summary>내 계정(HTTP GET, 헤더 Authorization: Bearer 접속 토큰) → Accounts.AccountProfile.</summary>
        public const string ProfilePath = "me";

        /// <summary>닉네임 바꾸기(HTTP PUT, 헤더 Authorization: Bearer 접속 토큰): Accounts.NicknameChangeRequest → Accounts.AccountProfile.</summary>
        public const string NicknamePath = "me/nickname";

        /// <summary>클라이언트가 PingMessage 를 보내는 간격(초).</summary>
        public const int PingIntervalSeconds = 10;

        /// <summary>이 시간(초) 동안 상대에게서 아무 메시지도 받지 못하면 연결이 끊긴 것으로 본다.</summary>
        public const int ConnectionTimeoutSeconds = 30;

        /// <summary>메시지 하나의 최대 크기(바이트). 넘으면 연결을 끊는다.</summary>
        public const int MaxMessageBytes = 256 * 1024;
    }

    /// <summary>
    /// 메시지 봉투 { Type, Payload } 의 Type 이름 ↔ 클래스. 이름은 클래스 이름에서 "Message" 를 뗀 것(예: "Move").
    /// </summary>
    public static class MessageTypes
    {
        public static readonly IReadOnlyList<Type> Client = new[]
        {
            typeof(JoinMatchMessage),
            typeof(ReadyMessage),
            typeof(EnterGameMessage),
            typeof(SelectLineupMessage),
            typeof(PlaceUnitsMessage),
            typeof(MoveMessage),
            typeof(AttackMessage),
            typeof(AttackObstacleMessage),
            typeof(UseSkillMessage),
            typeof(CastSpellMessage),
            typeof(EndTurnMessage),
            typeof(SurrenderMessage),
            typeof(PingMessage),
            typeof(ResyncMessage),
        };

        public static readonly IReadOnlyList<Type> Server = new[]
        {
            typeof(RoomStateMessage),
            typeof(GameAssignedMessage),
            typeof(MatchStartedMessage),
            typeof(CommandResultMessage),
            typeof(StateUpdateMessage),
            typeof(OpponentConnectionMessage),
            typeof(ErrorMessage),
            typeof(PongMessage),
        };

        private static readonly Dictionary<string, Type> ByName = Client.Concat(Server).ToDictionary(NameOf);

        public static string NameOf(Type type)
        {
            const string suffix = "Message";
            return type.Name.EndsWith(suffix) ? type.Name.Substring(0, type.Name.Length - suffix.Length) : type.Name;
        }

        /// <summary>이름의 메시지 클래스. 모르는 이름이면 null.</summary>
        public static Type Find(string name)
        {
            return name != null && ByName.TryGetValue(name, out Type type) ? type : null;
        }
    }

    /// <summary>
    /// EventEnvelope.Type 이름 ↔ 코어 이벤트 클래스. 코어의 GameEvent 하위 클래스 전부를 자동으로 등록한다(새 이벤트를 빠뜨리지 않도록).
    /// </summary>
    public static class EventTypes
    {
        private static readonly Dictionary<string, Type> ByName = typeof(GameEvent).Assembly.GetTypes()
            .Where(type => !type.IsAbstract && typeof(GameEvent).IsAssignableFrom(type))
            .ToDictionary(type => type.Name);

        public static IEnumerable<Type> All => ByName.Values;

        public static string NameOf(GameEvent gameEvent) => gameEvent.GetType().Name;

        /// <summary>이름의 이벤트 클래스. 모르는 이름이면 null.</summary>
        public static Type Find(string name)
        {
            return name != null && ByName.TryGetValue(name, out Type type) ? type : null;
        }
    }
}
