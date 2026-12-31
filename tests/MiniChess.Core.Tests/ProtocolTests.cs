using MiniChess.Core.Actions;
using MiniChess.Core.Characters.Pieces;
using MiniChess.Core.Common;
using MiniChess.Core.Controller;
using MiniChess.Core.Events;
using MiniChess.Core.Presets;
using MiniChess.Core.State;
using MiniChess.Protocol;
using MiniChess.Protocol.Accounts;
using MiniChess.Protocol.Connection;
using MiniChess.Protocol.Requests;
using Newtonsoft.Json.Linq;
using Xunit;

namespace MiniChess.Core.Tests
{
    /// <summary>프로토콜: 명령 메시지 실행(팀은 서버가 정함, 오래된 턴 거절)과 메시지/이벤트 이름 등록.</summary>
    public class ProtocolTests
    {
        private static GameController NewGame()
        {
            return GameController.Create(new GameConfig
            {
                Rules = PrototypeTestPreset.CreateRules(),
                Map = PrototypeTestPreset.CreateTestMap(),
                Characters = PrototypeTestPreset.CreateCharacters(),
                Skills = PrototypeTestPreset.CreateSkills(),
                Seed = 1,
            }).WithLineups(Lineup);
        }

        private static readonly string[] Lineup = { WarriorPiece.PieceId, ArcherPiece.PieceId, GardenerPiece.PieceId, ScythePiece.PieceId };

        private static PlaceUnitsMessage Place(int y)
        {
            return new PlaceUnitsMessage
            {
                Placements = Lineup.Select((id, x) => new PlacementEntry { CharacterId = id, Position = new Position(x, y) }).ToList(),
            };
        }

        // 제한 시간이 지나면 서버가 쓰는 무작위 편성과 배치: 규칙에 맞고, 같은 시드면 같은 결과.
        [Fact]
        public void RandomLineupAndPlacement_AreValid_AndRepeatForTheSameSeed()
        {
            GameController game = OnlineMatch.Create(seed: 1);

            foreach (Team team in new[] { Team.Player2, Team.Player1 })
            {
                SelectLineupRequest lineup = OnlineMatch.RandomLineup(game, team, new SeededRandomSource(3));
                SelectLineupRequest again = OnlineMatch.RandomLineup(game, team, new SeededRandomSource(3));
                Assert.Equal(lineup.CharacterIds, again.CharacterIds);
                Assert.Equal(lineup.SpellId, again.SpellId);
                Assert.NotNull(lineup.SpellId);
                Assert.True(game.SelectLineup(lineup).Success);
            }

            PlaceUnitsRequest first = OnlineMatch.RandomPlacement(game, Team.Player2, new SeededRandomSource(3));
            Assert.Equal(first.Placements, OnlineMatch.RandomPlacement(game, Team.Player2, new SeededRandomSource(3)).Placements);
            Assert.True(game.PlaceUnits(first).Success);
            Assert.True(game.PlaceUnits(OnlineMatch.RandomPlacement(game, Team.Player1, new SeededRandomSource(4))).Success);
            Assert.Equal(GamePhase.Battle, game.State.Phase);
        }

        [Fact]
        public void Execute_UsesTeamGivenByCaller()
        {
            GameController game = NewGame();
            CommandExecutor.Execute(game, Team.Player1, Place(1));
            CommandExecutor.Execute(game, Team.Player2, Place(5));
            int player2Unit = game.State.GetPlayer(Team.Player2).Units[0].Id;

            // Player1 연결이 상대 유닛을 움직이려 하면 거절된다.
            CommandOutcome outcome = CommandExecutor.Execute(game, Team.Player1,
                new MoveMessage { UnitId = player2Unit, Destination = new Position(0, 4), TurnNumber = game.State.TurnNumber });

            Assert.False(outcome.Success);
            Assert.Equal(nameof(MoveFailReason.NotYourUnit), outcome.Reason);
            Assert.Empty(outcome.Events);
        }

        [Fact]
        public void Execute_RejectsStaleTurn_WithoutChangingState()
        {
            GameController game = NewGame();
            CommandExecutor.Execute(game, Team.Player1, Place(1));
            CommandExecutor.Execute(game, Team.Player2, Place(5));
            int eventsBefore = game.State.Events.Count;

            CommandOutcome outcome = CommandExecutor.Execute(game, game.State.CurrentTeam,
                new EndTurnMessage { TurnNumber = game.State.TurnNumber - 1 });

            Assert.Equal(RequestFailures.StaleTurn, outcome.Reason);
            Assert.Equal(eventsBefore, game.State.Events.Count);
        }

        [Fact]
        public void Execute_MalformedMessage_IsInvalidRequest()
        {
            GameController game = NewGame();

            Assert.Equal(RequestFailures.InvalidRequest, CommandExecutor.Execute(game, Team.Player1, null).Reason);
            Assert.Equal(RequestFailures.InvalidRequest, CommandExecutor.Execute(game, Team.Player1, new PlaceUnitsMessage()).Reason);
            Assert.Equal(RequestFailures.InvalidRequest, CommandExecutor.Execute(game, Team.Player1, new SelectLineupMessage()).Reason);
            Assert.Equal(RequestFailures.InvalidRequest, CommandExecutor.Execute(game, Team.Player1, new UseSkillMessage { SkillId = "X" }).Reason);
        }

        // 필수 값이 빠진 명령은 0 이나 (0,0) 으로 실행하지 않고 형식 오류로 거절한다.
        [Theory]
        [InlineData("{\"Type\":\"Move\",\"Payload\":{\"TurnNumber\":1,\"Destination\":{\"X\":0,\"Y\":2}}}")]
        [InlineData("{\"Type\":\"Move\",\"Payload\":{\"TurnNumber\":1,\"UnitId\":1}}")]
        [InlineData("{\"Type\":\"Move\",\"Payload\":{\"TurnNumber\":1,\"UnitId\":1,\"Destination\":null}}")]
        [InlineData("{\"Type\":\"Attack\",\"Payload\":{\"TurnNumber\":1,\"UnitId\":1}}")]
        [InlineData("{\"Type\":\"Attack\",\"Payload\":{\"TurnNumber\":1,\"TargetUnitId\":5}}")]
        [InlineData("{\"Type\":\"AttackObstacle\",\"Payload\":{\"TurnNumber\":1,\"UnitId\":1}}")]
        [InlineData("{\"Type\":\"UseSkill\",\"Payload\":{\"TurnNumber\":1,\"SkillId\":\"WARRIOR_SMASH\",\"Targets\":[{\"X\":0,\"Y\":2}]}}")]
        public void Execute_CommandMissingARequiredField_IsInvalidRequest(string json)
        {
            GameController game = NewGame();
            CommandExecutor.Execute(game, Team.Player1, Place(1));
            CommandExecutor.Execute(game, Team.Player2, Place(5));
            int eventsBefore = game.State.Events.Count;

            var command = Assert.IsAssignableFrom<CommandMessage>(ProtocolJson.DecodeClient(json));

            Assert.Equal(RequestFailures.InvalidRequest, CommandExecutor.Execute(game, Team.Player1, command).Reason);
            Assert.Equal(eventsBefore, game.State.Events.Count);
        }

        [Fact]
        public void Execute_PlacementMissingAPosition_IsInvalidRequest()
        {
            PlaceUnitsMessage place = Place(1);
            place.Placements[0].Position = null;

            Assert.Equal(RequestFailures.InvalidRequest, CommandExecutor.Execute(NewGame(), Team.Player1, place).Reason);
        }

        [Fact]
        public void Execute_Success_ReturnsEventsOfThatCommand()
        {
            GameController game = NewGame();

            CommandOutcome outcome = CommandExecutor.Execute(game, Team.Player1, Place(1));

            Assert.True(outcome.Success);
            Assert.IsType<UnitsPlacedEvent>(Assert.Single(outcome.Events));
        }

        // 참가 방식이 이름 문자열로 오가고(빼면 빠른 입장), 방 복귀는 방 Id 와 방 토큰을 싣는다. 모든 참가는 접속 토큰을 싣는다.
        [Fact]
        public void JoinMatch_CarriesTheModeRoomIdAndTokens()
        {
            string json = ProtocolJson.Encode(new JoinMatchMessage { Mode = MatchMode.ReturnToRoom, RoomId = "K7M2QX", RoomToken = "token", AccessToken = "access" });

            var join = Assert.IsType<JoinMatchMessage>(ProtocolJson.DecodeClient(json));
            Assert.Contains("\"ReturnToRoom\"", json);
            Assert.Equal(MatchMode.ReturnToRoom, join.Mode);
            Assert.Equal("K7M2QX", join.RoomId);
            Assert.Equal("token", join.RoomToken);
            Assert.Equal("access", join.AccessToken);
            Assert.Equal(MatchMode.Quick, Assert.IsType<JoinMatchMessage>(ProtocolJson.DecodeClient("{\"Type\":\"JoinMatch\",\"Payload\":{}}")).Mode);
        }

        // 방 상태는 자리마다 닉네임, ID, 준비, 방에 있는지를 들어온 차례대로 싣고, 받는 사람의 자리와 토큰, 서버 자리 대기 순번을 함께 보낸다. 준비는 값 하나다.
        [Fact]
        public void RoomState_ListsTheMembersInOrder_AndReadyCarriesItsFlag()
        {
            var state = new RoomStateMessage
            {
                RoomId = "K7M2QX", RoomToken = "token", YourIndex = 1, SessionQueuePosition = 2,
                Members = new List<RoomMember>
                {
                    new RoomMember { Nickname = "홍길동", PlayerId = "K7M2QXAB", Ready = true, InRoom = false },
                    new RoomMember { Nickname = "임꺽정", PlayerId = "ZZ23ABCD", Ready = false, InRoom = true },
                },
            };

            var decoded = Assert.IsType<RoomStateMessage>(ProtocolJson.DecodeServer(ProtocolJson.Encode(state)));

            Assert.Equal(("K7M2QX", "token", 1, 2), (decoded.RoomId, decoded.RoomToken, decoded.YourIndex, decoded.SessionQueuePosition));
            Assert.Equal(new[] { "홍길동", "임꺽정" }, decoded.Members.Select(member => member.Nickname));
            Assert.Equal(new[] { (true, false), (false, true) }, decoded.Members.Select(member => (member.Ready, member.InRoom)));
            Assert.Equal("ZZ23ABCD", decoded.Members[1].PlayerId);
            Assert.True(Assert.IsType<ReadyMessage>(ProtocolJson.DecodeClient(ProtocolJson.Encode(new ReadyMessage { Ready = true }))).Ready);
        }

        // 방 목록은 봉투 없는 JSON 으로 방마다 Id, 인원, 상태만 싣고, 주소는 로비 주소에 대한 상대 경로다. 형식이 틀리면 null.
        [Fact]
        public void RoomList_CarriesIdsCountsAndStates_WithoutAnEnvelope()
        {
            var list = new RoomListResponse
            {
                Rooms = new List<RoomSummary>
                {
                    new RoomSummary { RoomId = "K7M2QX", MemberCount = 1, Capacity = 2, Playing = false, CanEnter = true },
                    new RoomSummary { RoomId = "ZZ23AB", MemberCount = 2, Capacity = 2, Playing = true, CanEnter = false },
                },
            };

            string json = ProtocolJson.Encode(list);
            RoomListResponse decoded = ProtocolJson.DecodeRoomList(json);

            Assert.StartsWith("{\"Rooms\":", json);
            Assert.DoesNotContain("Nickname", json);
            Assert.Equal(new[] { ("K7M2QX", 1, 2, false, true), ("ZZ23AB", 2, 2, true, false) },
                decoded.Rooms.Select(room => (room.RoomId, room.MemberCount, room.Capacity, room.Playing, room.CanEnter)));
            Assert.Null(ProtocolJson.DecodeRoomList("not json"));
            Assert.Null(ProtocolJson.DecodeRoomList("[]"));
            Assert.Null(ProtocolJson.DecodeRoomList(null));
            Assert.Equal("ws://192.168.0.2:5055/rooms", new System.Uri(new System.Uri("ws://192.168.0.2:5055/ws"), ProtocolInfo.RoomsPath).ToString());
        }

        // 경기 배정은 세션 Id 와 좌석 토큰을 싣고, 인게임 연결 주소는 로비 주소에 대한 상대 경로로 만든다.
        [Fact]
        public void GameAssigned_CarriesTheSessionAndToken_AndTheGamePathIsRelativeToTheLobby()
        {
            string json = ProtocolJson.Encode(new GameAssignedMessage { SessionId = "0a1b2c3d4e5f", SessionToken = "token" });

            var assigned = Assert.IsType<GameAssignedMessage>(ProtocolJson.DecodeServer(json));
            Assert.Equal(("0a1b2c3d4e5f", "token"), (assigned.SessionId, assigned.SessionToken));
            Assert.Equal("ws://192.168.0.2:5055/game", new System.Uri(new System.Uri("ws://192.168.0.2:5055/ws"), ProtocolInfo.GamePath).ToString());
            Assert.Equal("wss://example.com/minichess/game", new System.Uri(new System.Uri("wss://example.com/minichess/ws"), ProtocolInfo.GamePath).ToString());
        }

        // 상대 연결 상태: 끊기면 재접속을 기다리는 남은 시간을 싣고, 돌아오면 남은 시간 없이 온다.
        [Fact]
        public void OpponentConnection_CarriesTheReconnectTimeOnlyWhileAway()
        {
            string away = ProtocolJson.Encode(new OpponentConnectionMessage { Connected = false, ReconnectTimeLeftMs = 20000 });
            string back = ProtocolJson.Encode(new OpponentConnectionMessage { Connected = true });

            Assert.Equal("{\"Type\":\"OpponentConnection\",\"Payload\":{\"Connected\":false,\"ReconnectTimeLeftMs\":20000}}", away);
            var decoded = Assert.IsType<OpponentConnectionMessage>(ProtocolJson.DecodeServer(back));
            Assert.True(decoded.Connected);
            Assert.Null(decoded.ReconnectTimeLeftMs);
        }

        // 상태 갱신은 전체 대신 차이(Changes)와 해시를 실을 수 있다. 재동기화 요청은 본문이 없다.
        [Fact]
        public void StateUpdate_CarriesChanges_AndResyncHasNoBody()
        {
            var update = new StateUpdateMessage
            {
                Events = new List<EventEnvelope>(),
                Changes = JObject.Parse("{\"TurnNumber\":3,\"Units\":{\"Count\":1}}"),
                SnapshotHash = "0123456789abcdef",
            };

            var decoded = Assert.IsType<StateUpdateMessage>(ProtocolJson.DecodeServer(ProtocolJson.Encode(update)));

            Assert.Null(decoded.Snapshot);
            Assert.True(JToken.DeepEquals(update.Changes, decoded.Changes));
            Assert.Equal("0123456789abcdef", decoded.SnapshotHash);
            Assert.Equal("{\"Type\":\"Resync\",\"Payload\":{}}", ProtocolJson.Encode(new ResyncMessage()));
            Assert.IsType<ResyncMessage>(ProtocolJson.DecodeClient("{\"Type\":\"Resync\",\"Payload\":{}}"));
        }

        // 연결 오류는 코드만 싣는다(문구는 클라이언트가 정한다). 코드 값은 상수 이름과 같다. 연결을 그대로 두는 것은 InvalidMessage 뿐이다.
        [Fact]
        public void ConnectionError_CarriesOnlyACode()
        {
            string json = ProtocolJson.Encode(new ErrorMessage { Code = ConnectionErrors.RoomNotFound });

            Assert.Equal("{\"Type\":\"Error\",\"Payload\":{\"Code\":\"RoomNotFound\"}}", json);
            Assert.Equal(ConnectionErrors.RoomNotFound, Assert.IsType<ErrorMessage>(ProtocolJson.DecodeServer(json)).Code);
            Assert.All(
                typeof(ConnectionErrors).GetFields().Where(field => field.IsLiteral),
                field => Assert.Equal(field.Name, field.GetValue(null)));
            Assert.Equal(new[] { ConnectionErrors.InvalidMessage }, ConnectionErrors.All.Where(code => !ConnectionErrors.ClosesConnection(code)));
        }

        // 두 도메인의 코드는 겹치지 않는다. 규칙 엔진의 실패 사유 이름은 요청 검사 코드와 겹치지 않는다(같은 뜻인 InvalidRequest 만 예외).
        [Fact]
        public void FailureCodes_AreDefinedOnce_AcrossBothDomains()
        {
            Assert.Empty(ConnectionErrors.All.Intersect(RequestFailures.All));
            Assert.Equal(RequestFailures.All.Count, RequestFailures.All.Distinct().Count());

            IEnumerable<string> ruleNames = RequestFailures.RuleReasonTypes.SelectMany(System.Enum.GetNames);
            Assert.Equal(new[] { RequestFailures.InvalidRequest }, RequestFailures.RequestChecks.Intersect(ruleNames));
        }

        // GameController 의 명령이 돌려주는 실패 사유 enum 은 모두 요청 실패 목록에 들어 있다(새 명령의 사유가 빠지지 않게).
        [Fact]
        public void RuleReasonTypes_CoverEveryCommandOfTheGameController()
        {
            IEnumerable<System.Type> commandReasons = typeof(GameController).GetMethods()
                .Select(method => method.ReturnType)
                .Where(type => type.IsGenericType && type.GetGenericTypeDefinition() == typeof(GameResponse<,>))
                .Select(type => type.GetGenericArguments()[0])
                .Distinct();

            Assert.Empty(commandReasons.Except(RequestFailures.RuleReasonTypes));
            Assert.Contains(nameof(MoveFailReason.PathBlocked), RequestFailures.All);
        }

        // 방 Id 는 대소문자와 앞뒤 공백을 무시하고, 길이와 글자(헷갈리는 0, O, 1, I 제외)가 맞아야 한다.
        [Theory]
        [InlineData(" k7m2qx ", true)]
        [InlineData("K7M2Q", false)]
        [InlineData("K7M2QXX", false)]
        [InlineData("K0M2QX", false)]
        [InlineData("KOM2QX", false)]
        [InlineData(null, false)]
        public void RoomId_IsNormalizedAndValidated(string input, bool valid)
        {
            Assert.Equal(valid, RoomIds.IsValid(RoomIds.Normalize(input)));
        }

        // 닉네임은 앞뒤 공백을 자른 뒤 2~12자, 완성형 한글, 영문, 숫자만 된다.
        [Theory]
        [InlineData(" 홍길동 ", true)]
        [InlineData("Ab", true)]
        [InlineData("가나다라마바사아자차카타", true)]
        [InlineData("가", false)]
        [InlineData("가나다라마바사아자차카타파", false)]
        [InlineData("홍 길동", false)]
        [InlineData("ㄱㄴ", false)]
        [InlineData("가ㅏ", false)]
        [InlineData("name_1", false)]
        [InlineData("하트♥", false)]
        [InlineData("웃음😀", false)]
        [InlineData("", false)]
        [InlineData(null, false)]
        public void Nickname_IsTrimmedAndValidated(string input, bool valid)
        {
            Assert.Equal(valid, Nicknames.IsValid(Nicknames.Normalize(input)));
        }

        // 화면 태그는 PlayerId 앞 4자다.
        [Fact]
        public void PlayerIdTag_IsTheIdPrefix()
        {
            Assert.Equal("K7M2", PlayerIds.Tag("K7M2QXAB"));
            Assert.Equal("K7", PlayerIds.Tag("K7"));
            Assert.Equal(string.Empty, PlayerIds.Tag(null));
        }

        // 게스트 계정 만들기의 답은 봉투 없는 평평한 JSON 으로 계정 정보, 접속 토큰, 게스트 키를 싣는다. 로그인의 답은 게스트 키만 없다.
        [Fact]
        public void GuestSignUpAndLogin_AreFlatBodies()
        {
            var signUp = new GuestSignUpResponse { PlayerId = "K7M2QXAB", Nickname = "홍길동", AccessToken = "access", ExpiresInSeconds = 86400, GuestKey = "guest" };

            string json = ProtocolJson.EncodeBody(signUp);
            GuestSignUpResponse decoded = ProtocolJson.DecodeBody<GuestSignUpResponse>(json);

            Assert.DoesNotContain("Type", json);
            Assert.Equal(("K7M2QXAB", "홍길동", "access", 86400, "guest"),
                (decoded.PlayerId, decoded.Nickname, decoded.AccessToken, decoded.ExpiresInSeconds, decoded.GuestKey));
            LoginResponse login = ProtocolJson.DecodeBody<LoginResponse>(ProtocolJson.EncodeBody(new LoginResponse { PlayerId = "K7M2QXAB", Nickname = "홍길동", AccessToken = "access", ExpiresInSeconds = 60 }));
            Assert.Equal(("K7M2QXAB", "홍길동", "access", 60), (login.PlayerId, login.Nickname, login.AccessToken, login.ExpiresInSeconds));
            Assert.Null(login.RejoinSecondsLeft);
            Assert.DoesNotContain("GuestKey", ProtocolJson.EncodeBody(login));
        }

        // 로그인할 때 그 계정의 경기가 진행 중이면 답에 다시 들어갈 수 있는 남은 시간이 실리고, 경기 다시 들어가기는 참가 방식 이름으로 간다.
        [Fact]
        public void LoginWithAMatchInProgress_CarriesTheTimeLeft_AndRejoinIsAJoinMode()
        {
            LoginResponse login = ProtocolJson.DecodeBody<LoginResponse>(ProtocolJson.EncodeBody(new LoginResponse { AccessToken = "access", RejoinSecondsLeft = 17 }));
            string json = ProtocolJson.Encode(new JoinMatchMessage { Mode = MatchMode.Rejoin, AccessToken = "access" });

            Assert.Equal(17, login.RejoinSecondsLeft);
            Assert.Contains("\"Rejoin\"", json);
            Assert.Equal(MatchMode.Rejoin, Assert.IsType<JoinMatchMessage>(ProtocolJson.DecodeClient(json)).Mode);
        }

        // 계정 API 의 요청 본문은 읽을 수 없으면 null 이고, 빠진 값은 null 로 온다(값 검사는 서버가 한다).
        [Fact]
        public void AccountRequests_DecodeToNull_WhenMalformed()
        {
            Assert.Equal("홍길동", ProtocolJson.DecodeBody<GuestSignUpRequest>("{\"Nickname\":\"홍길동\"}").Nickname);
            Assert.Equal("key", ProtocolJson.DecodeBody<GuestLoginRequest>("{\"GuestKey\":\"key\"}").GuestKey);
            Assert.Equal("새이름", ProtocolJson.DecodeBody<NicknameChangeRequest>(ProtocolJson.EncodeBody(new NicknameChangeRequest { Nickname = "새이름" })).Nickname);
            Assert.Null(ProtocolJson.DecodeBody<GuestSignUpRequest>("{}").Nickname);
            Assert.Null(ProtocolJson.DecodeBody<GuestSignUpRequest>("not json"));
            Assert.Null(ProtocolJson.DecodeBody<GuestSignUpRequest>("[]"));
            Assert.Null(ProtocolJson.DecodeBody<GuestSignUpRequest>(null));
            Assert.Null(ProtocolJson.DecodeBody<GuestLoginRequest>("{\"GuestKey\":{}}"));
            PasswordSignUpRequest signUp = ProtocolJson.DecodeBody<PasswordSignUpRequest>("{\"LoginId\":\"hong\",\"Password\":\"pass word\"}");
            Assert.Equal(("hong", "pass word"), (signUp.LoginId, signUp.Password));
            PasswordLoginRequest login = ProtocolJson.DecodeBody<PasswordLoginRequest>(ProtocolJson.EncodeBody(new PasswordLoginRequest { LoginId = "hong", Password = "secret12" }));
            Assert.Equal(("hong", "secret12"), (login.LoginId, login.Password));
            Assert.Null(ProtocolJson.DecodeBody<PasswordLoginRequest>("{\"LoginId\":\"hong\"}").Password);
        }

        // 아이디는 앞뒤 공백을 자르고 소문자로 바꾼 뒤 4~12자, 영문 소문자와 숫자만 된다. 첫 닉네임으로 쓰므로 닉네임 규칙에도 맞는다.
        [Theory]
        [InlineData(" Hong12 ", true)]
        [InlineData("abcd", true)]
        [InlineData("abcdefghijkl", true)]
        [InlineData("abc", false)]
        [InlineData("abcdefghijklm", false)]
        [InlineData("hong_12", false)]
        [InlineData("ho ng", false)]
        [InlineData("홍길동님", false)]
        [InlineData("", false)]
        [InlineData(null, false)]
        public void LoginId_IsTrimmedLowercasedAndValidated(string input, bool valid)
        {
            string loginId = LoginIds.Normalize(input);
            Assert.Equal(valid, LoginIds.IsValid(loginId));
            if (valid)
                Assert.True(Nicknames.IsValid(loginId));
        }

        // 비밀번호는 8~64자이고 글자 종류는 따지지 않는다. 공백은 그대로 두고 제어 문자만 안 된다.
        [Theory]
        [InlineData("12345678", true)]
        [InlineData(" pass word ", true)]
        [InlineData("비밀번호여덟글자", true)]
        [InlineData("1234567", false)]
        [InlineData("pass\nword", false)]
        [InlineData("", false)]
        [InlineData(null, false)]
        public void Password_IsValidatedByLengthOnly(string password, bool valid)
        {
            Assert.Equal(valid, Passwords.IsValid(password));
        }

        [Fact]
        public void Password_AllowsUpToMaxLength()
        {
            Assert.True(Passwords.IsValid(new string('a', Passwords.MaxLength)));
            Assert.False(Passwords.IsValid(new string('a', Passwords.MaxLength + 1)));
        }

        // 계정 실패는 코드와 HTTP 상태로 온다. LoginRequired 와 LoggedInElsewhere 는 로비 연결 오류와 같은 코드다. 경로는 로비 주소에 대한 상대 경로다.
        [Fact]
        public void AccountErrors_HaveStatuses_AndPathsAreRelativeToTheLobby()
        {
            Assert.Equal("{\"Code\":\"LoginRequired\"}", ProtocolJson.EncodeBody(new AccountFailure { Code = AccountErrors.LoginRequired }));
            Assert.Equal(ConnectionErrors.LoginRequired, AccountErrors.LoginRequired);
            Assert.Equal(ConnectionErrors.LoggedInElsewhere, AccountErrors.LoggedInElsewhere);
            Assert.Equal(new[] { 400, 400, 401, 401, 401, 400, 400, 409, 401, 429 },
                new[]
                {
                    AccountErrors.InvalidRequest, AccountErrors.InvalidNickname, AccountErrors.LoginRequired, AccountErrors.LoggedInElsewhere, AccountErrors.UnknownGuestKey,
                    AccountErrors.InvalidLoginId, AccountErrors.InvalidPassword, AccountErrors.LoginIdTaken, AccountErrors.WrongCredentials, AccountErrors.TooManyRequests,
                }.Select(AccountErrors.StatusOf));
            Assert.Equal(10, AccountErrors.All.Count);

            var lobby = new System.Uri("ws://192.168.0.2:5055/ws");
            Assert.Equal("ws://192.168.0.2:5055/auth/guest", new System.Uri(lobby, ProtocolInfo.GuestSignUpPath).ToString());
            Assert.Equal("ws://192.168.0.2:5055/auth/guest/login", new System.Uri(lobby, ProtocolInfo.GuestLoginPath).ToString());
            Assert.Equal("ws://192.168.0.2:5055/auth/password", new System.Uri(lobby, ProtocolInfo.PasswordSignUpPath).ToString());
            Assert.Equal("ws://192.168.0.2:5055/auth/password/login", new System.Uri(lobby, ProtocolInfo.PasswordLoginPath).ToString());
            Assert.Equal("ws://192.168.0.2:5055/me", new System.Uri(lobby, ProtocolInfo.ProfilePath).ToString());
            Assert.Equal("ws://192.168.0.2:5055/me/nickname", new System.Uri(lobby, ProtocolInfo.NicknamePath).ToString());
        }

        // 경기 시작은 두 팀의 닉네임과 PlayerId 를 싣는다.
        [Fact]
        public void MatchStarted_CarriesBothPlayers()
        {
            var started = new MatchStartedMessage
            {
                YourTeam = Team.Player1,
                Players = new List<MatchPlayer>
                {
                    new MatchPlayer { Team = Team.Player1, Nickname = "홍길동", PlayerId = "K7M2QXAB" },
                    new MatchPlayer { Team = Team.Player2, Nickname = "홍길동", PlayerId = "ABCDEFGH" },
                },
            };

            var decoded = Assert.IsType<MatchStartedMessage>(ProtocolJson.DecodeServer(ProtocolJson.Encode(started)));
            Assert.Equal(new[] { ("홍길동", "K7M2QXAB"), ("홍길동", "ABCDEFGH") }, decoded.Players.Select(p => (p.Nickname, p.PlayerId)));
            Assert.Equal(Team.Player2, decoded.Players[1].Team);
        }

        // 봉투는 공백 없이 Type 다음 Payload 순서로 쓰고, 읽은 메시지를 다시 쓰면 글자 하나 다르지 않다(이벤트 본문 포함).
        [Fact]
        public void Encode_WritesACompactEnvelope_ThatRoundTripsExactly()
        {
            GameController game = NewGame();
            CommandOutcome placed = CommandExecutor.Execute(game, Team.Player1, Place(1));
            var update = new StateUpdateMessage
            {
                Events = placed.Events.Select(ProtocolJson.Wrap).ToList(),
                Snapshot = game.GetSnapshot(Team.Player1),
                TurnTimeLeftMs = 1234,
            };

            string json = ProtocolJson.Encode(update);

            Assert.StartsWith("{\"Type\":\"StateUpdate\",\"Payload\":{\"Events\":[{\"Type\":\"UnitsPlacedEvent\",", json);
            Assert.DoesNotContain("\n", json);
            Assert.Equal(json, ProtocolJson.Encode(ProtocolJson.DecodeServer(json)));
            var move = new MoveMessage { RequestId = 1, TurnNumber = 2, UnitId = 3, Destination = new Position(1, 2) };
            Assert.Equal("{\"Type\":\"Move\",\"Payload\":{\"UnitId\":3,\"Destination\":{\"X\":1,\"Y\":2},\"RequestId\":1,\"TurnNumber\":2}}",
                ProtocolJson.Encode(move));
        }

        [Fact]
        public void TypeRegistries_CoverEveryEventAndMessage()
        {
            Assert.Equal(typeof(UnitMovedEvent), EventTypes.Find(nameof(UnitMovedEvent)));
            Assert.Contains(typeof(GameEndedEvent), EventTypes.All);
            Assert.Null(EventTypes.Find("Nope"));

            Assert.Equal(typeof(MoveMessage), MessageTypes.Find("Move"));
            Assert.Equal(typeof(MatchStartedMessage), MessageTypes.Find("MatchStarted"));
            Assert.Equal(MessageTypes.Client.Count + MessageTypes.Server.Count,
                MessageTypes.Client.Concat(MessageTypes.Server).Select(MessageTypes.NameOf).Distinct().Count());
        }
    }
}
