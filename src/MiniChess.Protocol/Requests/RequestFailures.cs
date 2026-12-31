using System;
using System.Collections.Generic;
using System.Linq;
using MiniChess.Core.Actions;

namespace MiniChess.Protocol.Requests
{
    /// <summary>
    /// 요청 실패: 인게임 명령 하나가 거절된 이유. 그 요청의 번호와 함께 CommandResultMessage.Reason 으로 보낸다.
    /// 연결과 세션에 대한 알림은 여기가 아니라 연결 오류(Connection.ConnectionErrors)다.
    ///   - 요청 검사: 규칙 엔진에 넘기기 전에 판정한다(아래 상수).
    ///   - 규칙: 규칙 엔진의 실패 enum(RuleReasonTypes) 멤버 이름. 코드만으로 읽으므로 enum 이 달라도 이름이 같으면 뜻도 같아야 한다.
    /// 코드는 추가만 하고, 이름을 바꾸거나 다른 뜻으로 다시 쓰지 않는다. 화면 문구는 클라이언트가 코드로 정한다.
    /// </summary>
    public static class RequestFailures
    {
        // 요청 검사

        /// <summary>요청 형식이 잘못됨(필수 값 누락 등). 규칙 엔진의 같은 이름 사유도 같은 뜻이다.</summary>
        public const string InvalidRequest = "InvalidRequest";

        /// <summary>요청 턴 번호가 경기의 현재 턴과 다름(오래되었거나 중복된 요청). 기권은 검사하지 않는다.</summary>
        public const string StaleTurn = "StaleTurn";

        /// <summary>아직 명령을 받을 때가 아님(짝을 기다리는 중, 상대가 아직 입장하지 않음).</summary>
        public const string NotReady = "NotReady";

        /// <summary>경기가 이미 끝남(무효 처리 포함. 무효 이유는 연결 오류로 따로 알린다).</summary>
        public const string GameOver = "GameOver";

        /// <summary>규칙 실패 사유를 내는 규칙 엔진 enum(GameController 명령의 응답 사유). 첫 멤버(None)는 실패가 아니다.</summary>
        public static readonly IReadOnlyList<Type> RuleReasonTypes = new[]
        {
            typeof(LineupFailReason),
            typeof(PlaceFailReason),
            typeof(MoveFailReason),
            typeof(AttackFailReason),
            typeof(SkillFailReason),
            typeof(SpellFailReason),
            typeof(EndTurnFailReason),
            typeof(SurrenderFailReason),
        };

        /// <summary>요청 검사 코드.</summary>
        public static readonly IReadOnlyList<string> RequestChecks = new[] { InvalidRequest, StaleTurn, NotReady, GameOver };

        /// <summary>규칙 실패 코드(같은 이름은 하나, 요청 검사와 겹치는 InvalidRequest 는 뺀다).</summary>
        public static readonly IReadOnlyList<string> RuleReasons = RuleReasonTypes
            .SelectMany(type => Enum.GetNames(type).Where(name => name != "None"))
            .Distinct()
            .Except(RequestChecks)
            .OrderBy(name => name, StringComparer.Ordinal)
            .ToList();

        /// <summary>모든 요청 실패 코드.</summary>
        public static readonly IReadOnlyList<string> All = RequestChecks.Concat(RuleReasons).ToList();

        /// <summary>규칙 엔진의 실패 사유를 코드로 바꾼다.</summary>
        public static string Of(Enum ruleReason) => ruleReason.ToString();
    }
}
