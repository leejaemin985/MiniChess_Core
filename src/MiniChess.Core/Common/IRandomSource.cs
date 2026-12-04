using System;
using System.Buffers.Binary;
using System.Security.Cryptography;

namespace MiniChess.Core.Common
{
    /// <summary>게임 규칙이 쓰는 무작위 값의 출처. 테스트에서 결과를 고정할 수 있도록 분리한다.</summary>
    public interface IRandomSource
    {
        /// <summary>0 이상 maxExclusive 미만의 정수.</summary>
        int Next(int maxExclusive);
    }

    /// <summary>
    /// 경기 시드를 만드는 곳. 시드는 경기마다 새로 만들고, 경기는 그 시드로 자기 무작위 흐름(SeededRandomSource)을 만들어 끝까지 쓴다.
    /// 흐름은 경기끼리 나눠 쓰지 않는다. 서버는 여러 경기를 동시에 돌리고 봇은 경기를 복사해 수를 읽으므로,
    /// 나눠 쓰면 한 경기의 결과가 다른 경기나 복사본의 진행에 따라 달라져 시드로 재현할 수 없다.
    /// </summary>
    public static class GameRandom
    {
        /// <summary>새 경기 시드. 암호학적 난수라 다른 경기의 시드나 생성 시각으로 짐작할 수 없다.</summary>
        public static long NewSeed()
        {
            var bytes = new byte[8];
            using (RandomNumberGenerator generator = RandomNumberGenerator.Create())
                generator.GetBytes(bytes);
            return BinaryPrimitives.ReadInt64LittleEndian(bytes);
        }
    }

    /// <summary>
    /// 시드로 정해지는 무작위 흐름. n 번째 값은 SHA-256(시드, n) 에서 나온다. 같은 시드면 같은 값이 같은 순서로 나온다.
    /// 나온 값으로 시드를 되짚을 수 없고 64비트 시드를 모두 대입해 볼 수도 없어서, 코어 코드가 공개되어 있어도
    /// 지금까지 나온 결과(토큰 위치, 점령 보상)로 앞으로 나올 값을 알 수 없다.
    /// </summary>
    public sealed class SeededRandomSource : IRandomSource
    {
        private readonly byte[] _input = new byte[16];
        private long _count;

        // 처음 뽑을 때 만든다. 봇은 경기를 많이 복사하는데, 복사본 대부분은 무작위를 쓰지 않는다.
        private SHA256 _sha;

        public SeededRandomSource(long seed)
        {
            BinaryPrimitives.WriteInt64LittleEndian(_input.AsSpan(0, 8), seed);
        }

        public int Next(int maxExclusive)
        {
            if (maxExclusive < 0)
                throw new ArgumentOutOfRangeException(nameof(maxExclusive), maxExclusive, "0 이상이어야 함");

            BinaryPrimitives.WriteInt64LittleEndian(_input.AsSpan(8, 8), _count++);
            _sha ??= SHA256.Create();
            byte[] hash = _sha.ComputeHash(_input);

            if (maxExclusive == 0)
                return 0;

            // 64비트 값을 나머지로 줄인다. maxExclusive 가 작아(보드 칸 수, 보상 수) 치우침은 무시할 만하다.
            ulong value = BinaryPrimitives.ReadUInt64LittleEndian(hash);
            return (int)(value % (ulong)maxExclusive);
        }
    }
}
