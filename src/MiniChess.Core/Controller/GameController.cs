using System;
using System.Collections.Generic;
using System.Linq;
using MiniChess.Core.Actions;
using MiniChess.Core.Combat;
using MiniChess.Core.Common;
using MiniChess.Core.Data;
using MiniChess.Core.Events;
using MiniChess.Core.Movement;
using MiniChess.Core.Skills;
using MiniChess.Core.Skills.Areas;
using MiniChess.Core.Snapshots;
using MiniChess.Core.Spells;
using MiniChess.Core.State;
using MiniChess.Core.Turns;

namespace MiniChess.Core.Controller
{
    /// <summary>
    /// 코어의 단일 진입점. 클라/봇/서버는 이 클래스만 사용한다.
    ///   - 명령: 요청(GameRequest)을 받아 검사 후 실행하고 응답(GameResponse)을 돌려준다. 실패하면 상태는 바뀌지 않는다.
    ///   - 조회: 상태를 바꾸지 않는 표시용 정보(배치/이동/공격/스킬 가능 칸, 범위 미리보기).
    ///   - State: 읽기 전용 경기 상태(보드, 유닛, AP, 턴, 이벤트 로그). 변경은 명령으로만 한다.
    ///   - 시점(View): 팀별로 거른 스냅샷/이벤트(GetSnapshot, GetVisibleEvents). 서버는 이것만 각 클라이언트에 보낸다.
    /// </summary>
    public class GameController
    {
        public GameState State { get; }

        internal GameController(GameState state)
        {
            State = state ?? throw new ArgumentNullException(nameof(state));
        }

        /// <summary>경기를 만든다. 유닛 없이 편성(Lineup) 단계에서 시작한다.</summary>
        /// <exception cref="GameConfigException">규칙의 필수 묶음(GameRuleData.GetMissingFields)이 비어 있음.</exception>
        public static GameController Create(GameConfig config)
        {
            CheckConfig(config);

            var characters = new CharacterCatalog(config.Characters ?? Array.Empty<CharacterDefinition>());
            long seed = config.Seed ?? GameRandom.NewSeed();
            return new GameController(new GameState(config.Rules, config.Map, config.Skills, characters, seed, config.SpellIds));
        }

        /// <summary>
        /// 한 팀 시점의 스냅샷(GetSnapshot)으로 경기를 다시 만든다. 온라인 클라이언트가 서버 상태를 화면에 옮길 때 쓴다.
        /// config 는 서버 경기와 같은 규칙/맵/캐릭터/스킬이어야 한다(Seed 는 쓰지 않는다).
        /// 만든 경기는 표시와 조회(Get*) 전용이다. 숨겨진 정보가 빠져 있고 효과의 발동 동작과 이벤트 기록은 복원하지 않는다.
        /// 스냅샷에는 살아 있는 유닛만 있으므로, 죽은 유닛이 건 상태와 장판은 건 유닛(Source) 없이 복원된다.
        /// 명령을 부르면 InvalidOperationException 을 던진다(IsReadOnly). 명령은 서버로 보낸다.
        /// </summary>
        public static GameController Restore(GameConfig config, GameSnapshot snapshot)
        {
            CheckConfig(config);

            return new GameController(SnapshotRestorer.Restore(config, snapshot)) { IsReadOnly = true };
        }

        private static void CheckConfig(GameConfig config)
        {
            if (config == null) throw new ArgumentNullException(nameof(config));
            if (config.Rules == null) throw new ArgumentException("Rules 가 없음", nameof(config));
            if (config.Map == null) throw new ArgumentException("Map 이 없음", nameof(config));

            List<string> missing = config.Rules.GetMissingFields();
            if (missing.Count > 0)
                throw new GameConfigException(missing.Select(field => $"{field} 미설정").ToList());
        }

        /// <summary>
        /// 명령을 실행해 볼 수 있는 깊은 복사본(봇의 수 읽기 등). 복사본에 무엇을 해도 이 경기는 바뀌지 않는다.
        /// viewer 를 주면 그 팀에게 숨기는 정보(GameVisibility: 상대 덫, 상대 예약 포격)를 뺀 복사본이라, 그 팀이 알 수 있는 것만으로 결과를 본다.
        /// 전투 전의 상대 편성과 배치는 빼지 않는다(그 숨김은 GameProjection 의 스냅샷/이벤트 투영에만 있다).
        /// 복사본의 이벤트 기록은 비어 있고 무작위 값(점령 보상 선택 등)은 이 경기와 다르게 나온다.
        /// randomSeed 를 주면 복사본의 무작위 값을 그 시드로 낸다. 봇이 시드를 바꿔 가며 무작위 결과를 여러 번 뽑아 볼 때 쓴다
        /// (주지 않으면 원본 시드와 턴 번호로 정해져, 같은 턴의 복사본은 모두 같은 결과를 낸다).
        /// 스냅샷으로 복원한 경기(Restore)는 효과 동작이 없어 복사할 수 없다.
        /// </summary>
        public GameController Fork(Team? viewer = null, long? randomSeed = null)
        {
            if (IsReadOnly)
                throw new InvalidOperationException("스냅샷으로 복원한 경기는 효과 동작이 없어 복사해 실행할 수 없다.");

            return new GameController(State.Fork(viewer, randomSeed));
        }

        #region Commands

        public GameResponse<LineupFailReason, SelectLineupResult> SelectLineup(SelectLineupRequest request)
        {
            EnsureWritable();
            if (!IsWellFormed(request)) return GameResponse<LineupFailReason, SelectLineupResult>.Fail(LineupFailReason.InvalidRequest);

            var action = new SelectLineupAction(request.Team, request.CharacterIds, request.SpellId);

            LineupFailReason reason = action.Validate(State);
            if (reason != LineupFailReason.None)
                return GameResponse<LineupFailReason, SelectLineupResult>.Fail(reason);

            SelectLineupResult result = action.Execute(State);
            return GameResponse<LineupFailReason, SelectLineupResult>.Ok(result, result.Events);
        }

        public GameResponse<PlaceFailReason, PlaceUnitsResult> PlaceUnits(PlaceUnitsRequest request)
        {
            EnsureWritable();
            if (!IsWellFormed(request)) return GameResponse<PlaceFailReason, PlaceUnitsResult>.Fail(PlaceFailReason.InvalidRequest);

            var action = new PlaceUnitsAction(request.Team, request.Placements);

            PlaceFailReason reason = action.Validate(State);
            if (reason != PlaceFailReason.None)
                return GameResponse<PlaceFailReason, PlaceUnitsResult>.Fail(reason);

            PlaceUnitsResult result = action.Execute(State);
            return GameResponse<PlaceFailReason, PlaceUnitsResult>.Ok(result, result.Events);
        }

        public GameResponse<MoveFailReason, MovementResult> Move(MoveRequest request)
        {
            EnsureWritable();
            if (!IsWellFormed(request)) return GameResponse<MoveFailReason, MovementResult>.Fail(MoveFailReason.InvalidRequest);

            Unit unit = State.FindUnit(request.UnitId);
            if (unit == null) return GameResponse<MoveFailReason, MovementResult>.Fail(MoveFailReason.UnknownUnit);
            if (unit.Team != request.Team) return GameResponse<MoveFailReason, MovementResult>.Fail(MoveFailReason.NotYourUnit);

            var action = new MoveAction(unit, request.Destination);

            MoveFailReason reason = action.Validate(State);
            if (reason != MoveFailReason.None)
                return GameResponse<MoveFailReason, MovementResult>.Fail(reason);

            MovementResult result = action.Execute(State);
            return GameResponse<MoveFailReason, MovementResult>.Ok(result, result.Events);
        }

        public GameResponse<AttackFailReason, AttackResult> Attack(AttackRequest request)
        {
            EnsureWritable();
            if (!IsWellFormed(request)) return GameResponse<AttackFailReason, AttackResult>.Fail(AttackFailReason.InvalidRequest);

            Unit attacker = State.FindUnit(request.UnitId);
            if (attacker == null) return GameResponse<AttackFailReason, AttackResult>.Fail(AttackFailReason.UnknownUnit);
            if (attacker.Team != request.Team) return GameResponse<AttackFailReason, AttackResult>.Fail(AttackFailReason.NotYourUnit);

            Unit target = State.FindUnit(request.TargetUnitId);
            if (target == null) return GameResponse<AttackFailReason, AttackResult>.Fail(AttackFailReason.InvalidTarget);

            var action = new AttackAction(attacker, target);

            AttackFailReason reason = action.Validate(State);
            if (reason != AttackFailReason.None)
                return GameResponse<AttackFailReason, AttackResult>.Fail(reason);

            AttackResult result = action.Execute(State);
            return GameResponse<AttackFailReason, AttackResult>.Ok(result, result.Events);
        }

        public GameResponse<AttackFailReason, AttackObstacleResult> AttackObstacle(AttackObstacleRequest request)
        {
            EnsureWritable();
            if (!IsWellFormed(request)) return GameResponse<AttackFailReason, AttackObstacleResult>.Fail(AttackFailReason.InvalidRequest);

            Unit attacker = State.FindUnit(request.UnitId);
            if (attacker == null) return GameResponse<AttackFailReason, AttackObstacleResult>.Fail(AttackFailReason.UnknownUnit);
            if (attacker.Team != request.Team) return GameResponse<AttackFailReason, AttackObstacleResult>.Fail(AttackFailReason.NotYourUnit);

            var action = new AttackObstacleAction(attacker, request.Target);

            AttackFailReason reason = action.Validate(State);
            if (reason != AttackFailReason.None)
                return GameResponse<AttackFailReason, AttackObstacleResult>.Fail(reason);

            AttackObstacleResult result = action.Execute(State);
            return GameResponse<AttackFailReason, AttackObstacleResult>.Ok(result, result.Events);
        }

        public GameResponse<SkillFailReason, SkillResult> UseSkill(UseSkillRequest request)
        {
            EnsureWritable();
            if (!IsWellFormed(request)) return GameResponse<SkillFailReason, SkillResult>.Fail(SkillFailReason.InvalidRequest);

            Unit caster = State.FindUnit(request.UnitId);
            if (caster == null) return GameResponse<SkillFailReason, SkillResult>.Fail(SkillFailReason.UnknownUnit);
            if (caster.Team != request.Team) return GameResponse<SkillFailReason, SkillResult>.Fail(SkillFailReason.NotYourUnit);

            var action = new UseSkillAction(caster, request.SkillId, request.Targets, request.Rotation);

            SkillFailReason reason = action.Validate(State);
            if (reason != SkillFailReason.None)
                return GameResponse<SkillFailReason, SkillResult>.Fail(reason);

            SkillResult result = action.Execute(State);
            return GameResponse<SkillFailReason, SkillResult>.Ok(result, result.Events);
        }

        public GameResponse<SpellFailReason, SpellResult> CastSpell(CastSpellRequest request)
        {
            EnsureWritable();
            if (!IsWellFormed(request)) return GameResponse<SpellFailReason, SpellResult>.Fail(SpellFailReason.InvalidRequest);

            var action = new CastSpellAction(request.Team, request.Targets);

            SpellFailReason reason = action.Validate(State);
            if (reason != SpellFailReason.None)
                return GameResponse<SpellFailReason, SpellResult>.Fail(reason);

            SpellResult result = action.Execute(State);
            return GameResponse<SpellFailReason, SpellResult>.Ok(result, result.Events);
        }

        public GameResponse<EndTurnFailReason, EndTurnResult> EndTurn(EndTurnRequest request)
        {
            EnsureWritable();
            if (!IsWellFormed(request)) return GameResponse<EndTurnFailReason, EndTurnResult>.Fail(EndTurnFailReason.InvalidRequest);

            var action = new EndTurnAction(request.Team);

            EndTurnFailReason reason = action.Validate(State);
            if (reason != EndTurnFailReason.None)
                return GameResponse<EndTurnFailReason, EndTurnResult>.Fail(reason);

            EndTurnResult result = action.Execute(State);
            return GameResponse<EndTurnFailReason, EndTurnResult>.Ok(result, result.Events);
        }

        public GameResponse<SurrenderFailReason, SurrenderResult> Surrender(SurrenderRequest request)
        {
            EnsureWritable();
            if (!IsWellFormed(request)) return GameResponse<SurrenderFailReason, SurrenderResult>.Fail(SurrenderFailReason.InvalidRequest);

            var action = new SurrenderAction(request.Team);

            SurrenderFailReason reason = action.Validate(State);
            if (reason != SurrenderFailReason.None)
                return GameResponse<SurrenderFailReason, SurrenderResult>.Fail(reason);

            SurrenderResult result = action.Execute(State);
            return GameResponse<SurrenderFailReason, SurrenderResult>.Ok(result, result.Events);
        }

        /// <summary>
        /// 한 팀의 연결이 끊겨 경기를 끝낸다(GameEndReason.Disconnect). 서버만 호출한다.
        /// 전투 중이면 상대 승리, 전투 전(편성, 배치)이면 승자 없음(짝지어진 상대가 이미 끊긴 연결이었으면 싸우지도 않고 이기게 된다).
        /// 이미 끝났거나 팀이 잘못되었으면 아무것도 하지 않고 빈 목록을 돌려준다.
        /// </summary>
        public IReadOnlyList<GameEvent> EndByDisconnect(Team disconnected)
        {
            EnsureWritable();
            if (State.IsGameOver || !IsDefined(disconnected))
                return Array.Empty<GameEvent>();

            int eventStart = State.Events.Count;
            Team? winner = State.TurnNumber == 0 ? (Team?)null : TurnSystem.GetOpponent(disconnected);
            DeathSystem.EndGame(State, winner, GameEndReason.Disconnect);
            return State.Events.Since(eventStart);
        }

        /// <summary>
        /// 명령 처리 중 예외 같은 오류로 경기를 무효 처리한다(승자 없음, GameEndReason.Aborted). 경기를 진행하는 쪽(서버, 클라이언트의 로컬 경기)만 호출한다.
        /// 상태가 처리 도중에 멈췄을 수 있으므로 다른 규칙을 거치지 않고 종료만 기록한다. 이미 끝났으면 빈 목록.
        /// </summary>
        public IReadOnlyList<GameEvent> Abort()
        {
            EnsureWritable();
            if (State.IsGameOver)
                return Array.Empty<GameEvent>();

            int eventStart = State.Events.Count;
            DeathSystem.EndGame(State, winner: null, GameEndReason.Aborted);
            return State.Events.Since(eventStart);
        }

        /// <summary>복원한 경기(Restore)는 표시/조회 전용이라 명령을 받지 않는다. 잘못 쓰면 바로 드러나도록 예외를 던진다.</summary>
        public bool IsReadOnly { get; private set; }

        private void EnsureWritable()
        {
            if (IsReadOnly)
                throw new InvalidOperationException("스냅샷으로 복원한 경기는 표시/조회 전용이다. 명령은 서버로 보낸다.");
        }

        /// <summary>
        /// 요청이 있고 팀과 enum 값이 정의된 값인지. 네트워크로 들어온 잘못된 요청을 예외 대신 실패로 돌려주기 위한 검사.
        /// </summary>
        private static bool IsWellFormed(GameRequest request)
        {
            if (request == null || !IsDefined(request.Team))
                return false;

            return !(request is UseSkillRequest skill) || Enum.IsDefined(typeof(AreaRotation), skill.Rotation);
        }

        private static bool IsDefined(Team team) => team == Team.Player1 || team == Team.Player2;

        #endregion

        #region Views

        /// <summary>viewer 팀 시점의 현재 상태(값 복사본). 접속 직후 화면 구성, 이벤트 재생 후 동기화에 쓴다.</summary>
        public GameSnapshot GetSnapshot(Team viewer)
        {
            return GameProjection.Snapshot(State, viewer);
        }

        /// <summary>events 중 viewer 팀에게 보여 줄 것. 응답/로그의 이벤트를 상대에게 보내기 전에 거른다.</summary>
        public IReadOnlyList<GameEvent> GetVisibleEvents(Team viewer, IReadOnlyList<GameEvent> events)
        {
            return GameProjection.FilterEvents(State, viewer, events);
        }

        #endregion

        #region Queries

        /// <summary>팀이 유닛을 배치할 수 있는 칸(시작 위치).</summary>
        public IReadOnlyList<Position> GetPlacementCells(Team team)
        {
            return State.Board.GetSpawnPositions(team);
        }

        /// <summary>경기에 등록된 캐릭터 전부. 설정이 빠진 캐릭터(GetMissingFields)도 들어 있으며, 편성하면 CharacterNotConfigured 로 거절된다.</summary>
        public IReadOnlyList<CharacterDefinition> GetCharacters()
        {
            return State.Characters.All.ToList();
        }

        /// <summary>유닛이 지금 이동할 수 있는 도착 칸. 지금 이동할 수 없거나 유닛이 없으면 빈 목록.</summary>
        public List<Position> GetMoveDestinations(int unitId)
        {
            Unit unit = State.FindUnit(unitId);
            if (unit == null || !unit.IsOnBoard)
                return new List<Position>();

            int maxCells = Math.Max(State.Board.Width, State.Board.Height);
            return RangeCalculator.GetPositionsInRange(State.Board, unit.Position.Value, maxCells, RangeShape.Orthogonal)
                .Where(destination => new MoveAction(unit, destination).Validate(State) == MoveFailReason.None)
                .ToList();
        }

        /// <summary>
        /// destination 으로 이동할 때의 경로와 AP 비용, 지금 이동할 수 있는지(확정 전 미리보기). 이동 명령과 같은 계산을 쓴다.
        /// 유닛이 없으면 UnknownUnit, 보드에 없거나 범위 밖이면 경로 없이 그 이유.
        /// </summary>
        public MovePreview GetMovePreview(int unitId, Position destination)
        {
            Unit unit = State.FindUnit(unitId);
            if (unit == null)
                return new MovePreview(null, 0, MoveFailReason.UnknownUnit);

            var action = new MoveAction(unit, destination);
            MoveFailReason reason = action.Validate(State);
            if (!unit.IsOnBoard || !State.Board.IsInBounds(destination))
                return new MovePreview(null, 0, reason);

            IReadOnlyList<Position> path = action.GetPath(State);
            return new MovePreview(path, MoveAction.GetCost(State, unit, path.Count), reason);
        }

        /// <summary>유닛이 지금 기본 공격할 수 있는 적. 지금 공격할 수 없으면 빈 목록.</summary>
        public List<Unit> GetAttackTargets(int unitId)
        {
            Unit attacker = State.FindUnit(unitId);
            if (attacker == null)
                return new List<Unit>();

            return AttackAction.GetTargetsInRange(State, attacker)
                .Where(target => new AttackAction(attacker, target).Validate(State) == AttackFailReason.None)
                .ToList();
        }

        /// <summary>대상 유무와 상관없이 기본 공격이 닿는 칸(사거리 미리보기, 평타 버튼에 마우스를 올렸을 때 등). 보드에 없으면 빈 목록.</summary>
        public List<Position> GetAttackReach(int unitId)
        {
            Unit attacker = State.FindUnit(unitId);
            if (attacker == null || !attacker.IsPlaced)
                return new List<Position>();

            return AttackAction.GetReach(State, attacker);
        }

        /// <summary>유닛이 지금 기본 공격할 수 있는 장애물 칸. 지금 공격할 수 없으면 빈 목록.</summary>
        public List<Position> GetAttackableObstacles(int unitId)
        {
            Unit attacker = State.FindUnit(unitId);
            if (attacker == null)
                return new List<Position>();

            return AttackObstacleAction.GetObstaclesInRange(State, attacker)
                .Where(position => new AttackObstacleAction(attacker, position).Validate(State) == AttackFailReason.None)
                .ToList();
        }

        /// <summary>
        /// 유닛이 지금 기본 공격(적, 장애물 공용)을 할 수 있는지. 대상과 무관한 검사(단계, 차례, 보드 위인지, 행동 종료, 이번 턴 사용,
        /// 상태이상, 설치)와 AP 를 기본 공격 명령과 같은 기준으로 본다. None 이어도 사거리 안에 칠 대상이 없을 수 있다.
        /// </summary>
        public AttackFailReason GetBasicAttackFailReason(int unitId)
        {
            Unit attacker = State.FindUnit(unitId);
            if (attacker == null)
                return AttackFailReason.UnknownUnit;

            AttackFailReason reason = AttackAction.ValidateAttacker(State, attacker);
            return reason != AttackFailReason.None ? reason : AttackAction.ValidateAp(State, attacker);
        }

        /// <summary>유닛이 지금 target 칸의 장애물을 칠 수 있는지(장애물 공격 명령과 같은 검사). None 이면 칠 수 있다.</summary>
        public AttackFailReason GetAttackObstacleFailReason(int unitId, Position target)
        {
            Unit attacker = State.FindUnit(unitId);
            if (attacker == null)
                return AttackFailReason.UnknownUnit;

            return new AttackObstacleAction(attacker, target).Validate(State);
        }

        /// <summary>유닛이 가진 스킬(슬롯 순 → 고유 기능)과 지금 사용 가능 여부.</summary>
        public List<SkillInfo> GetSkills(int unitId)
        {
            Unit unit = State.FindUnit(unitId);
            if (unit == null)
                return new List<SkillInfo>();

            IReadOnlyList<string> extraIds = State.Characters.Find(unit.Stats.Base.Id)?.ExtraSkillIds ?? new List<string>();

            return unit.Stats.Base.SkillIds
                .Select(id => new SkillInfo(
                    id,
                    State.Skills.Find(id),
                    extraIds.Contains(id),
                    UseSkillAction.ValidateUsable(State, unit, id),
                    SkillQueries.CanRotate(State, id)))
                .ToList();
        }

        /// <summary>
        /// 스킬의 다음 지정 가능 칸. chosen 은 이미 지정한 칸(다중 지정 스킬, 없으면 null).
        /// 지금 쓸 수 없거나 다 지정했으면 빈 목록.
        /// </summary>
        public List<Position> GetSkillTargets(int unitId, string skillId, IReadOnlyList<Position> chosen = null)
        {
            Unit caster = State.FindUnit(unitId);
            if (caster == null)
                return new List<Position>();

            return SkillQueries.GetValidTargets(State, caster, skillId, chosen ?? Array.Empty<Position>());
        }

        /// <summary>
        /// chosen 다음 지정 칸(GetSkillTargets) 중 대상이 아니라 시전자가 대상을 친 뒤 옮겨 갈 칸(연속 베기의 착지 칸, 수리검의 물러날 칸).
        /// 화면이 대상 칸과 구분해 보일 때 쓴다. 그런 칸이 없는 스킬이거나 지금 쓸 수 없으면 빈 목록.
        /// </summary>
        public List<Position> GetSkillLandingCells(int unitId, string skillId, IReadOnlyList<Position> chosen = null)
        {
            Unit caster = State.FindUnit(unitId);
            if (caster == null)
                return new List<Position>();

            return SkillQueries.GetLandingCells(State, caster, skillId, chosen ?? Array.Empty<Position>());
        }

        /// <summary>
        /// chosen 까지 지정하면 스킬 지정이 끝나는지(확정할 수 있는지). 대부분은 TargetCount 개를 지정했을 때이고,
        /// 지정 수가 바뀌는 스킬(연속 베기 등)은 스킬이 정한다. 지정 칸 하나하나의 유효성은 GetSkillTargets 로 고른 것으로 본다.
        /// </summary>
        public bool IsSkillTargetingComplete(int unitId, string skillId, IReadOnlyList<Position> chosen)
        {
            Unit caster = State.FindUnit(unitId);
            if (caster == null || !caster.IsPlaced || chosen == null)
                return false;

            return SkillQueries.IsTargetingComplete(State, caster, skillId, chosen);
        }

        /// <summary>사용 가능 여부와 대상 유무와 상관없이 스킬이 닿는 칸(사거리 미리보기, 스킬 버튼에 마우스를 올렸을 때 등).</summary>
        public List<Position> GetSkillReach(int unitId, string skillId)
        {
            Unit caster = State.FindUnit(unitId);
            if (caster == null || !caster.IsPlaced)
                return new List<Position>();

            return SkillQueries.GetReach(State, caster, skillId);
        }

        /// <summary>해당 칸을 지정했을 때 효과가 적용될 칸(범위 미리보기). 회전 범위는 회전할 때마다 다시 조회한다.</summary>
        public IReadOnlyList<Position> GetSkillArea(int unitId, string skillId, Position target, AreaRotation rotation = AreaRotation.R0)
        {
            Unit caster = State.FindUnit(unitId);
            if (caster == null || !caster.IsPlaced)
                return Array.Empty<Position>();

            return SkillQueries.GetAffectedCells(State, caster, skillId, target, rotation);
        }

        /// <summary>
        /// 지정한 칸(들)과 회전으로 지금 스킬을 쓸 수 있는지(확정 전 미리보기). 스킬 사용 명령과 같은 검사를 쓴다. None 이면 사용 가능.
        /// 유닛이 없거나 지정 칸이 비었으면 그 이유.
        /// </summary>
        public SkillFailReason GetSkillFailReason(int unitId, string skillId, IReadOnlyList<Position> targets, AreaRotation rotation = AreaRotation.R0)
        {
            Unit caster = State.FindUnit(unitId);
            if (caster == null)
                return SkillFailReason.UnknownUnit;
            if (skillId == null || targets == null || targets.Count == 0 || !Enum.IsDefined(typeof(AreaRotation), rotation))
                return SkillFailReason.InvalidRequest;

            return new UseSkillAction(caster, skillId, targets, rotation).Validate(State);
        }

        /// <summary>
        /// 방향을 골라 미는 스킬(자리 교정 등)의 예상 도착 칸. 밀리지 않으면 대상의 현재 칸.
        /// targets 는 모든 지정 칸(대상, 방향 칸). 지정이 유효하지 않거나 미는 스킬이 아니면 null.
        /// </summary>
        public Position? GetPushPreview(int unitId, string skillId, IReadOnlyList<Position> targets)
        {
            Unit caster = State.FindUnit(unitId);
            if (caster == null || targets == null)
                return null;

            return SkillQueries.PredictPush(State, caster, skillId, targets);
        }

        /// <summary>배치할 때 고를 수 있는 스펠 전부. 스펠 규칙이 없는 경기면 빈 목록.</summary>
        public IReadOnlyList<SpellDefinition> GetSpells()
        {
            return State.Spells.All;
        }

        /// <summary>팀이 고른 스펠과 지금 사용 가능 여부, 남은 쿨타임. 고르지 않았거나 아직 공개되지 않은 상대 스펠(복원한 경기)이면 null.</summary>
        public SpellInfo GetSpell(Team team)
        {
            SpellDefinition spell = CastSpellAction.FindSpell(State, team);
            if (spell == null)
                return null;

            return new SpellInfo(
                spell, CastSpellAction.ValidateUsable(State, team), CastSpellAction.GetCooldownLeft(State, team), State.Rules.GetSpellCost(team, spell));
        }

        /// <summary>팀 스펠의 다음 지정 가능 칸. chosen 은 이미 지정한 칸(없으면 null). 지금 쓸 수 없거나 더 지정할 것이 없으면 빈 목록.</summary>
        public IReadOnlyList<Position> GetSpellTargets(Team team, IReadOnlyList<Position> chosen = null)
        {
            if (CastSpellAction.ValidateUsable(State, team) != SpellFailReason.None)
                return Array.Empty<Position>();

            return CastSpellAction.FindSpell(State, team).GetCandidates(State, team, chosen ?? Array.Empty<Position>());
        }

        /// <summary>지정한 칸들로 지금 스펠을 쓸 수 있는지(스펠 사용 명령과 같은 검사). None 이면 사용 가능.</summary>
        public SpellFailReason GetSpellFailReason(Team team, IReadOnlyList<Position> targets)
        {
            if (targets == null || !IsDefined(team))
                return SpellFailReason.InvalidRequest;

            return new CastSpellAction(team, targets).Validate(State);
        }

        #endregion
    }
}
