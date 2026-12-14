using System.Collections.Generic;
using System.Linq;
using MiniChess.Core.Common;

namespace MiniChess.Core.State
{
    /// <summary>피로도 안전지대 구역 하나. 턴 종료에 이 칸들 위에 있는 유닛은 피로도를 받지 않는다. 값은 바뀌지 않는다.</summary>
    public class SafeZone
    {
        /// <summary>구역 중심(모양의 기준점).</summary>
        public Position Center { get; }

        /// <summary>구역 칸(보드 안의 벽 아닌 칸).</summary>
        public IReadOnlyList<Position> Cells { get; }

        public SafeZone(Position center, IEnumerable<Position> cells)
        {
            Center = center;
            Cells = cells.ToList();
        }

        public bool Contains(Position position)
        {
            foreach (Position cell in Cells)
            {
                if (cell == position)
                    return true;
            }

            return false;
        }
    }
}
