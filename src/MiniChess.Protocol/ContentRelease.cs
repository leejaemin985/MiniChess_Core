using System.Collections.Generic;
using System.Linq;
using MiniChess.Core.Presets;
using MiniChess.Core.Spells;
using Newtonsoft.Json;

namespace MiniChess.Protocol
{
    /// <summary>
    /// 게시된 콘텐츠: 지금 켜진 캐릭터와 스펠, 경기의 수치(BalanceHash), 클라이언트가 써야 할 자원(Assets). 서버가 정하고, 여기에 없는 것은 경기에 등록되지 않아 고를 수도 보이지도 않는다(OnlineMatch.CreateConfig).
    /// 로비에서는 HTTP(ProtocolInfo.ContentPath)로 지금 것을 받고, 경기는 시작할 때의 것을 끝까지 쓴다(MatchStartedMessage.Content).
    /// </summary>
    public class ContentRelease
    {
        private GameBalance _balance;

        /// <summary>게시 번호. 내용을 바꿀 때마다 올린다. 서버의 게시가 아니라 빌드에 든 전부(All)면 0.</summary>
        public int Number { get; set; }

        /// <summary>켜진 캐릭터 Id.</summary>
        public List<string> Characters { get; set; }

        /// <summary>켜진 스펠 Id. 비어 있으면 스펠 없이 경기한다.</summary>
        public List<string> Spells { get; set; }

        /// <summary>경기가 쓰는 수치의 해시(GameBalance.Hash). 같은 해시의 수치를 가진 쪽은 받지 않아도 되고, 없으면 ProtocolInfo.BalancePath 에서 받는다.</summary>
        public string BalanceHash { get; set; }

        /// <summary>BalanceHash 의 수치. 메시지에는 싣지 않으므로 받은 쪽이 해시로 찾아 채운다. 채우면 BalanceHash 도 맞춘다.</summary>
        [JsonIgnore]
        public GameBalance Balance
        {
            get => _balance;
            set
            {
                _balance = value;
                if (value != null)
                    BalanceHash = value.Hash;
            }
        }

        /// <summary>플랫폼과 호환 번호마다 지금 써야 할 자원. 없거나 맞는 것이 없으면 클라이언트는 앱에 든 자원을 쓴다.</summary>
        public List<ContentAssets> Assets { get; set; }

        /// <summary>이 빌드에 든 캐릭터와 스펠을 모두 켜고 프리셋 수치를 쓰는 것.</summary>
        public static ContentRelease All()
        {
            return new ContentRelease
            {
                Characters = PrototypeTestPreset.CreateCharacters().Select(character => character.Id).ToList(),
                Spells = SpellCatalog.Create(PrototypeTestPreset.CreateSpellRules()).All.Select(spell => spell.Id).ToList(),
                Balance = GameBalance.Preset,
            };
        }

        /// <summary>이 내용을 쓸 수 없는 이유들(빠진 목록, 이 빌드에 없는 Id, 중복, 편성할 캐릭터 부족, 수치 해시 없음, 잘못된 자원 정보). 쓸 수 있으면 빈 목록.</summary>
        public IReadOnlyList<string> FindProblems()
        {
            if (Characters == null || Spells == null)
                return new[] { "Characters 나 Spells 가 없음" };

            ContentRelease known = All();
            var problems = new List<string>();
            problems.AddRange(Characters.Except(known.Characters).Select(id => $"모르는 캐릭터 '{id}'"));
            problems.AddRange(Spells.Except(known.Spells).Select(id => $"모르는 스펠 '{id}'"));
            problems.AddRange(Characters.Concat(Spells).GroupBy(id => id).Where(group => group.Count() > 1).Select(group => $"중복 '{group.Key}'"));

            int usable = PrototypeTestPreset.CreateCharacters().Count(character => Characters.Contains(character.Id) && character.GetMissingFields().Count == 0);
            int required = PrototypeTestPreset.CreateRules().Match.UnitsPerTeam;
            if (usable < required)
                problems.Add($"편성할 캐릭터 부족: {usable}, 필요 {required}");

            if (!ContentAssets.IsHash(BalanceHash))
                problems.Add($"BalanceHash 가 SHA-256 이 아님 '{BalanceHash}'");

            List<ContentAssets> assets = Assets ?? new List<ContentAssets>();
            if (assets.Contains(null))
                problems.Add("Assets 에 빈 항목이 있음");
            assets = assets.Where(item => item != null).ToList();
            problems.AddRange(assets.SelectMany(item => item.FindProblems()));
            problems.AddRange(assets.GroupBy(item => (item.Platform, item.Compatibility)).Where(group => group.Count() > 1).Select(group => $"중복 자원 '{group.Key.Platform} {group.Key.Compatibility}'"));
            return problems;
        }

        /// <summary>그 플랫폼과 호환 번호의 클라이언트가 써야 할 자원. 없으면 null(앱에 든 것을 쓴다).</summary>
        public ContentAssets FindAssets(string platform, int compatibility)
        {
            return Assets?.Find(item => item.Platform == platform && item.Compatibility == compatibility);
        }

        /// <summary>켜진 것과 수치가 같은지(번호, 순서, 자원은 보지 않는다).</summary>
        public bool HasSameContent(ContentRelease other)
        {
            return other != null && BalanceHash == other.BalanceHash && new HashSet<string>(Characters).SetEquals(other.Characters) && new HashSet<string>(Spells).SetEquals(other.Spells);
        }
    }
}
