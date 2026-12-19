namespace MiniChess.Protocol.Accounts
{
    // 계정 HTTP API 의 요청과 답. 경로는 ProtocolInfo(GuestSignUpPath 등), 본문은 봉투 없는 JSON 이다(ProtocolJson.EncodeBody, DecodeBody).
    // 실패하면 HTTP 상태와 AccountFailure 본문이 온다(AccountErrors).
    //
    // 로그인 흐름(게스트):
    //   - 처음: GuestSignUpRequest(닉네임) → GuestSignUpResponse. 게스트 키를 기기에 간직한다(잃으면 그 계정에 다시 들어갈 수 없다). 만들면서 로그인까지 된다.
    //   - 그 뒤(앱을 켤 때마다): GuestLoginRequest(게스트 키) → LoginResponse.
    //   - 접속 토큰은 로비 참가(JoinMatchMessage.AccessToken)와 내 계정 API(Authorization: Bearer <토큰>)에 쓴다.
    //     만료되면(LoginRequired) 게스트 키로 다시 로그인한다.
    // 다른 로그인 수단(아이디/비밀번호, 소셜)을 붙이면 수단마다 경로를 따로 두고 답은 같은 LoginResponse 를 쓴다.

    /// <summary>게스트 계정 만들기(HTTP POST ProtocolInfo.GuestSignUpPath)의 요청.</summary>
    public class GuestSignUpRequest
    {
        /// <summary>닉네임(Nicknames 규칙. Normalize 한 값을 보낸다). 꼭 있어야 한다.</summary>
        public string Nickname { get; set; }
    }

    /// <summary>게스트 키로 로그인(HTTP POST ProtocolInfo.GuestLoginPath)의 요청.</summary>
    public class GuestLoginRequest
    {
        /// <summary>계정을 만들 때 받은 게스트 키(GuestSignUpResponse.GuestKey).</summary>
        public string GuestKey { get; set; }
    }

    /// <summary>닉네임 바꾸기(HTTP PUT ProtocolInfo.NicknamePath)의 요청.</summary>
    public class NicknameChangeRequest
    {
        /// <summary>새 닉네임(Nicknames 규칙. Normalize 한 값을 보낸다).</summary>
        public string Nickname { get; set; }
    }

    /// <summary>계정의 공개 정보. 내 계정(HTTP GET ProtocolInfo.ProfilePath)과 닉네임 바꾸기의 답이다.</summary>
    public class AccountProfile
    {
        /// <summary>공개 Id(PlayerIds 형식). 계정이 있는 동안 바뀌지 않는다.</summary>
        public string PlayerId { get; set; }

        public string Nickname { get; set; }
    }

    /// <summary>로그인의 답: 계정 정보와 접속 토큰.</summary>
    public class LoginResponse : AccountProfile
    {
        /// <summary>접속 토큰. 남에게 보이지 않게 다룬다(로그에 남기지 않는다).</summary>
        public string AccessToken { get; set; }

        /// <summary>접속 토큰을 쓸 수 있는 남은 시간(초). 기기 시계와 상관없이 받은 때부터 잰다.</summary>
        public int ExpiresInSeconds { get; set; }
    }

    /// <summary>게스트 계정 만들기의 답. 새 계정으로 로그인한 결과에 게스트 키를 더한 것이다.</summary>
    public class GuestSignUpResponse : LoginResponse
    {
        /// <summary>
        /// 이 계정에 다시 로그인하는 비밀 키. 이 답에서 한 번만 받는다(서버는 해시만 둔다). 기기에 간직하고 남에게 보이지 않게 다룬다.
        /// </summary>
        public string GuestKey { get; set; }
    }

    /// <summary>계정 HTTP API 가 실패했을 때의 본문. HTTP 상태와 함께 온다.</summary>
    public class AccountFailure
    {
        /// <summary>실패 코드(AccountErrors).</summary>
        public string Code { get; set; }
    }
}
