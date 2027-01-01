# MiniChess Core

미니체스 경기 규칙 엔진이다. Unity 클라이언트, 서버, 봇이 이 코드 하나를 같이 쓴다.
게임 엔진에 의존하지 않는다(netstandard2.1, C# 9, nullable 꺼짐, UnityEngine 참조 금지).

이 문서는 코드를 처음 읽는 사람(AI 포함)이 어디를 보면 되는지 빠르게 찾게 하는 지도다.
세부 동작은 각 타입의 요약 주석과 테스트가 기준이다. 문서와 코드가 다르면 코드가 맞고, 이 문서를 고친다.

## 1. 저장소 구성

| 경로 | 내용 |
|---|---|
| `src/MiniChess.Core/` | 규칙 엔진. 이 문서의 대부분 |
| `src/MiniChess.Protocol/` | 서버↔클라이언트 메시지, JSON 형식(Newtonsoft.Json), 온라인 경기 설정(`OnlineMatch`), 켜진 콘텐츠와 자원 주소(`ContentRelease`, `ContentAssets`), 경기의 수치(`GameBalance`), 명령 실행(`CommandExecutor`), 연결 오류(`Connection/`)와 요청 실패(`Requests/`)의 코드 정의, 계정 HTTP API 의 요청과 답, 실패 코드(`Accounts/`) |
| `tests/MiniChess.Core.Tests/` | xUnit 테스트(net8.0). Unity 는 컴파일하지 않는다(asmdef 의 `MINICHESS_DOTNET_TESTS_ONLY`) |
| `GAME_DESIGN.md` | 게임 규칙과 기획 결정(명세 이후 정하거나 바꾼 것, 확정/가정 표시, 수치 조정 기록). 규칙이나 프리셋 값을 바꾸면 같이 고친다 |
| `MiniChessSpec_v0.7_KO.pdf` | 기획 명세 |
| `MiniChess.Core.asmdef` | Unity 어셈블리 정의. 이 폴더 아래 Core 를 묶는다. Protocol 은 `src/MiniChess.Protocol/MiniChess.Protocol.asmdef` 로 따로 묶이고 Core 를 참조한다 |
| `Directory.Build.props` | 빌드 결과물을 `.artifacts/` 로 모은다(Unity 가 bin/obj 의 DLL 을 가져가지 않게) |

테스트는 이 폴더에서 `dotnet test tests/MiniChess.Core.Tests` 로 돌린다. main 에 push 하거나 PR 을 올리면 GitHub Actions(`.github/workflows/ci.yml`)가 빌드와 테스트를 돌리며, 빌드 경고도 실패로 본다.

### 이 코드를 쓰는 곳
- **Unity 클라이언트**(`MiniChess_unity`): `Assets/Scripts/Core` 서브모듈. 클라이언트(`MiniChess.Client`)와 봇(`MiniChess.Bot`) 어셈블리가 참조한다. 로컬 경기는 `LocalMatchHost` 가 `CommandExecutor` 로 실행한다.
- **서버**(`MiniChess_server`): `Core/` 서브모듈. 인게임 세션(`GameSession`)이 `CommandExecutor` 로 실행한다.
- Core 를 바꾸면 두 저장소의 서브모듈 포인터를 각각 올린다. 온라인 경기는 양쪽의 `ProtocolInfo.Version` 과 `OnlineMatch.ConfigHash()` 가 같아야 참가할 수 있다.

## 2. 깨면 안 되는 규칙

1. **진입점은 `GameController` 하나다.** 외부(클라이언트, 서버, 봇)는 명령과 조회만 쓰고 `State` 는 읽기만 한다. 상태를 바꾸는 setter 와 시스템 메서드는 `internal` 이다(테스트는 `InternalsVisibleTo` 로 접근). 스킬 효과, 상태이상, 칸 효과의 훅은 파생 클래스를 위해 공개되어 있지만, 훅에 넘길 실행 문맥(`SkillContext`, `StatusContext`, `CellEffectContext`, `TurnContext`)과 `DamageRequest` 를 밖에서 만들 수 없어 부를 수 없다.
2. **실패한 명령은 상태를 바꾸지 않는다.** 모든 명령은 `XxxAction.Validate` 로 먼저 검사하고 통과했을 때만 `Execute` 한다. 네트워크에서 온 잘못된 요청은 예외가 아니라 실패 사유로 돌려준다(서버는 명령 처리 중 예외가 나면 경기를 무효 처리한다). `MalformedCommandTests` 가 무작위 경기에 잘못된 명령을 넣어 확인한다.
3. **같은 설정, 시드, 명령 순서면 결과가 같다.** 무작위는 `GameState.Random`(`IRandomSource`)만 쓴다. 시드는 경기마다 `GameRandom.NewSeed` 로 만들고, 무작위 흐름은 경기마다 따로 둔다(경기끼리, 원본과 복사본끼리 나눠 쓰지 않는다).
4. **일어난 일은 이벤트로 남긴다**(`state.Events.Record`). 이동, 피해, 상태이상, 칸 효과, 턴 진행 같은 변화가 이벤트이고, 클라이언트 연출의 원본이다. AP 와 유닛의 이번 턴 행동 기록은 이벤트 없이 바뀌며 스냅샷으로 전달된다. 연출이 필요한 새 변화를 만들면 이벤트도 같이 만든다. 경기가 끝나면(`GameEndedEvent`) 진행 중이던 처리를 그 자리에서 멈추므로, 대상이나 단계를 차례로 처리하는 코드는 반복마다 `IsGameOver` 를 확인한다.
5. **정해진 경로로만 바꾼다.** 유닛의 HP 나 위치를 직접 바꾸면 이벤트, 사망 처리, 칸 효과 발동이 빠진다.
   - 피해, 회복, 보호막: `DamageSystem`
   - 사망, 경기 종료: `DeathSystem`
   - 위치 변경: `MovementResolver`(칸 효과, 토큰, 점령 갱신이 여기서 일어난다)
   - 상태이상 부여와 제거: `StatusSystem`
   - 칸 효과 설치와 제거: `CellEffectSystem`
   - 예외: 소환자가 죽어 소환물이 사라질 때(`SummonSystem.RemoveSummonsOf`)는 피해 없이 체력을 0 으로 만들고 `DeathSystem` 으로 사망 처리한다. `UnitDamagedEvent` 없이 바로 `UnitDiedEvent` 가 기록되고, 보호막과 봉인을 무시한다.
6. **복원한 경기(`GameController.Restore`)는 표시와 조회 전용이다.** 숨겨진 정보와 효과 동작이 없어서 명령을 실행하면 예외가 난다.
7. **규칙 엔진(`MiniChess.Core`)은 연결, 서버, 클라이언트를 모른다.** 참조 방향은 Protocol → Core 한쪽이다. 통신에만 있는 개념(메시지, 오류 코드, 연결 상태)은 Protocol 에 둔다. `GameController.EndByDisconnect` 와 `Abort` 는 이 규칙 전에 생긴 것으로, 경기 결과 규칙(몰수패, 무효)으로 옮길 대상이다.

## 3. 폴더 지도 (`src/MiniChess.Core/`)

| 폴더 | 책임 | 먼저 볼 타입 |
|---|---|---|
| `Controller/` | 단일 진입점. 명령(요청 → 검사 → 실행 → 응답), 조회(가능 칸, 미리보기), 팀 시점 스냅샷 | `GameController`, `GameConfig`, `GameRequests`, `GameResponse` |
| `Actions/` | 명령 하나씩의 검사와 실행, 실패 사유 enum, 결과 | `UseSkillAction`, `MoveAction`, `AttackAction`, `EndTurnAction`, `PlaceUnitsAction`, `CastSpellAction`, `SurrenderAction` |
| `Skills/` | 스킬 정의. 스킬 = 지정 규칙 + 범위 + 효과 목록 + 사용 조건 | `SkillDefinition`, `SkillContext`, `SkillQueries` |
| `Skills/Targeting/` | 플레이어가 무엇을 지정하는지(유닛, 칸, 방향, 연속 대상) | `SkillTargeting` 파생 |
| `Skills/Areas/` | 지정한 칸에서 실제로 영향받는 칸(문자열 그리드 모양, 회전) | `PatternArea`, `AreaShape` |
| `Skills/Effects/` | 스킬이 상태를 바꾸는 부품. 목록 순서대로 실행 | `SkillEffect` 파생 |
| `Skills/Conditions/` | 지정과 무관한 사용 조건(설치 중, 소환물 없음, 개수 제한) | `SkillCondition` 파생 |
| `Spells/` | 스펠 정의. 유닛이 아니라 플레이어가 팀 단위로 쓰는 능력. 지정 규칙 + 효과이고 수치는 규칙 데이터(`SpellRuleData`)로 받는다 | `SpellDefinition`, `SpellCatalog`, `Library/*Spell.cs` |
| `Characters/` | 캐릭터 정의. 캐릭터마다 파일 하나 | `PieceModule`, `PieceModules`, `SkillTuning`, `Pieces/*Piece.cs` |
| `Statuses/` | 상태이상(기절, 봉인, 속박, 호위, 중독 등). 정의 + 동작 + 중첩 정책 + 턴 타이밍 | `StatusSystem`, `StatusDefinition`, `StatusBehavior`, `Library/StatusLibrary` |
| `Effects/` | 칸 위 효과(장판, 덫, 장애물)와 예약 포격 | `ICellEffect`, `CellEffectSystem`, `Zones/FieldZone`, `Scheduled/ScheduledStrikeSystem` |
| `Combat/` | 피해, 회복, 보호막의 단일 경로. 사망과 경기 종료. 피해 가로채기 | `DamageSystem`, `DeathSystem`, `IDamageInterceptor` |
| `Movement/` | 모든 위치 변경(걷기, 돌진, 넉백, 워프, 교환)과 이동 가능 판정 | `MovementResolver`, `MovementControl`, `Knockback`, `MoveKind` |
| `Turns/` | 턴 시작과 종료 단계, 피로도 | `TurnSystem`, `TurnStep`, `FatigueSystem` |
| `Capture/` | 점령 칸 판정과 보상 | `CaptureSystem`, `CaptureReward` 파생 |
| `Tokens/` | 회복/AP 토큰의 생성, 먹기, 소멸 | `TokenSystem` |
| `Summons/` | 소환물(분신 등)의 생성과 정리 | `SummonSystem` |
| `State/` | 경기 상태 자체(보드, 칸, 유닛, 팀, AP, 점령)와 복사(Fork) | `GameState`, `Board`, `Unit`, `UnitStats`, `ForkMap` |
| `Events/` | 상태 변화 기록 | `GameEvent`, `GameEventLog`, `*Events.cs` |
| `Snapshots/` | 한 팀 시점의 값 복사본, 숨김 규칙, 스냅샷으로 복원 | `GameProjection`, `GameVisibility`, `SnapshotBuilder`, `SnapshotRestorer` |
| `Data/` | 규칙, 맵, 캐릭터 능력치 데이터. 정해지지 않은 값은 null(미설정) | `GameRuleData`, `MapData`, `CharacterDefinition`, `TestRuleData` |
| `Presets/` | 플레이 테스트용 실제 값(규칙, 맵, 캐릭터 능력치, 스킬 수치) | `PrototypeTestPreset` |
| `Setup/` | 편성과 배치를 자동으로 끝내고 바로 전투를 여는 테스트용 팩토리 | `QuickBattleFactory` |
| `Common/` | 좌표, 팀, 사거리 계산, 무작위 | `Position`, `Team`, `RangeCalculator`, `IRandomSource`(`GameRandom`, `SeededRandomSource` 도 이 파일) |

### 이름이 헷갈리는 것
- `SkillEffect`(`Skills/Effects/`): 스킬이 상태를 바꾸는 부품.
- `StatusEffect`(`Statuses/`): 유닛에 걸린 상태이상 한 건. 종류는 `StatusDefinition`, 동작은 `StatusBehavior` 가 정한다.
- `ICellEffect`(`Effects/`): 칸 위에 놓인 효과. 한 번에 설치한 묶음이 `FieldZone`(구역)이고, 구역의 칸마다 `ZoneCellEffect` 가 있다.
- 장애물: 규칙상 체력이 있는 중립 대상이지만, 코드에서는 유닛이 아니라 칸 효과(`Obstacle : ZoneCellEffect`)다.

## 4. 처리 흐름

### 명령 하나 (스킬 사용 예)
1. `GameController.UseSkill(request)`: 요청 형식 검사(`IsWellFormed`), 유닛과 팀 확인
2. `UseSkillAction.Validate`: 단계, 차례, 보드 위인지, 보유 여부, 설정 누락, 이번 턴 사용 여부, 상태이상 막힘, 사용 조건, AP
3. `UseSkillAction.Execute`: 범위 계산(`SkillArea.GetCells`) → `SkillUsedEvent` → AP 차감 → 사용 기록 → `SkillEffect.ApplyAll`(효과 목록 순서. 경기가 끝나거나 시전자가 보드에서 사라지면 나머지는 건너뜀) → 필요하면 행동 종료
4. `GameResponse`: 결과와 이번 명령의 이벤트(`Events.Since(시작 위치)`)

다른 명령(편성, 배치, 이동, 기본 공격, 장애물 공격, 스펠, 턴 종료, 기권)도 `XxxAction.Validate` / `Execute` 의 같은 모양이다.

### 경기 단계 (`GamePhase`)
`Lineup`(편성) → `Setup`(배치) → `Battle` → `Ended`. 두 팀이 모두 `SelectLineupAction` 을 마치면 편성을 서로에게 공개하고 `Setup` 으로, 모두 `PlaceUnitsAction` 을 마치면 `Battle` 로 넘어간다. 공개 전의 편성과 전투 전의 배치는 `GameProjection` 이 상대에게 숨긴다.

### 피해 (`DamageSystem.Apply`)
체력 변화를 막는 상태(봉인)면 무효 → 상태의 추가 피해(집중 표식) → 가로채기(`IDamageInterceptor`, `Order` 순. 호위 등) → 보호막 흡수 → HP 감소(상태가 정한 체력 하한까지. 불굴) → `UnitDamagedEvent` → `DeathSystem.HandleIfDead` → 살아 있으면 상태이상에 `OnDamaged` 알림.
양 팀 유닛을 함께 맞히는 피해(지금은 피로도뿐)는 `ApplyBatch` 로 묶어 전멸 판정을 마지막에 한 번만 한다(양 팀 전멸은 무승부). 한쪽 팀만 맞는 피해(범위 스킬, 포격 착탄, 피해 장판)는 대상마다 `Apply` 하고, 경기가 끝나면 남은 대상은 건너뛴다. 양 팀을 함께 맞히는 피해를 새로 만들면 `ApplyBatch` 를 쓴다.

### 이동 (`MovementResolver.Resolve`)
경로를 한 칸씩 진행한다. 들어갈 수 없는 칸이면 그 앞에서 멈춘다. 칸을 옮길 때마다 `UnitMovedEvent` 를 남기고, 그 칸 효과의 `OnEnter`(Stop 이면 멈춤. 돌진은 무시하고 계속)와 토큰 먹기를 처리한다. 유닛이 죽거나 경기가 끝나면 그 칸에서 멈춘다. 이동이 끝나면 점령 상태를 갱신한다(경기가 끝났으면 하지 않는다).
걷기(`MoveAction`), 돌진, 워프, 연속 베기, 밀려남(`Knockback`)이 모두 이 경로를 쓰고, 자리 교환은 `ResolveSwap` 을 쓴다.

### 턴 (`TurnSystem`)
- **종료**(`EndTurn`): 토큰 소멸 → `EndHeal` → `EndDamageOverTime` → `EndAreaEffects` → 피로도(`FatigueSystem`) → `EndDurationTick` → `TurnEndedEvent` → 최대 턴이면 판정으로 종료, 아니면 상대 턴 시작
- **시작**(`BeginTurn`): `TurnStartedEvent` → AP 회복(그 팀의 첫 턴 제외) → 유닛 턴 상태 초기화 → `StartPositiveEffects` → `StartRestrictionCheck` → `StartScheduledEffects` → 토큰 생성 → 점령 판정
- 단계마다 상태이상(`StatusSystem.RunStep`) → 칸 효과(`CellEffectSystem.RunStep`) → 예약 포격(`ScheduledStrikeSystem.RunStep`) 순으로 부른다. 처리 중 경기가 끝나면 남은 단계는 건너뛴다.
- 이 순서는 `TurnOrderTests` 가 고정한다. 순서를 바꾸면 이 테스트와 GAME_DESIGN 2장을 같이 고친다.

### 온라인 (`MiniChess.Protocol`)
- **서버**: `OnlineMatch.Create(content, seed)` 로 경기를 만든다. 받은 명령 메시지를 `CommandExecutor` 로 실행하고, 팀마다 `GetSnapshot` 스냅샷과 `GetVisibleEvents` 로 거른 이벤트를 `StateUpdateMessage` 로 보낸다.
- **클라이언트**: 스냅샷과 같은 설정으로 `GameController.Restore` 해서 상태를 맞추고, 이벤트로 연출한다(복원한 경기는 표시와 조회 전용). 명령은 서버로 보낸다.
- **상태 갱신의 차이**: 전체 스냅샷은 경기 시작과 재입장(`MatchStartedMessage`) 때만 보내고, 상태 갱신은 그 연결로 마지막에 보낸 스냅샷에서 바뀐 부분(`SnapshotChanges`)과 결과의 해시를 보낸다. 서버는 연결마다 `SnapshotSender`, 클라이언트는 `SnapshotReceiver` 를 둔다. 적용한 결과의 해시가 다르면 클라이언트가 `ResyncMessage` 를 보내고, 서버는 전체 스냅샷으로 답한다. 차이는 JSON 트리끼리 비교하므로 스냅샷에 값을 더해도 고칠 곳이 없다.
- **참가 검사**: `JoinMatchMessage` 와 `EnterGameMessage` 의 `ProtocolVersion` 과 `ConfigHash`(맵, 캐릭터와 스킬의 구성, 수치 항목의 지문. 수치의 값은 넣지 않는다)가 서버와 같아야 한다.
- **켜진 콘텐츠**(`ContentRelease`): 서버가 켜진 캐릭터와 스펠을 정하고, 경기 설정에는 켜진 것만 들어간다(`OnlineMatch.CreateConfig`). 그래서 선택, 봇, 무작위 편성, 편성 검사가 모두 같은 목록을 본다. 로비에는 HTTP(`ProtocolInfo.ContentPath`)로 지금 것을 주고, 경기는 시작할 때의 것을 끝까지 쓰며 `MatchStartedMessage.Content` 로 알린다. `ConfigHash` 에는 들어가지 않는다.
- **수치**(`GameBalance`, `ContentRelease.BalanceHash`): 캐릭터 능력치, 스킬, 규칙과 스펠의 값은 서버가 정한다. 서버는 프리셋에 바꿀 값만 얹어(`TryChange`. 없는 이름, 범위 밖, 경기를 만들 수 없는 값은 거절) 만들고 해시만 알린다. 클라이언트는 그 해시의 것이 없을 때만 `ProtocolInfo.BalancePath` 에서 내용을 받아 `ContentRelease.Balance` 에 채운다. 채우지 않고 경기를 만들면 `OnlineMatch.CreateConfig` 가 예외를 던진다. 맵, 팀 인원, 점령 보상의 종류는 수치에 들지 않는다.
- **자원**(`ContentRelease.Assets`, `ContentAssets`): 서버는 플랫폼과 호환 번호마다 클라이언트가 지금 써야 할 자원 목록 파일의 주소와 해시(SHA-256)도 켜진 콘텐츠에 실어 알린다. 클라이언트는 자기 것(`FindAssets`)과 해시가 다르면 새로 받고, 맞는 항목이 없으면 앱에 든 자원을 쓴다. 자원은 그림과 모델이라 판정과 무관하고, 경기하는 두 쪽이 달라도 된다.
- **대기방**(로비 연결, 서버 주소의 경로 `ProtocolInfo.LobbyPath`. 인게임, 방 목록, 계정 API 경로는 이 주소에 대한 상대 경로다): `JoinMatchMessage.Mode` 로 방에 들어간다. 빠른 입장(`Quick`, 들어갈 수 있는 방이 없으면 만든다), 방 만들기(`CreateRoom`), 방 입장(`JoinRoom`, `RoomId`), 방 복귀(`ReturnToRoom`, `RoomId` 와 `RoomToken`), 경기 다시 들어가기(`Rejoin`, 그 계정의 진행 중인 경기로. 방 상태와 경기 배정이 이어서 온다). Id 형식은 `RoomIds`. 방에 있는 동안 방이 바뀔 때마다 `RoomStateMessage`(자리, 준비, 내 방 토큰)가 온다. 두 사람이 모두 `ReadyMessage` 로 준비하면 서버가 `GameAssignedMessage`(세션 Id, 내 좌석 토큰)를 보내고 로비 연결을 닫는다. 서버의 경기 수가 다 찼으면 준비를 마친 순서대로 기다리고, 그 순번이 `RoomStateMessage.SessionQueuePosition` 으로 온다. 방의 자리는 경기 동안 남아 있고, 경기가 끝나면 방 토큰으로 돌아온다.
- **방 목록**(HTTP): 로비 주소에 대한 상대 경로 `ProtocolInfo.RoomsPath` 를 http(s) 로 GET 하면 `RoomListResponse`(봉투 없는 JSON, `ProtocolJson.DecodeRoomList`)가 온다. 방마다 Id, 인원, 자리 수, 경기 중인지, 들어갈 수 있는지(`CanEnter`, 서버의 입장 조건)만 싣는다. 고른 방에는 로비 연결로 방 입장(`JoinRoom`)을 보낸다. 이 답의 모양도 프로토콜 모양에 들어간다.
- **계정과 로그인**(HTTP, `Accounts/`): 로그인 수단은 아이디/비밀번호와 게스트 둘이고, 수단마다 경로가 따로 있으며 로그인의 답은 모두 `LoginResponse`(계정 정보와 접속 토큰)다.
  - 아이디/비밀번호: 아이디(`LoginIds` 규칙)와 비밀번호(`Passwords` 규칙)로 계정을 만들면(`ProtocolInfo.PasswordSignUpPath`) 바로 로그인되고, 그 뒤에는 같은 둘로 로그인한다(`PasswordLoginPath`). 첫 닉네임은 아이디다. 없는 아이디와 틀린 비밀번호는 같은 실패(`WrongCredentials`)다.
  - 게스트: 닉네임(`Nicknames` 규칙, 겹쳐도 됨)으로 계정을 만들면(`GuestSignUpPath`) 게스트 키와 접속 토큰이 오고, 그 뒤에는 게스트 키로 로그인한다(`GuestLoginPath`).
  - 로비 참가(`JoinMatchMessage.AccessToken`)와 내 계정 API(`ProfilePath`, `NicknamePath`. 헤더 `Authorization: Bearer`)는 접속 토큰을 쓴다. 토큰을 쓰는 동안은 서버가 만료를 미루고(가장 길게 쓸 수 있는 시간이 `LoginResponse.ExpiresInSeconds`), 한동안 쓰지 않으면 그 전에도 만료된다. 토큰이 없거나 만료되면 `LoginRequired` 가 오고, 로그인한 수단으로 다시 로그인한다.
  - 한 계정은 한 곳에서만 로그인한다. 로그인하면 그 계정의 앞 토큰은 모두 무효가 되고, 그 토큰을 쓰던 곳에는 `LoggedInElsewhere` 가 온다(대기방이나 경기에 있었으면 서버가 이 코드를 보내고 연결을 닫는다). 이때는 자동으로 다시 로그인하지 않고, 경기 중이었어도 재접속하거나 방으로 돌아가지 않는다(두 곳이 서로를 밀어낸다).
  - 로그인할 때 그 계정의 경기가 진행 중이면(앞 로그인이 하던 경기, 앱을 껐다 켬) 서버가 그 좌석을 비워 두고 남은 시간을 `LoginResponse.RejoinSecondsLeft` 로 알린다. 그 안에 로비 연결로 `Rejoin` 을 보내면 그 경기를 이어서 하고, 들어가지 않으면 그 좌석은 재접속 유예가 지나 끊김으로 진다.
  - 경로, 요청과 답의 흐름은 `AccountMessages.cs` 위 주석에 있다. 다른 로그인 수단(소셜)도 수단마다 경로를 따로 두고 같은 `LoginResponse` 로 답하게 붙인다.
- **닉네임과 PlayerId**: 둘 다 계정에 있다. 공개 ID(`PlayerId`, `PlayerIds` 형식)는 서버가 계정을 만들 때 정하고 바뀌지 않는다. 방과 경기에서는 그 계정의 닉네임과 ID 를 쓰고, 두 팀의 것이 `MatchStartedMessage.Players` 로 온다. 비밀번호, 게스트 키, 접속 토큰, 좌석 토큰, 방 토큰은 남에게 보내지 않고, ID 와 방 Id 는 공개해도 된다.
- **인게임 입장**(인게임 연결): 로비 주소에 대한 상대 경로 `ProtocolInfo.GamePath` 로 새로 접속해 `EnterGameMessage` 로 세션 Id 와 좌석 토큰을 보낸다. 두 사람이 다 들어오면 `MatchStartedMessage` 가 오고, 이후 명령과 상태는 이 연결로 주고받는다.
- **재접속**: 끊긴 쪽은 같은 세션 Id 와 토큰으로 `EnterGameMessage` 를 다시 보낸다. 서버가 앞 연결을 아직 끊긴 것으로 보지 못했어도 새 연결이 좌석을 넘겨받는다. 지금 상태가 `MatchStartedMessage` 로 다시 오고 요청 번호는 1부터 다시 센다. 남은 쪽은 `OpponentConnectionMessage` 로 상대가 끊겼는지(재접속을 기다리는 남은 시간)와 돌아왔는지를 받는다. 유예 시간은 서버 운영 설정이다.
- **실패와 오류**: 세 도메인으로 나눈다. 모두 코드만 보내고 화면 문구는 클라이언트가 코드로 정한다.
  - 요청 실패(`Requests/RequestFailures`): 명령 하나가 거절된 이유. 명령(요청 번호가 있는 메시지)에 대한 답은 언제나 `CommandResultMessage` 이고 `Reason` 이 이 코드다. 요청 검사(`InvalidRequest`, `StaleTurn`, `NotReady`, `GameOver`)와 규칙(규칙 엔진 실패 enum 의 멤버 이름)으로 나뉜다. 코드만으로 읽으므로 enum 이 달라도 이름이 같으면 뜻도 같아야 한다.
  - 연결 오류(`Connection/ConnectionErrors`): 요청과 상관없는 접속, 로그인, 짝짓기, 입장, 세션 수명의 알림. `ErrorMessage.Code` 로 보낸다. `InvalidMessage` 말고는 보낸 뒤 연결을 닫는다.
  - 계정 실패(`Accounts/AccountErrors`): 계정 HTTP API 의 실패. HTTP 상태(`AccountErrors.StatusOf`)와 본문 `AccountFailure.Code` 로 보낸다. `LoginRequired` 와 `LoggedInElsewhere` 는 연결 오류와 같은 코드다.
  - 코드의 이름을 바꾸거나 다른 뜻으로 다시 쓰지 않는다. 더는 보내지 않는 코드는 버전을 올리면서 지운다. 코드 목록은 프로토콜 모양에 들어가므로 코드를 더하거나 지우면 `ProtocolInfo.Version` 을 올린다.
- **형식**: 메시지는 `{ "Type": ..., "Payload": ... }` 봉투이고 enum 은 이름 문자열이다. 이벤트 종류 이름은 클래스 이름이다(`EventTypes`). HTTP 본문(방 목록, 계정 API)은 봉투 없이 쓴다(`ProtocolJson.EncodeBody`, `DecodeBody`).

### 봇과 복사(`GameController.Fork`)
명령을 실행해 볼 수 있는 깊은 복사본이다. 봇이 수를 읽을 때 쓴다.
- 규칙, 스킬, 캐릭터 정의 같은 불변 데이터만 공유하고 유닛, 칸 효과, 상태이상, 예약 포격은 새로 만든다(`ForkMap` 으로 원본과 짝지음).
- `viewer` 를 주면 그 팀에게 숨기는 정보(`GameVisibility`: 상대 덫, 상대 예약 포격)를 뺀다.

## 5. 작업별 체크리스트

### 새 캐릭터
1. `Characters/Pieces/{이름}Piece.cs`: `PieceModule` 상속(Id, Name, 있으면 LastName, Role, 스킬 칸 Id, `CreateSkills`)과 같은 파일에 `{이름}Tuning`(스킬 수치 항목)
2. `Characters/PieceModules.cs` 의 `All` 에 한 줄 추가
3. `Characters/SkillTuning.cs` 에 `{이름}Tuning` 속성 추가
4. `Presets/PrototypeTestPreset.cs`: `CreateCharacters` 에 능력치, `CreateSkillTuning` 에 스킬 수치
5. `GAME_DESIGN.md` 8장에 규칙과 수치 근거
6. 테스트: `CharacterSkillTests.{이름}.cs` 를 새로 만든다(캐릭터별 partial 파일. 공용 도우미는 `CharacterSkillTests.cs`)

- 수치는 Piece 파일에 직접 쓰지 않는다. `{이름}Tuning` 으로 받고 프리셋에서 채운다. 값이 비면 그 스킬은 설정 누락(`ConfigMissing`)으로 쓸 수 없다.
- 기존 부품으로 안 되면 새 부품을 만든다: 지정(`Skills/Targeting`), 범위(`Skills/Areas`), 효과(`Skills/Effects`), 조건(`Skills/Conditions`), 상태이상(`Statuses/Library` + `StatusLibrary`), 칸 효과(`Effects/Zones` + `CellEffectKinds`).

### 새 스펠
1. `Data/SpellRuleData.cs`: 수치 항목. 규칙 데이터라 `GameBalance` 에 자동으로 들어간다
2. `Spells/SpellIds.cs` 에 Id, `Spells/Library/{이름}Spell.cs` 에 정의(`UnitSpell` 이나 `TeamSpell` 상속), `Spells/SpellCatalog.cs` 의 `Create` 에 한 줄
3. `Presets/PrototypeTestPreset.cs` 의 `CreateSpellRules` 에 수치
4. `GAME_DESIGN.md` 11장, 테스트 `SpellTests.cs`

### 경기 상태에 새 값 추가
아래를 같이 고치지 않으면 봇, 온라인, 재접속에서 그 값이 사라진다.
1. **복사**: `GameState` 의 복사 생성자, `Unit.Fork` / `ForkLinks`, `StatusEffect.Fork`, `FieldZone.Fork`, `ZoneCellEffect.Fork`. 복사 방법이 없는 새 칸 효과, 피해 가로채기, 상태 동작 값은 `GameState` 복사 생성자가 예외를 던진다.
2. **스냅샷**: `SnapshotBuilder` 와 `UnitSnapshot` / `BoardSnapshots` / `GameSnapshot`
3. **복원**: `SnapshotRestorer`
4. **숨김**: 상대에게 숨길 정보면 `GameVisibility`
5. **프로토콜**: 메시지 모양이 바뀌므로 `ProtocolInfo.Version` 을 올린다(빠뜨리면 `ProtocolShapeTests` 가 실패하고 고칠 값을 알려 준다)
6. **테스트**: `ForkTests`, `RestoreTests`, `ProjectionTests`, `ProtocolTests`, `SnapshotChangesTests`. `ForkTests` 와 `RestoreTests` 는 무작위 경기로 복사와 복원에서 빠진 값을 찾는다(그 값이 스냅샷이나 조회 결과에 드러날 때). `SnapshotChangesTests` 는 스냅샷이 JSON 을 거쳐 그대로 읽히는지(읽은 스냅샷을 다시 쓰면 같은 JSON)도 본다. 생성자로 받지 않는 값은 읽을 때 빠져 클라이언트가 매번 재동기화를 요청하게 된다.

### 이벤트 추가와 변경
- `Events/` 에 `GameEvent` 파생 클래스를 만든다. 프로토콜의 종류 이름이 클래스 이름이라, 이름을 바꾸면 서버와 클라이언트가 서로 읽지 못한다.
- 상대에게 숨길 이벤트면 `GameProjection.FilterEvents` 에서 거른다.
- 모양이 바뀌면 `ProtocolInfo.Version` 을 올린다(`ProtocolShapeTests` 가 확인한다).
- 클라이언트 연출이 그 이벤트를 쓰는지 확인한다(Core 밖).

### 규칙과 수치 변경
- **수치만**: `PrototypeTestPreset` 과 `GAME_DESIGN.md`(해당 줄과 부록 A). 이미 배포한 앱에는 서버가 새 수치를 알리므로 앱을 다시 배포하지 않아도 된다. 서버를 배포하지 않고 바꾸려면 서버의 게시 파일에 적는다.
- **수치 항목**(`SkillTuning`, `SpellRuleData` 등의 속성): 더하거나 이름을 바꾸면 `ConfigHash` 가 자동으로 바뀌어 옛 앱은 접속하지 못한다. 규칙 데이터에 새 묶음을 더하면 `GameBalance` 의 `RuleValues` 에도 잇는다(빠뜨리면 `GameBalanceTests` 가 실패한다).
- **규칙 코드**: `ConfigHash` 에 잡히지 않으므로 `ProtocolInfo.Version` 을 올린다. 모양이 그대로면 테스트도 잡지 못하므로 직접 챙긴다.
- **개발용 규칙**(`GameRuleData.Test`): 로컬 경기 전용이다. 온라인 설정에서는 비어 있다(null).

## 6. 이 문서를 고쳐야 할 때
- 폴더나 시스템(`*System`)을 추가, 삭제, 이름 변경했을 때
- 처리 순서(명령, 피해, 이동, 턴 단계)가 바뀌었을 때
- 5장 체크리스트의 단계가 바뀌었을 때(예: 상태를 복사하거나 전송하는 곳이 늘었을 때)
- 2장의 깨면 안 되는 규칙이 바뀌었을 때

캐릭터, 스킬, 수치 추가처럼 구조가 그대로인 변경에는 고치지 않는다. 이 문서에는 개수, 버전 번호, 줄 번호처럼 자주 바뀌는 값을 적지 않는다.

## 7. 주석 규칙

- 주석에는 코드가 지금 무엇을, 왜 하는지만 적는다.
- 누가 정했는지, 확정인지 가정인지, 예전에 어땠는지는 `GAME_DESIGN.md` 에 적는다. 주석에 "사용자 확정", `[가정]` 같은 표시를 달지 않는다.
- 수치는 `PrototypeTestPreset` 에만 둔다. 주석에 프리셋 값이나 바로 옆 상수의 값을 다시 적지 않는다.
- 명세 절 번호를 적지 않는다(명세 「캐릭터 및 스킬 구현 명세 v0.1」은 저장소에 없다. 저장소의 PDF 는 다른 문서다).
- 동작을 바꾸면 그 동작을 설명하는 주석도 같이 고친다. 다른 파일(요약 주석, 호출하는 쪽, 테스트)에 있는 설명도 찾아서 고친다.
- 출처와 확정 여부 표기, 명세 절 번호는 `CommentRuleTests` 가 검사한다. 나머지 규칙은 검사하지 않는다.
