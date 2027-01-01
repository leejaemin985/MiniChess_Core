using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;

namespace MiniChess.Protocol
{
    /// <summary>
    /// 한 플랫폼의 클라이언트가 지금 써야 할 자원(그림, 모델, 맵)의 목록 파일. 목록 파일에는 자원 묶음의 이름과 해시가 들어 있고, 묶음은 목록 파일과 같은 곳에 있다.
    /// 클라이언트는 가진 것과 해시가 다르면 목록을 새로 받아, 거기 있는 묶음 중 없는 것만 받는다. 자원은 판정과 무관해서 경기하는 두 쪽이 달라도 된다.
    /// </summary>
    public class ContentAssets
    {
        /// <summary>자원을 만든 플랫폼(Windows, WebGL 등 클라이언트가 쓰는 이름).</summary>
        public string Platform { get; set; }

        /// <summary>자원 호환 번호. 클라이언트는 자기 번호와 같은 것만 쓴다(옛 앱이 읽을 수 없는 자원을 받지 않게).</summary>
        public int Compatibility { get; set; }

        /// <summary>목록 파일의 전체 주소(http, https).</summary>
        public string CatalogUrl { get; set; }

        /// <summary>목록 파일의 해시(HashOf).</summary>
        public string CatalogHash { get; set; }

        /// <summary>내용의 SHA-256(소문자 16진수 64자).</summary>
        public static string HashOf(byte[] content)
        {
            using (SHA256 sha = SHA256.Create())
                return string.Concat(sha.ComputeHash(content).Select(part => part.ToString("x2")));
        }

        /// <summary>HashOf 가 내는 모양인지(소문자 16진수 64자).</summary>
        public static bool IsHash(string text)
        {
            return text != null && text.Length == 64 && text.All(c => (c >= '0' && c <= '9') || (c >= 'a' && c <= 'f'));
        }

        /// <summary>같은 목록 파일인지. 둘 다 null 이어도 같다.</summary>
        public static bool AreSame(ContentAssets a, ContentAssets b)
        {
            return a == null || b == null ? a == b : a.CatalogHash == b.CatalogHash && a.CatalogUrl == b.CatalogUrl;
        }

        /// <summary>쓸 수 없는 이유들. 쓸 수 있으면 빈 목록.</summary>
        internal IEnumerable<string> FindProblems()
        {
            string name = $"자원({Platform} {Compatibility})";
            if (string.IsNullOrEmpty(Platform))
                yield return $"{name}: Platform 이 없음";
            if (!Uri.TryCreate(CatalogUrl, UriKind.Absolute, out Uri url) || (url.Scheme != Uri.UriSchemeHttp && url.Scheme != Uri.UriSchemeHttps))
                yield return $"{name}: CatalogUrl 이 http(s) 전체 주소가 아님 '{CatalogUrl}'";
            if (!IsHash(CatalogHash))
                yield return $"{name}: CatalogHash 가 SHA-256 이 아님 '{CatalogHash}'";
        }
    }
}
