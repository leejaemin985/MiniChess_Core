using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using MiniChess.Core.Capture;
using MiniChess.Core.Characters;
using MiniChess.Core.Controller;
using MiniChess.Core.Data;
using MiniChess.Core.Presets;
using MiniChess.Core.Skills;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace MiniChess.Protocol
{
    /// <summary>
    /// 한 경기가 쓰는 수치 전부(캐릭터 능력치, 스킬, 규칙과 스펠). 바뀌지 않는 값이고, 내용이 같으면 Hash 도 같다.
    /// 서버는 프리셋(Preset)에 게시 파일의 바꿀 수치를 얹어(TryChange) 만들고, 해시만 알린다(ContentRelease.BalanceHash).
    /// 클라이언트는 그 해시의 것이 없을 때만 내용(Text)을 받아 읽는다(Read).
    /// 맵, 팀 인원, 선공 팀, 점령 보상의 종류는 화면이나 코드와 묶여 있어 들어 있지 않다.
    /// 수치의 이름(경로)은 스킬이면 "Warrior.Smash.Damage", 능력치면 "Characters.WARRIOR.MaxHp", 규칙과 스펠이면 "Rules.Ap.MaxAp" 모양이다.
    /// </summary>
    public sealed class GameBalance
    {
        private const string SkillRoot = nameof(Values.Skills) + ".";
        private static readonly string[] OtherRoots = { nameof(Values.Characters) + ".", nameof(Values.Rules) + "." };

        /// <summary>바꿀 수 있는 가장 큰 수. 자릿수를 잘못 적은 값을 막는다.</summary>
        private const int MaxNumber = 999;

        private static readonly Lazy<GameBalance> LazyPreset = new Lazy<GameBalance>(() => new GameBalance(Values.FromPreset()));

        private readonly JObject _tree;

        private GameBalance(Values values)
        {
            Text = ProtocolJson.Canonical(values);
            Hash = ContentAssets.HashOf(Encoding.UTF8.GetBytes(Text));
            _tree = JObject.Parse(Text);
        }

        /// <summary>이 빌드의 프리셋(PrototypeTestPreset) 수치.</summary>
        public static GameBalance Preset => LazyPreset.Value;

        /// <summary>내용(속성 이름 순으로 정렬한 JSON). 서버가 이 글자 그대로 보낸다.</summary>
        public string Text { get; }

        /// <summary>Text 의 SHA-256(소문자 16진수).</summary>
        public string Hash { get; }

        /// <summary>받은 내용을 읽는다. 형식이 틀리거나 이 빌드의 것과 항목이 다르거나 경기를 만들 수 없으면 null.</summary>
        public static GameBalance Read(string text)
        {
            Values values = string.IsNullOrEmpty(text) ? null : ProtocolJson.DecodeBody<Values>(text);
            if (values?.Characters == null || values.Skills == null || values.Rules == null)
                return null;

            var balance = new GameBalance(values);
            return balance.Paths().SequenceEqual(Preset.Paths()) && balance.FindProblem() == null ? balance : null;
        }

        /// <summary>
        /// 이름마다 값을 바꾼 새 수치를 만든다. 하나라도 쓸 수 없으면(없는 이름, 다른 형식, 범위 밖) false 와 이유들.
        /// 수는 0~999 이고, 0 은 비용(Cost)과 피해(Damage), 원래 0 인 값에만 쓸 수 있다(기간, 거리, 체력이 0 이면 규칙이 성립하지 않는다).
        /// </summary>
        public bool TryChange(JObject changes, out GameBalance changed, out IReadOnlyList<string> problems)
        {
            changed = this;
            var found = new List<string>();
            problems = found;
            if (changes == null || changes.Count == 0)
                return true;

            var tree = (JObject)_tree.DeepClone();
            foreach (JProperty change in changes.Properties())
            {
                JToken old = FindLeaf(tree, change.Name);
                string problem = old == null ? "모르는 수치" : ChangeProblem(change.Name, old, change.Value);
                if (problem == null)
                    old.Replace(change.Value.DeepClone());
                else
                    found.Add($"{change.Name}: {problem}");
            }

            if (found.Count > 0)
                return false;

            Values values = ProtocolJson.DecodeBody<Values>(tree.ToString(Formatting.None));
            var result = values == null ? null : new GameBalance(values);
            string unusable = result == null ? "목록에 쓸 수 없는 값이 있음" : result.FindProblem();
            if (unusable != null)
            {
                found.Add($"바꾼 수치로 경기를 만들 수 없음: {unusable}");
                return false;
            }

            changed = result;
            return true;
        }

        /// <summary>그 이름의 값을 글자로. 없는 이름이면 null. 화면 설명문이 쓴다.</summary>
        public string Find(string path) => (FindLeaf(_tree, path) as JValue)?.ToString();

        /// <summary>수치의 이름 전부. 이것이 다르면 두 빌드의 규칙 코드가 다르다(OnlineMatch.ConfigHash).</summary>
        public IReadOnlyList<string> Paths()
        {
            return _tree.Descendants()
                .Where(token => token is JArray || (token is JValue && !(token.Parent is JArray)))
                .Select(token => token.Path)
                .ToList();
        }

        public GameRuleData CreateRules()
        {
            RuleValues values = CreateValues().Rules;
            GameRuleData rules = PrototypeTestPreset.CreateRules();
            rules.Ap = values.Ap;
            rules.ActionCost = values.ActionCost;
            rules.Match.MaxTurns = values.MaxTurns;
            rules.Capture.RequiredTurnStartCount = values.Capture.RequiredTurnStartCount;
            rules.Capture.ActiveFromStart = values.Capture.ActiveFromStart;
            rules.Capture.RewardPool = rules.Capture.RewardPool
                .Select(reward => reward is ShieldReward ? new ShieldReward(values.Capture.ShieldAmount, values.Capture.ShieldRegenerates) : reward)
                .ToList();
            rules.Fatigue = values.Fatigue;
            rules.Token = values.Token;
            rules.Spell = values.Spell;
            return rules;
        }

        public List<CharacterDefinition> CreateCharacters()
        {
            Dictionary<string, CharacterValues> values = CreateValues().Characters;
            List<CharacterDefinition> characters = PieceModules.CreateDefinitions();
            foreach (CharacterDefinition character in characters)
                values[character.Id].ApplyTo(character);
            return characters;
        }

        public SkillCatalog CreateSkills() => PieceModules.CreateSkillCatalog(CreateValues().Skills);

        private Values CreateValues() => ProtocolJson.DecodeBody<Values>(Text);

        /// <summary>이 수치로 경기를 만들 수 없는 이유. 만들 수 있으면 null.</summary>
        private string FindProblem()
        {
            try
            {
                SkillCatalog skills = CreateSkills();
                GameController.Create(new GameConfig { Rules = CreateRules(), Map = PrototypeTestPreset.CreateTestMap(), Characters = CreateCharacters(), Skills = skills, Seed = 1 });
                List<string> missing = skills.All.Where(skill => !skill.IsConfigured).Select(skill => skill.Id)
                    .Except(PrototypeTestPreset.CreateSkills().All.Where(skill => !skill.IsConfigured).Select(skill => skill.Id))
                    .ToList();
                return missing.Count == 0 ? null : $"설정이 빠진 스킬 {string.Join(", ", missing)}";
            }
            catch (Exception exception) when (exception is ArgumentException || exception is GameConfigException || exception is InvalidOperationException
                || exception is NullReferenceException || exception is KeyNotFoundException)
            {
                return exception.Message;
            }
        }

        private static string ChangeProblem(string path, JToken old, JToken value)
        {
            if (old.Type != value.Type)
                return $"형식이 다름 '{value.ToString(Formatting.None)}', 지금 값 '{old.ToString(Formatting.None)}'";
            if (value.Type != JTokenType.Integer)
                return null;

            bool allowsZero = (int)old == 0 || path.Contains("Cost") || path.Contains("Damage");
            int min = allowsZero ? 0 : 1;
            var number = (JValue)value;
            return number.CompareTo(new JValue(min)) < 0 || number.CompareTo(new JValue(MaxNumber)) > 0
                ? $"{min}~{MaxNumber} 이 아님 '{value}'"
                : null;
        }

        /// <summary>그 이름의 값(수, 참거짓, 목록). 없거나 값이 아니라 묶음이면 null.</summary>
        private static JToken FindLeaf(JObject tree, string path)
        {
            string full = OtherRoots.Any(root => path.StartsWith(root, StringComparison.Ordinal)) ? path : SkillRoot + path;
            JToken token = tree;
            foreach (string name in full.Split('.'))
                token = (token as JObject)?[name];
            return token is JObject ? null : token;
        }

        /// <summary>내용의 모양.</summary>
        private sealed class Values
        {
            public Dictionary<string, CharacterValues> Characters { get; set; }
            public SkillTuning Skills { get; set; }
            public RuleValues Rules { get; set; }

            public static Values FromPreset()
            {
                GameRuleData rules = PrototypeTestPreset.CreateRules();
                ShieldReward shield = rules.Capture.RewardPool.OfType<ShieldReward>().First();
                return new Values
                {
                    Characters = PrototypeTestPreset.CreateCharacters().ToDictionary(character => character.Id, CharacterValues.Of),
                    Skills = PrototypeTestPreset.CreateSkillTuning(),
                    Rules = new RuleValues
                    {
                        Ap = rules.Ap,
                        ActionCost = rules.ActionCost,
                        MaxTurns = rules.Match.MaxTurns,
                        Capture = new CaptureValues
                        {
                            RequiredTurnStartCount = rules.Capture.RequiredTurnStartCount,
                            ActiveFromStart = rules.Capture.ActiveFromStart,
                            ShieldAmount = shield.Amount,
                            ShieldRegenerates = shield.Regenerates,
                        },
                        Fatigue = rules.Fatigue,
                        Token = rules.Token,
                        Spell = rules.Spell,
                    },
                };
            }
        }

        private sealed class CharacterValues
        {
            public int? MaxHp { get; set; }
            public int? Attack { get; set; }
            public int? AttackRange { get; set; }
            public int MoveCostMultiplier { get; set; }

            public static CharacterValues Of(CharacterDefinition character) => new CharacterValues
            {
                MaxHp = character.MaxHp,
                Attack = character.Attack,
                AttackRange = character.AttackRange,
                MoveCostMultiplier = character.MoveCostMultiplier,
            };

            public void ApplyTo(CharacterDefinition character)
            {
                character.MaxHp = MaxHp;
                character.Attack = Attack;
                character.AttackRange = AttackRange;
                character.MoveCostMultiplier = MoveCostMultiplier;
            }
        }

        private sealed class RuleValues
        {
            public ApRuleData Ap { get; set; }
            public ActionCostData ActionCost { get; set; }
            public int MaxTurns { get; set; }
            public CaptureValues Capture { get; set; }
            public FatigueRuleData Fatigue { get; set; }
            public TokenRuleData Token { get; set; }
            public SpellRuleData Spell { get; set; }
        }

        private sealed class CaptureValues
        {
            public int RequiredTurnStartCount { get; set; }
            public bool ActiveFromStart { get; set; }
            public int ShieldAmount { get; set; }
            public bool ShieldRegenerates { get; set; }
        }
    }
}
