using System;
using System.Collections.Generic;
using System.Linq;
using MiniChess.Core.Actions;
using MiniChess.Core.Characters;
using MiniChess.Core.Common;
using MiniChess.Core.Controller;
using MiniChess.Core.Data;
using MiniChess.Core.Presets;
using MiniChess.Core.Snapshots;
using MiniChess.Core.Spells;

namespace MiniChess.Protocol
{
    /// <summary>
    /// 온라인 경기의 설정. 서버는 Create 로 경기를 만들고, 클라이언트는 같은 설정과 서버가 보낸 스냅샷으로 Restore 한다.
    /// 두 쪽이 같은 설정인지는 참가할 때 ConfigHash 로 확인한다.
    /// 수치는 서버가 정한 것(ContentRelease.Balance)이고, 정하지 않았으면 플레이 테스트 프리셋(PrototypeTestPreset)이다. 맵은 프리셋이다.
    /// </summary>
    public static class OnlineMatch
    {
        /// <summary>한 턴의 제한 시간(초). 다 되면 서버가 그 팀의 턴을 끝낸다.</summary>
        public const int TurnTimeSeconds = 120;

        /// <summary>편성 단계의 제한 시간(초). 다 되면 서버가 아직 고르지 않은 팀의 편성을 무작위로 정한다(RandomLineup).</summary>
        public const int LineupTimeSeconds = 60;

        /// <summary>배치 단계의 제한 시간(초). 다 되면 서버가 아직 배치하지 않은 팀을 무작위로 배치한다(RandomPlacement).</summary>
        public const int SetupTimeSeconds = 45;

        /// <summary>
        /// 무작위 편성: 쓸 수 있는 캐릭터 중 서로 다른 캐릭터와 스펠 하나를 무작위로 고른다.
        /// random 은 경기의 무작위 흐름과 따로 둔다. 같은 흐름을 쓰면 편성과 배치 결과로 이후 토큰 위치와 점령 보상을 짐작할 수 있다.
        /// </summary>
        public static SelectLineupRequest RandomLineup(GameController game, Team team, IRandomSource random)
        {
            if (random == null) throw new ArgumentNullException(nameof(random));

            int count = game.State.Rules.Match.UnitsPerTeam;
            List<string> lineup = Shuffle(game.GetCharacters().Where(character => character.GetMissingFields().Count == 0), random)
                .Take(count)
                .Select(character => character.Id)
                .ToList();
            if (lineup.Count < count)
                throw new InvalidOperationException($"{team} 무작위 편성 불가: 캐릭터 {lineup.Count}, 필요 {count}");

            IReadOnlyList<SpellDefinition> spells = game.GetSpells();
            string spellId = spells.Count == 0 ? null : spells[random.Next(spells.Count)].Id;
            return new SelectLineupRequest(team, lineup, spellId);
        }

        /// <summary>무작위 배치: 그 팀이 편성한 캐릭터를 무작위 시작 칸에 둔다. random 은 RandomLineup 과 같은 이유로 따로 둔다.</summary>
        public static PlaceUnitsRequest RandomPlacement(GameController game, Team team, IRandomSource random)
        {
            if (random == null) throw new ArgumentNullException(nameof(random));

            IReadOnlyList<string> lineup = game.State.GetPlayer(team).Lineup;
            List<Position> cells = Shuffle(game.GetPlacementCells(team), random);
            if (cells.Count < lineup.Count)
                throw new InvalidOperationException($"{team} 무작위 배치 불가: 시작 칸 {cells.Count}, 필요 {lineup.Count}");

            return new PlaceUnitsRequest(team, lineup.Select((id, i) => new UnitPlacement(id, cells[i])).ToList());
        }

        private static List<T> Shuffle<T>(IEnumerable<T> items, IRandomSource random)
        {
            List<T> list = items.ToList();
            for (int i = list.Count - 1; i > 0; i--)
            {
                int j = random.Next(i + 1);
                (list[i], list[j]) = (list[j], list[i]);
            }

            return list;
        }

        /// <summary>이 빌드에 든 것을 모두 켠 설정.</summary>
        public static GameConfig CreateConfig(long? seed = null) => CreateConfig(null, seed);

        /// <summary>경기 설정. content 에 켜진 캐릭터와 스펠만 넣고 그 수치를 쓴다. null 이면 전부와 프리셋 수치.</summary>
        /// <exception cref="ArgumentException">content 가 알리는 수치(BalanceHash)를 채우지 않았다(ContentRelease.Balance). 다른 수치로 경기를 만들지 않는다.</exception>
        public static GameConfig CreateConfig(ContentRelease content, long? seed = null)
        {
            GameBalance balance = content?.Balance ?? GameBalance.Preset;
            if (content?.BalanceHash != null && content.BalanceHash != balance.Hash)
                throw new ArgumentException($"경기의 수치 {content.BalanceHash} 를 가지고 있지 않음(가진 것 {balance.Hash})", nameof(content));

            return new GameConfig
            {
                Rules = balance.CreateRules(),
                Map = PrototypeTestPreset.CreateTestMap(),
                Characters = balance.CreateCharacters().Where(character => content == null || content.Characters.Contains(character.Id)).ToList(),
                SpellIds = content?.Spells,
                Skills = balance.CreateSkills(),
                Seed = seed,
            };
        }

        /// <summary>
        /// 경기 설정의 지문. 두 빌드의 맵, 캐릭터와 스킬의 구성, 수치의 항목(GameBalance.Paths)이 같은지 본다.
        /// 수치의 값과 켜고 끈 콘텐츠는 넣지 않는다. 서버가 경기마다 알려 주므로(ContentRelease) 빌드의 프리셋 값이 달라도 같이 경기할 수 있다.
        /// 그 밖의 코드(규칙 로직)가 바뀐 경우는 ProtocolInfo.Version 으로 막는다.
        /// </summary>
        public static string ConfigHash()
        {
            GameRuleData rules = PrototypeTestPreset.CreateRules();
            return ProtocolJson.Fingerprint(new
            {
                rules.Match.UnitsPerTeam,
                rules.Match.FirstTeam,
                CaptureRewards = rules.Capture.RewardPool.Select(reward => reward.Id),
                Map = PrototypeTestPreset.CreateTestMap(),
                Characters = PieceModules.CreateDefinitions(),
                Balance = GameBalance.Preset.Paths(),
            });
        }

        /// <summary>서버의 경기. content 에 켜진 캐릭터와 스펠만 쓴다.</summary>
        public static GameController Create(ContentRelease content, long seed)
        {
            return GameController.Create(CreateConfig(content, seed));
        }

        /// <summary>이 빌드에 든 것을 모두 켠 경기.</summary>
        public static GameController Create(long seed) => Create(null, seed);

        /// <summary>클라이언트의 경기: 서버가 보낸 스냅샷으로 다시 만든다(표시/조회 전용).</summary>
        public static GameController Restore(GameConfig config, GameSnapshot snapshot)
        {
            return GameController.Restore(config, snapshot);
        }
    }
}
