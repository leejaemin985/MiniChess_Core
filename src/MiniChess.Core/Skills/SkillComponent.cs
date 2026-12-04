using System.Collections.Generic;

namespace MiniChess.Core.Skills
{
    /// <summary>
    /// 스킬을 구성하는 부품(지정 규칙/범위/효과/조건)의 공통 기반.
    /// 설정하지 않은 필수 수치는 null 이고, CollectConfigIssues 로 보고한다(그 스킬은 설정 누락으로 쓸 수 없다).
    /// </summary>
    public abstract class SkillComponent
    {
        /// <summary>비어 있는 필수 설정을 issues 에 추가한다. path 는 보고용 위치(예: "WARRIOR_SMASH.Effects[0]").</summary>
        public virtual void CollectConfigIssues(string path, List<string> issues) { }

        /// <summary>
        /// value 가 null 이면 "{path}.{field} 미설정", 음수면 "{path}.{field} 음수" 를 issues 에 추가한다. 설정 오류 보고 형식의 단일 출처.
        /// 스킬 수치는 모두 0 이상이다(0 은 "없음"). 음수를 그대로 두면 검사를 통과한 뒤 실행 도중에 예외가 난다.
        /// </summary>
        internal static void Require(object value, string path, string field, List<string> issues)
        {
            if (value == null)
                issues.Add($"{path}.{field} 미설정");
            else if (value is int number && number < 0)
                issues.Add($"{path}.{field} 음수({number})");
        }
    }
}
