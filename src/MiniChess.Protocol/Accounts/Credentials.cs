using System.Linq;

namespace MiniChess.Protocol.Accounts
{
    /// <summary>
    /// 아이디/비밀번호 계정의 아이디 규칙. 계정을 만들 때 클라이언트가 먼저 막고, 서버가 다시 확인한다(맞지 않으면 AccountErrors.InvalidLoginId).
    /// 대소문자를 구분하지 않는다(Normalize 가 소문자로 바꾼다). 계정마다 하나이고 바뀌지 않는다. 첫 닉네임으로도 쓰므로 Nicknames 규칙 안에 들어간다.
    /// </summary>
    public static class LoginIds
    {
        public const int MinLength = 4;
        public const int MaxLength = 12;

        /// <summary>입력한 아이디를 검사하고 보낼 형태로(앞뒤 공백 제거, 소문자). null 이면 null.</summary>
        public static string Normalize(string input) => input?.Trim().ToLowerInvariant();

        /// <summary>규칙에 맞는지(Normalize 한 값 기준): MinLength~MaxLength 자, 영문 소문자와 숫자만.</summary>
        public static bool IsValid(string loginId) =>
            loginId != null && loginId.Length >= MinLength && loginId.Length <= MaxLength && loginId.All(IsAllowed);

        /// <summary>쓸 수 있는 글자: 영문 소문자, 숫자.</summary>
        public static bool IsAllowed(char c) => (c >= 'a' && c <= 'z') || (c >= '0' && c <= '9');
    }

    /// <summary>
    /// 비밀번호 규칙. 계정을 만들 때 클라이언트가 먼저 막고, 서버가 다시 확인한다(맞지 않으면 AccountErrors.InvalidPassword).
    /// 길이만 본다(글자 종류를 섞으라고 강요하지 않는다). 공백도 비밀번호의 일부라 자르지 않는다. 제어 문자만 안 된다.
    /// 서버는 해시만 저장한다. 로그인할 때는 규칙을 다시 보지 않고 저장한 해시와만 비교한다.
    /// </summary>
    public static class Passwords
    {
        public const int MinLength = 8;
        public const int MaxLength = 64;

        /// <summary>규칙에 맞는지: MinLength~MaxLength 자, 제어 문자 없음.</summary>
        public static bool IsValid(string password) =>
            password != null && password.Length >= MinLength && password.Length <= MaxLength && !password.Any(char.IsControl);
    }
}
