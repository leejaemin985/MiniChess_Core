using System;
using System.Collections.Generic;
using System.Linq;
using MiniChess.Core.Combat;
using MiniChess.Core.Common;
using MiniChess.Core.Data;
using MiniChess.Core.Effects;
using MiniChess.Core.Effects.Scheduled;
using MiniChess.Core.Effects.Zones;
using MiniChess.Core.Events;
using MiniChess.Core.Skills;
using MiniChess.Core.Snapshots;
using MiniChess.Core.Statuses;
using MiniChess.Core.Statuses.Library;
using MiniChess.Core.Tokens;

namespace MiniChess.Core.State
{
    /// <summary>한 경기의 전체 상태. 단계/턴 진행 등 동작은 별도 시스템이 담당한다.</summary>
    public class GameState
    {
        private readonly Dictionary<Team, PlayerState> _players;
        private readonly List<IDamageInterceptor> _damageInterceptors = new List<IDamageInterceptor>();
        private readonly List<ScheduledStrike> _scheduledStrikes = new List<ScheduledStrike>();
        private int _nextUnitId = 1;

        /// <summary>일괄 피해 중에는 전멸 판정을 미룬다. 명령 내부 임시값이며 스냅샷/복사에는 포함하지 않는다.</summary>
        internal int DamageBatchDepth { get; set; }

        public GameRuleData Rules { get; }
        public Board Board { get; }

        /// <summary>이 경기에서 쓰는 스킬 정의.</summary>
        public SkillCatalog Skills { get; }

        /// <summary>배치할 때 고를 수 있는 캐릭터 정의.</summary>
        public CharacterCatalog Characters { get; }

        /// <summary>경기 중 발생한 상태 변화 기록.</summary>
        public GameEventLog Events { get; } = new GameEventLog();

        /// <summary>피해 적용 전에 끼어드는 규칙들(지금은 호위뿐). DamageSystem 이 Order 순으로 사용하며, 보호막은 그 뒤에 DamageSystem 이 따로 처리한다.</summary>
        public IReadOnlyList<IDamageInterceptor> DamageInterceptors => _damageInterceptors;

        /// <summary>조준되어 착탄을 기다리는 예약 포격(조준 순). 변경은 ScheduledStrikeSystem 을 통해서만 한다.</summary>
        public IReadOnlyList<ScheduledStrike> ScheduledStrikes => _scheduledStrikes;

        /// <summary>점령 목표 상태.</summary>
        public CaptureState Capture { get; }

        /// <summary>지금 보드 위의 토큰(최대 1개). 없으면 null. 변경은 TokenSystem 을 통해서만 한다.</summary>
        public Token Token { get; internal set; }

        /// <summary>맵의 피로도 안전지대 단계(MapData.SafeZoneStages). 없으면 비어 있다.</summary>
        public IReadOnlyList<SafeZoneStageData> SafeZoneStages { get; }

        /// <summary>이번 턴 팀의 피로도 안전지대. 없으면 비어 있다. 변경은 FatigueSystem 을 통해서만 한다.</summary>
        public IReadOnlyList<SafeZone> SafeZones { get; internal set; } = Array.Empty<SafeZone>();

        /// <summary>이 경기의 무작위 시드. 로그에 남겨두면 같은 경기를 재현할 수 있다.</summary>
        public long Seed { get; }

        /// <summary>
        /// 피로도 안전지대를 뽑는 시드(GameConfig.SafeZoneSeed, 비우면 Seed 에서 만든다). 구역은 Random 과 따로, 턴마다 이 값과 턴 번호로
        /// 만든 흐름에서 뽑는다(CreateSafeZoneRandom). 그래서 구역을 뽑아도 토큰/점령 보상의 결과가 밀리지 않고, 이 값만 바꾸면 구역 위치만 달라진다.
        /// 테스트에서 바꿀 수 있다.
        /// </summary>
        public long SafeZoneSeed { get; internal set; }

        /// <summary>규칙이 쓰는 무작위 값(점령 보상 선택 등). Seed 로 만들며, 테스트에서 고정값으로 바꿀 수 있다.</summary>
        internal IRandomSource Random { get; set; }

        private const long SafeZoneSalt = 0x5AFE5AFE5AFE5AFEL;
        private const long SafeZoneTurnStride = unchecked((long)0x9E3779B97F4A7C15UL);

        /// <summary>이번 턴의 안전지대를 뽑는 무작위 흐름. 같은 SafeZoneSeed 와 같은 턴이면 같은 값이 나온다.</summary>
        internal IRandomSource CreateSafeZoneRandom()
        {
            return new SeededRandomSource(unchecked(SafeZoneSeed + TurnNumber * SafeZoneTurnStride));
        }

        public GamePhase Phase { get; internal set; }

        /// <summary>현재 턴을 진행 중인 팀. Battle 단계에서만 의미가 있다.</summary>
        public Team CurrentTeam { get; internal set; }

        /// <summary>
        /// 경기 전체 턴 번호. Battle 시작 시 1 이 되며 한 플레이어의 턴이 끝날 때마다 1 증가.
        /// Battle 이전에는 0.
        /// </summary>
        public int TurnNumber { get; internal set; }

        /// <summary>승리한 팀. 경기가 끝나지 않았으면 null.</summary>
        public Team? Winner { get; internal set; }

        /// <summary>경기가 끝난 사유. 끝나지 않았으면 null.</summary>
        public GameEndReason? EndReason { get; internal set; }

        public bool IsGameOver => Phase == GamePhase.Ended;
        public PlayerState CurrentPlayer => GetPlayer(CurrentTeam);

        /// <summary>유닛 없이 Setup 단계로 만든다. 외부에서는 GameController.Create 를 쓴다.</summary>
        internal GameState(GameRuleData rules, MapData map, SkillCatalog skills = null, CharacterCatalog characters = null, long seed = 0, long? safeZoneSeed = null)
        {
            Seed = seed;
            Random = new SeededRandomSource(seed);
            SafeZoneSeed = safeZoneSeed ?? unchecked(seed ^ SafeZoneSalt);
            Rules = rules ?? throw new ArgumentNullException(nameof(rules));
            Board = new Board(map);
            SafeZoneStages = map.SafeZoneStages?.ToList() ?? new List<SafeZoneStageData>();
            Skills = skills ?? SkillCatalog.Empty;
            Characters = characters ?? CharacterCatalog.Empty;
            Capture = CreateCapture(Board, rules.Capture);

            _players = new Dictionary<Team, PlayerState>
            {
                { Team.Player1, CreatePlayer(Team.Player1, rules.Ap, rules.Match.FirstTeam) },
                { Team.Player2, CreatePlayer(Team.Player2, rules.Ap, rules.Match.FirstTeam) },
            };

            Phase = GamePhase.Setup;
            CurrentTeam = rules.Match.FirstTeam;
            TurnNumber = 0;
        }

        /// <summary>
        /// 명령을 실행해 볼 수 있는 깊은 복사본(GameController.Fork). 원본과 객체를 공유하지 않는다(규칙/스킬/캐릭터 정의 같은 불변 데이터만 공유).
        /// viewer 를 주면 그 팀에게 숨기는 정보(GameVisibility)를 뺀다. 이벤트 기록은 비어 있고, 무작위 값은 원본과 다른 흐름이다.
        /// randomSeed 를 주면 복사본의 무작위 흐름을 그 값으로 만든다(봇이 무작위 결과를 여러 번 뽑아 볼 때).
        /// </summary>
        internal GameState Fork(Team? viewer, long? randomSeed = null)
        {
            return new GameState(this, viewer, randomSeed);
        }

        private GameState(GameState source, Team? viewer, long? randomSeed)
        {
            Seed = source.Seed;
            // 원본의 무작위 흐름을 이어 쓰면 복사본에서 앞으로 나올 결과(점령 보상, 다음 턴 안전지대 등)를 미리 알 수 있어 따로 둔다.
            long forkSeed = randomSeed ?? unchecked(source.Seed * 397 ^ source.TurnNumber);
            Random = new SeededRandomSource(forkSeed);
            SafeZoneSeed = unchecked(forkSeed ^ SafeZoneSalt);
            Rules = source.Rules;
            Skills = source.Skills;
            Characters = source.Characters;
            Phase = source.Phase;
            CurrentTeam = source.CurrentTeam;
            TurnNumber = source.TurnNumber;
            Winner = source.Winner;
            EndReason = source.EndReason;
            _nextUnitId = source._nextUnitId;
            _nextStrikeId = source._nextStrikeId;
            _nextZoneId = source._nextZoneId;
            Capture = source.Capture.Fork();
            Token = source.Token;
            SafeZoneStages = source.SafeZoneStages;
            SafeZones = source.SafeZones;

            var map = new ForkMap();
            _players = new Dictionary<Team, PlayerState>();
            foreach (KeyValuePair<Team, PlayerState> player in source._players)
            {
                PlayerState copy = player.Value.ForkWithoutUnits();
                foreach (Unit unit in player.Value.Units)
                {
                    Unit unitCopy = unit.Fork();
                    map.Add(unit, unitCopy);
                    copy.AddUnit(unitCopy);
                }

                _players.Add(player.Key, copy);
            }

            foreach (Unit unit in source.AllUnits())
                map.Unit(unit).ForkLinks(unit, map);

            Board = source.Board.ForkLayout();
            foreach (BoardCell cell in source.Board.AllCells())
            {
                BoardCell copy = Board.GetCell(cell.Position);
                copy.Occupant = map.Unit(cell.Occupant);

                foreach (ICellEffect effect in cell.GetEffectsInOrder())
                {
                    if (!(effect is ZoneCellEffect zoneEffect))
                        throw new NotSupportedException($"{cell.Position} 의 칸 효과 {effect.GetType().Name} 는 복사할 수 없음");
                    if (viewer.HasValue && GameVisibility.IsHidden(effect, viewer.Value))
                        continue;

                    copy.SetEffect(map.Effect(zoneEffect));
                }
            }

            foreach (ScheduledStrike strike in source._scheduledStrikes)
            {
                if (viewer.HasValue && GameVisibility.IsHidden(strike, viewer.Value))
                    continue;

                _scheduledStrikes.Add(new ScheduledStrike(strike.SkillId, map.Unit(strike.Source), strike.SourceId, strike.SourceTeam, strike.Cells, strike.Damage, strike.ScheduledTurnNumber)
                {
                    Id = strike.Id,
                });
            }

            foreach (IDamageInterceptor interceptor in source._damageInterceptors)
            {
                if (!(interceptor is GuardInterceptor guard))
                    throw new NotSupportedException($"피해 가로채기 {interceptor.GetType().Name} 는 복사할 수 없음");

                StatusEffect status = map.Status(guard.Status);
                var copy = new GuardInterceptor(status, guard.MaxDistance, guard.DamageReduction);
                status.BehaviorData = copy;
                _damageInterceptors.Add(copy);
            }

            foreach (Unit unit in source.AllUnits())
            {
                foreach (StatusEffect status in unit.Statuses)
                {
                    if (status.BehaviorData != null && !(status.BehaviorData is GuardInterceptor))
                        throw new NotSupportedException($"상태 {status.Definition.Id} 의 동작 값 {status.BehaviorData.GetType().Name} 은 복사할 수 없음");
                }
            }
        }

        public PlayerState GetPlayer(Team team)
        {
            return _players[team];
        }

        /// <summary>양 팀의 모든 유닛(죽은 유닛, 보드 밖 유닛 포함). Player1 → Player2 순.</summary>
        public IEnumerable<Unit> AllUnits()
        {
            return GetPlayer(Team.Player1).Units.Concat(GetPlayer(Team.Player2).Units);
        }

        /// <summary>Id 로 유닛을 찾는다(죽은 유닛, 소환물 포함). 없으면 null.</summary>
        public Unit FindUnit(int unitId)
        {
            return AllUnits().FirstOrDefault(unit => unit.Id == unitId);
        }

        /// <summary>새 유닛을 만들어 해당 팀 플레이어에 추가한다. 보드 배치는 별도로 한다.</summary>
        internal Unit CreateUnit(Team team, IReadOnlyUnitBaseStats baseStats)
        {
            var unit = new Unit(_nextUnitId++, team, baseStats);
            GetPlayer(team).AddUnit(unit);
            return unit;
        }

        internal void AddDamageInterceptor(IDamageInterceptor interceptor)
        {
            if (interceptor == null) throw new ArgumentNullException(nameof(interceptor));

            _damageInterceptors.Add(interceptor);
        }

        private int _nextStrikeId;
        private int _nextZoneId;

        internal void AddScheduledStrike(ScheduledStrike strike)
        {
            if (strike == null) throw new ArgumentNullException(nameof(strike));

            strike.Id = _nextStrikeId++;
            _scheduledStrikes.Add(strike);
        }

        /// <summary>새 구역(FieldZone)에 붙일 번호.</summary>
        internal int NextZoneId()
        {
            return _nextZoneId++;
        }

        /// <summary>스냅샷 복원용: Id 가 이미 정해진 유닛을 그대로 넣는다.</summary>
        internal void RestoreUnit(Unit unit)
        {
            GetPlayer(unit.Team).AddUnit(unit);
            _nextUnitId = Math.Max(_nextUnitId, unit.Id + 1);
        }

        /// <summary>스냅샷 복원용: Id 가 이미 정해진 예약 포격을 그대로 넣는다.</summary>
        internal void RestoreScheduledStrike(ScheduledStrike strike)
        {
            _scheduledStrikes.Add(strike);
            _nextStrikeId = Math.Max(_nextStrikeId, strike.Id + 1);
        }

        /// <summary>스냅샷 복원용: 다음 구역 번호가 이미 쓴 번호와 겹치지 않게 한다.</summary>
        internal void ReserveZoneId(int zoneId)
        {
            _nextZoneId = Math.Max(_nextZoneId, zoneId + 1);
        }

        internal bool RemoveScheduledStrike(ScheduledStrike strike)
        {
            return _scheduledStrikes.Remove(strike);
        }

        internal bool RemoveDamageInterceptor(IDamageInterceptor interceptor)
        {
            return _damageInterceptors.Remove(interceptor);
        }

        /// <summary>맵의 점령 칸(최대 1칸)으로 점령 상태를 만든다. 규칙이 없으면 비활성.</summary>
        private static CaptureState CreateCapture(Board board, CaptureRuleData rule)
        {
            List<Position> tiles = board.AllCells().Where(cell => cell.IsCaptureTile).Select(cell => cell.Position).ToList();
            if (tiles.Count > 1)
                throw new InvalidOperationException($"점령 칸은 맵에 최대 1칸: {string.Join(", ", tiles)}");

            Position? tile = tiles.Count == 1 ? tiles[0] : null;

            return rule == null
                ? new CaptureState(tile, 0, active: false)
                : new CaptureState(tile, rule.RequiredTurnStartCount, rule.ActiveFromStart);
        }

        /// <summary>
        /// 게임 시작 시 AP 는 StartAp 만 적용한다(후공은 + SecondPlayerStartBonus, 최대치까지). 회복은 각 플레이어의 다음 턴부터.
        /// </summary>
        private static PlayerState CreatePlayer(Team team, ApRuleData apRule, Team firstTeam)
        {
            int start = apRule.StartAp + (team == firstTeam ? 0 : apRule.SecondPlayerStartBonus);
            var ap = new ApPool(apRule.MaxAp, Math.Min(apRule.MaxAp, start));
            return new PlayerState(team, ap);
        }
    }
}
