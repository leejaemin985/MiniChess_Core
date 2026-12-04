using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;

namespace MiniChess.Core.Events
{
    /// <summary>경기 전체의 이벤트 기록. 추가만 가능하다.</summary>
    public class GameEventLog
    {
        private readonly List<GameEvent> _events = new List<GameEvent>();
        private readonly ReadOnlyCollection<GameEvent> _all;

        public GameEventLog()
        {
            _all = _events.AsReadOnly();
        }

        public int Count => _events.Count;

        /// <summary>읽기 전용 보기. 내부 목록을 그대로 내주면 List 로 바꿔 고칠 수 있다.</summary>
        public IReadOnlyList<GameEvent> All => _all;

        internal void Record(GameEvent gameEvent)
        {
            if (gameEvent == null) throw new ArgumentNullException(nameof(gameEvent));

            gameEvent.Sequence = _events.Count;
            _events.Add(gameEvent);
        }

        /// <summary>startIndex 부터 끝까지의 이벤트(한 행동이 만든 이벤트를 잘라낼 때 사용).</summary>
        public IReadOnlyList<GameEvent> Since(int startIndex)
        {
            if (startIndex < 0 || startIndex > _events.Count)
                throw new ArgumentOutOfRangeException(nameof(startIndex));

            return _events.GetRange(startIndex, _events.Count - startIndex);
        }
    }
}
