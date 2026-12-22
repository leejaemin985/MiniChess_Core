using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using MiniChess.Protocol.Connection;

namespace MiniChess.Protocol.Accounts
{
    /// <summary>
    /// 계정 HTTP API 의 실패 코드. HTTP 상태(StatusOf)와 함께 본문 AccountFailure.Code 로 보낸다. 클라이언트는 상태가 아니라 코드로 판단한다.
    /// 로비 연결의 알림은 여기가 아니라 연결 오류(Connection.ConnectionErrors)다. LoginRequired 와 LoggedInElsewhere 는 두 곳에서 같은 뜻으로 쓴다.
    /// 코드의 이름을 바꾸거나 다른 뜻으로 다시 쓰지 않는다. 화면 문구는 클라이언트가 코드로 정한다.
    /// </summary>
    public static class AccountErrors
    {
        /// <summary>요청 본문을 읽을 수 없다(JSON 이 아님, 필요한 값이 없음). HTTP 400.</summary>
        public const string InvalidRequest = "InvalidRequest";

        /// <summary>닉네임이 규칙(Nicknames)에 맞지 않는다. HTTP 400.</summary>
        public const string InvalidNickname = "InvalidNickname";

        /// <summary>접속 토큰(Authorization: Bearer)이 없거나 맞지 않거나 만료됐다. 로그인한 수단으로 다시 로그인한 뒤 다시 요청한다. HTTP 401.</summary>
        public const string LoginRequired = ConnectionErrors.LoginRequired;

        /// <summary>같은 계정이 다른 곳에서 로그인해 이 접속 토큰이 무효가 되었다. 자동으로 다시 로그인하지 않는다(Connection.ConnectionErrors.LoggedInElsewhere). HTTP 401.</summary>
        public const string LoggedInElsewhere = ConnectionErrors.LoggedInElsewhere;

        /// <summary>
        /// 게스트 키에 맞는 계정이 없다(서버에서 계정이 지워짐 등). 그 키로는 다시 들어갈 수 없으니 저장한 키를 버리고 새 게스트 계정을 만든다. HTTP 401.
        /// </summary>
        public const string UnknownGuestKey = "UnknownGuestKey";

        /// <summary>아이디가 규칙(LoginIds)에 맞지 않는다(계정 만들기). HTTP 400.</summary>
        public const string InvalidLoginId = "InvalidLoginId";

        /// <summary>비밀번호가 규칙(Passwords)에 맞지 않는다(계정 만들기). HTTP 400.</summary>
        public const string InvalidPassword = "InvalidPassword";

        /// <summary>다른 계정이 이미 쓰는 아이디다(계정 만들기). 대소문자만 다른 아이디도 같은 아이디다. HTTP 409.</summary>
        public const string LoginIdTaken = "LoginIdTaken";

        /// <summary>
        /// 아이디/비밀번호 로그인이 맞지 않는다. 없는 아이디와 틀린 비밀번호를 구분하지 않는다(어떤 아이디가 있는지 알 수 없게). HTTP 401.
        /// </summary>
        public const string WrongCredentials = "WrongCredentials";

        /// <summary>같은 주소(IP)에서 요청이 너무 많다(계정 만들기, 아이디/비밀번호 로그인. 서버 운영 설정의 한도). 잠시 뒤 다시 한다. HTTP 429.</summary>
        public const string TooManyRequests = "TooManyRequests";

        /// <summary>모든 계정 실패 코드.</summary>
        public static readonly IReadOnlyList<string> All = typeof(AccountErrors)
            .GetFields(BindingFlags.Public | BindingFlags.Static)
            .Where(field => field.IsLiteral)
            .Select(field => (string)field.GetValue(null))
            .ToList();

        /// <summary>코드와 함께 보내는 HTTP 상태. 모르는 코드면 400.</summary>
        public static int StatusOf(string code)
        {
            switch (code)
            {
                case LoginRequired:
                case LoggedInElsewhere:
                case UnknownGuestKey:
                case WrongCredentials:
                    return 401;
                case LoginIdTaken:
                    return 409;
                case TooManyRequests:
                    return 429;
                default:
                    return 400;
            }
        }
    }
}
