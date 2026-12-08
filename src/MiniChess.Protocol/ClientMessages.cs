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
    /// 경기 참가 요청. 로비 연결의 첫 메시지다. 서버는 Mode 대로 상대와 짝지어 GameAssignedMessage 를 보낸다.
    /// 참가할 수 없으면(버전/설정 불일치, 없는 방 코드, 서버가 가득 참) ErrorMessage 로 이유를 보내고 연결을 닫는다.
    /// </summary>
    public class JoinMatchMessage : ClientMessage
    {
        /// <summary>클라이언트의 ProtocolInfo.Version. 서버와 다르면 거절한다.</summary>
        public int ProtocolVersion { get; set; }

        /// <summary>클라이언트의 경기 설정 지문(OnlineMatch.ConfigHash). 서버와 다르면 거절한다(밸런스 수치가 다른 빌드).</summary>
        public string ConfigHash { get; set; }

        /// <summary>짝짓기 방식. 기본은 빠른 대전.</summary>
        public MatchMode Mode { get; set; }

        /// <summary>참가할 방의 코드(Mode 가 JoinRoom 일 때). 방을 만든 쪽이 RoomCreatedMessage 로 받은 코드. 대소문자는 구분하지 않는다.</summary>
        public string RoomCode { get; set; }
    }

    /// <summary>짝짓기 방식.</summary>
    public enum MatchMode
    {
        /// <summary>빠른 대전: 빠른 대전으로 먼저 기다리던 사람과 짝짓는다.</summary>
        Quick,

        /// <summary>방 만들기(친구 대련): 서버가 방 코드를 발급하고(RoomCreatedMessage), 그 코드로 참가한 사람과 짝짓는다.</summary>
        CreateRoom,

        /// <summary>방 참가(친구 대련): JoinMatchMessage.RoomCode 의 방을 만든 사람과 짝짓는다. 코드는 한 번 쓰면 사라진다.</summary>
        JoinRoom,
    }

    /// <summary>친구 대련 방 코드의 형식. 서버가 만들고, 클라이언트는 입력을 Normalize 해서 보낸다.</summary>
    public static class RoomCodes
    {
        public const int Length = 6;

        /// <summary>코드에 쓰는 글자: 헷갈리는 0, O, 1, I 를 뺀 영문 대문자와 숫자.</summary>
        public const string Alphabet = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";

        /// <summary>입력한 코드를 비교할 형태로(앞뒤 공백 제거, 대문자). null 이면 null.</summary>
        public static string Normalize(string input) => input?.Trim().ToUpperInvariant();

        /// <summary>형식에 맞는 코드인지(Normalize 한 값 기준).</summary>
        public static bool IsValid(string code) => code != null && code.Length == Length && code.All(c => Alphabet.IndexOf(c) >= 0);
    }

    /// <summary>
    /// 인게임 세션 입장. 인게임 연결(ProtocolInfo.GamePath)의 첫 메시지다. GameAssignedMessage 로 받은 세션 Id 와 좌석 토큰으로 그 좌석에 들어간다.
    /// 두 좌석이 모두 들어오면 MatchStartedMessage 가 온다. 들어갈 수 없으면(버전/설정 불일치, 없는 세션, 맞지 않는 토큰, 이미 찬 좌석)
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
