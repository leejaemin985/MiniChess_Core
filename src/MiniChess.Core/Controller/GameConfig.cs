using System.Collections.Generic;
using MiniChess.Core.Data;
using MiniChess.Core.Skills;

namespace MiniChess.Core.Controller
{
    /// <summary>경기 생성에 필요한 데이터 묶음.</summary>
    public class GameConfig
    {
        public GameRuleData Rules { get; set; }
        public MapData Map { get; set; }

        /// <summary>경기에 등록할 캐릭터. 설정이 빠진 캐릭터도 넣을 수 있으나 배치하면 CharacterNotConfigured 로 거절된다.</summary>
        public IReadOnlyList<CharacterDefinition> Characters { get; set; }

        /// <summary>캐릭터들이 쓰는 스킬 정의.</summary>
        public SkillCatalog Skills { get; set; }

        /// <summary>고를 수 있는 스펠 Id. null 이면 스펠 규칙에 있는 전부. 모르는 Id 는 무시한다.</summary>
        public IReadOnlyCollection<string> SpellIds { get; set; }

        /// <summary>
        /// 무작위 값(점령 보상 등)의 시드. 비우면 GameRandom.NewSeed 로 새로 만든다.
        /// 실제 쓴 값은 GameState.Seed 에 남으며, 같은 시드와 같은 요청 순서면 같은 경기가 재현된다.
        /// </summary>
        public long? Seed { get; set; }
    }
}
