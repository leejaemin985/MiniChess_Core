using System.Text.RegularExpressions;
using Xunit;

namespace MiniChess.Core.Tests
{
    /// <summary>
    /// 주석 규칙(README 7장) 중 기계적으로 찾을 수 있는 것: 출처와 확정 여부 표기, 명세 절 번호.
    /// 이런 기록은 GAME_DESIGN.md 에 둔다. src 와 tests 의 .cs 파일을 검사한다(이 파일은 검사 문구가 있어 뺀다).
    /// </summary>
    public class CommentRuleTests
    {
        private static readonly Regex Forbidden = new(@"사용자 확정|기획 확정|기획 제안|명세 ?\d|\[(가정|확정|설계안|명세)\]|\[TBD");

        [Fact]
        public void SourceFiles_HaveNoProvenanceMarkersOrSpecNumbers()
        {
            string root = RepositoryRoot();
            var found = new List<string>();

            foreach (string folder in new[] { "src", "tests" })
            {
                foreach (string file in Directory.EnumerateFiles(Path.Combine(root, folder), "*.cs", SearchOption.AllDirectories))
                {
                    if (Path.GetFileName(file) == nameof(CommentRuleTests) + ".cs")
                        continue;

                    string[] lines = File.ReadAllLines(file);
                    for (int i = 0; i < lines.Length; i++)
                    {
                        if (Forbidden.IsMatch(lines[i]))
                            found.Add($"{Path.GetRelativePath(root, file)}:{i + 1}: {lines[i].Trim()}");
                    }
                }
            }

            Assert.True(found.Count == 0, "출처/확정 표기나 명세 번호가 있다. 이런 기록은 GAME_DESIGN.md 에 둔다(README 7장).\n" + string.Join("\n", found));
        }

        /// <summary>테스트 실행 폴더(.artifacts/bin/...)에서 위로 올라가며 MiniChess.sln 이 있는 폴더를 찾는다.</summary>
        private static string RepositoryRoot()
        {
            for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory != null; directory = directory.Parent)
            {
                if (File.Exists(Path.Combine(directory.FullName, "MiniChess.sln")))
                    return directory.FullName;
            }

            throw new InvalidOperationException("MiniChess.sln 이 있는 저장소 루트를 찾지 못했다.");
        }
    }
}
