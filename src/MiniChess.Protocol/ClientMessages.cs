using System.Collections.Generic;
using System.Linq;
using MiniChess.Core.Actions;
using MiniChess.Core.Common;
using MiniChess.Core.Controller;
using MiniChess.Core.Skills.Areas;

namespace MiniChess.Protocol
{
    /// <summary>클라이언트 → 서버 메시지. 직렬화 형식(JSON 등)은 각 쪽이 정하고, 여기는 내용만 정의한다.</summary>
    public abstract class ClientMessage
    {
    }

    /// <summary>
    /// 대기방 참가 요청. 로비 연결의 첫 메시지다. 서버는 Mode 대로 방에 넣고 RoomStateMessage 를 보낸다.
    /// 방의 두 사람이 모두 준비(ReadyMessage)하면 GameAssignedMessage 가 온다. 경기가 끝나면 받은 방 토큰으로 그 방에 돌아온다(ReturnToRoom).
    /// 참가할 수 없으면(버전/설정 불일치, 규칙에 맞지 않는 닉네임, 없는 방, 들어갈 수 없는 방, 돌아갈 자리 없음) ErrorMessage 로 이유를 보내고 연결을 닫는다.
    /// </summary>
    public class JoinMatchMessage : ClientMessage
    {
        /// <summary>클라이언트의 ProtocolInfo.Version. 서버와 다르면 거절한다.</summary>
        public int ProtocolVersion { get; set; }

        /// <summary>클라이언트의 경기 설정 지문(OnlineMatch.ConfigHash). 서버와 다르면 거절한다(밸런스 수치가 다른 빌드).</summary>
        public string ConfigHash { get; set; }

        /// <summary>방에 들어가는 방식. 기본은 빠른 입장.</summary>
        public MatchMode Mode { get; set; }

        /// <summary>들어갈 방의 Id(Mode 가 JoinRoom, ReturnToRoom 일 때). RoomStateMessage.RoomId 로 받은 값. 대소문자는 구분하지 않는다.</summary>
        public string RoomId { get; set; }

        /// <summary>그 방의 내 자리 토큰(Mode 가 ReturnToRoom 일 때). RoomStateMessage.RoomToken 으로 받은 값. 남에게 보이지 않게 다룬다(로그에 남기지 않는다).</summary>
        public string RoomToken { get; set; }

        /// <summary>
        /// 이번 접속에서 쓸 닉네임(Nicknames 규칙). 계정이 아니라 연결이 끝나면 사라진다. 다른 사람과 겹쳐도 된다.
        /// 방에 돌아올 때도 규칙은 검사하지만, 방에서는 처음 들어올 때의 닉네임을 그대로 쓴다.
        /// </summary>
        public string Nickname { get; set; }

        /// <summary>
        /// 이 앱 실행의 비밀 키(PlayerKeys 형식). 서버는 이 키로 PlayerId 를 계산하므로 같은 키면 경기가 바뀌어도 같은 ID 다.
        /// 남에게 보이지 않게 다룬다(로그에 남기지 않는다). 없거나 형식이 틀리면 이번 참가에만 쓰는 ID 가 나온다.
        /// </summary>
        public string PlayerKey { get; set; }
    }

    /// <summary>방에 들어가는 방식. 방은 모두 열려 있다(어느 방이든 빠른 입장과 방 Id 로 들어올 수 있다).</summary>
    public enum MatchMode
    {
        /// <summary>빠른 입장: 들어갈 수 있는 방(경기 중이 아니고 자리가 남은 방) 중 가장 오래된 곳에 들어가고, 없으면 방을 만든다.</summary>
        Quick,

        /// <summary>방 만들기: 새 방을 만든다. 방 Id(RoomStateMessage.RoomId)를 알려 주면 친구가 JoinRoom 으로 들어온다.</summary>
        CreateRoom,

        /// <summary>방 입장: JoinMatchMessage.RoomId 의 방에 들어간다.</summary>
        JoinRoom,

        /// <summary>방 복귀: 경기가 끝난 뒤 JoinMatchMessage.RoomId 의 방, RoomToken 의 자리로 돌아간다. 서버가 정한 시간 안에 돌아와야 한다.</summary>
        ReturnToRoom,
    }

    /// <summary>방 Id 의 형식. 서버가 만들고, 클라이언트는 입력을 Normalize 해서 보낸다.</summary>
    public static class RoomIds
    {
        public const int Length = 6;

        /// <summary>Id 에 쓰는 글자: 헷갈리는 0, O, 1, I 를 뺀 영문 대문자와 숫자.</summary>
        public const string Alphabet = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";

        /// <summary>입력한 Id 를 비교할 형태로(앞뒤 공백 제거, 대문자). null 이면 null.</summary>
        public static string Normalize(string input) => input?.Trim().ToUpperInvariant();

        /// <summary>형식에 맞는 Id 인지(Normalize 한 값 기준).</summary>
        public static bool IsValid(string id) => id != null && id.Length == Length && id.All(c => Alphabet.IndexOf(c) >= 0);
    }

    /// <summary>닉네임 규칙. 클라이언트가 먼저 막고, 서버가 다시 확인한다(맞지 않으면 ConnectionErrors.InvalidNickname).</summary>
    public static class Nicknames
    {
        public const int MinLength = 2;
        public const int MaxLength = 12;

        /// <summary>입력한 닉네임을 검사하고 보낼 형태로(앞뒤 공백 제거). null 이면 null.</summary>
        public static string Normalize(string input) => input?.Trim();

        /// <summary>규칙에 맞는지(Normalize 한 값 기준): MinLength~MaxLength 자, 쓸 수 있는 글자만.</summary>
        public static bool IsValid(string nickname) =>
            nickname != null && nickname.Length >= MinLength && nickname.Length <= MaxLength && nickname.All(IsAllowed);

        /// <summary>쓸 수 있는 글자: 완성형 한글(가~힣), 영문, 숫자. 자음이나 모음만 있는 글자, 공백, 특수문자는 안 된다.</summary>
        public static bool IsAllowed(char c) =>
            (c >= '가' && c <= '힣') || (c >= 'A' && c <= 'Z') || (c >= 'a' && c <= 'z') || (c >= '0' && c <= '9');
    }

    /// <summary>
    /// 플레이어 식별. 서버가 JoinMatchMessage.PlayerKey(클라이언트가 앱을 켤 때 만든 비밀 키)로 PlayerId 를 계산한다.
    /// 클라이언트는 ID 를 정할 수 없고, 키는 남에게 가지 않는다. 화면에는 ID 앞 TagLength 자를 닉네임 뒤 태그(닉네임#K7M2)로 보인다.
    /// 태그는 같은 사람을 알아보는 단서일 뿐 신원 보증이 아니다(짧아서 같은 태그가 나오는 키를 찾을 수 있다).
    /// </summary>
    public static class PlayerKeys
    {
        /// <summary>키 길이(16진수 글자 수, 128비트).</summary>
        public const int KeyLength = 32;

        /// <summary>PlayerId 길이. 글자는 RoomIds.Alphabet.</summary>
        public const int IdLength = 8;

        public const int TagLength = 4;

        /// <summary>새 키(암호학적 난수, 소문자 16진수). 클라이언트가 앱을 켤 때 한 번 만든다.</summary>
        public static string NewKey()
        {
            var bytes = new byte[KeyLength / 2];
            using (var random = System.Security.Cryptography.RandomNumberGenerator.Create())
                random.GetBytes(bytes);
            return string.Concat(bytes.Select(b => b.ToString("x2")));
        }

        /// <summary>형식에 맞는 키인지(소문자 16진수 KeyLength 자).</summary>
        public static bool IsValidKey(string key) =>
            key != null && key.Length == KeyLength && key.All(c => (c >= '0' && c <= '9') || (c >= 'a' && c <= 'f'));

        /// <summary>화면에 보일 태그(PlayerId 앞 TagLength 자). ID 가 짧거나 없으면 그대로(null 은 빈 문자열).</summary>
        public static string Tag(string playerId) => playerId == null ? string.Empty : playerId.Length <= TagLength ? playerId : playerId.Substring(0, TagLength);
    }

    /// <summary>
    /// 대기방에서 준비하거나 준비를 푼다(로비 연결). 방의 두 사람이 모두 준비하면 서버가 경기를 배정한다(GameAssignedMessage).
    /// 새 사람이 들어오거나 경기가 배정되면 모두의 준비가 풀린다. 바뀐 방 상태는 RoomStateMessage 로 온다. 방에 없으면 무시한다.
    /// </summary>
    public class ReadyMessage : ClientMessage
    {
        public bool Ready { get; set; }
    }

    /// <summary>
    /// 인게임 세션 입장. 인게임 연결(ProtocolInfo.GamePath)의 첫 메시지다. GameAssignedMessage 로 받은 세션 Id 와 좌석 토큰으로 그 좌석에 들어간다.
    /// 두 좌석이 모두 들어오면 MatchStartedMessage 가 온다. 좌석에 앞 연결이 남아 있으면 이 연결이 넘겨받는다. 들어갈 수 없으면(버전/설정 불일치, 없는 세션, 끝난 경기, 맞지 않는 토큰)
    /// ErrorMessage 로 이유를 보내고 연결을 닫는다. 끊긴 뒤 같은 토큰으로 다시 들어오면(서버의 재접속 유예 안) 그때의 상태로 MatchStartedMessage 가 다시 온다.
    /// </summary>
    public class EnterGameMessage : ClientMessage
    {
        /// <summary>클라이언트의 ProtocolInfo.Version. 서버와 다르면 거절한다.</summary>
        public int ProtocolVersion { get; set; }

        /// <summary>클라이언트의 경기 설정 지문(OnlineMatch.ConfigHash). 서버와 다르면 거절한다.</summary>
        public string ConfigHash { get; set; }

        /// <summary>들어갈 세션의 Id.</summary>
        public string SessionId { get; set; }

        /// <summary>좌석 토큰. 이 토큰을 가진 쪽이 그 좌석(팀)의 주인이다. 남에게 보이지 않게 다룬다.</summary>
        public string SessionToken { get; set; }
    }

    /// <summary>
    /// 연결 확인. 클라이언트는 ProtocolInfo.PingIntervalSeconds 마다 보내고, 서버는 PongMessage 로 답한다.
    /// 양쪽 모두 ProtocolInfo.ConnectionTimeoutSeconds 동안 아무 메시지도 받지 못하면 연결이 끊긴 것으로 본다.
    /// </summary>
    public class PingMessage : ClientMessage
    {
    }

    /// <summary>
    /// 경기 상태 전체를 다시 요청한다(인게임 연결). 상태 갱신의 차이(StateUpdateMessage.Changes)를 적용한 결과가 해시와 다를 때 보낸다.
    /// 서버는 이벤트 없이 Snapshot 만 담은 StateUpdateMessage 로 답하고, 이후 차이는 그 상태에서 잰다. 경기 전이나 끝난 뒤에는 답하지 않는다.
    /// </summary>
    public class ResyncMessage : ClientMessage
    {
    }

    /// <summary>
    /// 경기 명령. 요청 팀은 보내지 않는다(서버가 연결 기준으로 정한다).
    /// 필수 값(유닛 Id, 좌표 등)은 nullable 로 받아, 빠지면 0 이나 (0,0) 으로 실행하지 않고 형식 오류(ToRequest → null)로 거절한다.
    /// </summary>
    public abstract class CommandMessage : ClientMessage
    {
        /// <summary>클라이언트가 정하는 요청 번호(연결마다 1씩 증가). 결과 메시지에 그대로 돌려준다.
        /// 서버는 마지막으로 처리한 번호보다 작으면 무시하고, 같으면 저장해 둔 결과를 다시 보낸다(재전송 대비).</summary>
        public int RequestId { get; set; }

        /// <summary>클라이언트가 알고 있는 경기 턴 번호(GameSnapshot.TurnNumber). 서버의 턴 번호와 다르면 오래된 요청으로 보고 거절한다.</summary>
        public int TurnNumber { get; set; }

        /// <summary>코어 요청으로 바꾼다. 필수 값이 비어 있는 등 형식이 잘못되었으면 null.</summary>
        public abstract GameRequest ToRequest(Team team);
    }

    public class PlacementEntry
    {
        public string CharacterId { get; set; }
        public Position? Position { get; set; }
    }

    public class PlaceUnitsMessage : CommandMessage
    {
        public List<PlacementEntry> Placements { get; set; }

        public override GameRequest ToRequest(Team team)
        {
            if (Placements == null || Placements.Any(entry => entry == null || entry.CharacterId == null || !entry.Position.HasValue))
                return null;

            return new PlaceUnitsRequest(team, Placements.Select(entry => new UnitPlacement(entry.CharacterId, entry.Position.Value)).ToList());
        }
    }

    public class MoveMessage : CommandMessage
    {
        public int? UnitId { get; set; }
        public Position? Destination { get; set; }

        public override GameRequest ToRequest(Team team)
        {
            return UnitId.HasValue && Destination.HasValue ? new MoveRequest(team, UnitId.Value, Destination.Value) : null;
        }
    }

    public class AttackMessage : CommandMessage
    {
        public int? UnitId { get; set; }
        public int? TargetUnitId { get; set; }

        public override GameRequest ToRequest(Team team)
        {
            return UnitId.HasValue && TargetUnitId.HasValue ? new AttackRequest(team, UnitId.Value, TargetUnitId.Value) : null;
        }
    }

    public class AttackObstacleMessage : CommandMessage
    {
        public int? UnitId { get; set; }
        public Position? Target { get; set; }

        public override GameRequest ToRequest(Team team)
        {
            return UnitId.HasValue && Target.HasValue ? new AttackObstacleRequest(team, UnitId.Value, Target.Value) : null;
        }
    }

    public class UseSkillMessage : CommandMessage
    {
        public int? UnitId { get; set; }
        public string SkillId { get; set; }

        /// <summary>지정 칸 전부(지정 순).</summary>
        public List<Position> Targets { get; set; }

        public AreaRotation Rotation { get; set; }

        public override GameRequest ToRequest(Team team)
        {
            if (!UnitId.HasValue || SkillId == null || Targets == null || Targets.Count == 0)
                return null;

            return new UseSkillRequest(team, UnitId.Value, SkillId, Targets.ToList(), Rotation);
        }
    }

    public class EndTurnMessage : CommandMessage
    {
        public override GameRequest ToRequest(Team team) => new EndTurnRequest(team);
    }
}
