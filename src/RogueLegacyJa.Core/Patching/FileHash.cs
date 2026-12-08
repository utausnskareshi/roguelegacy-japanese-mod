using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace RogueLegacyJa.Core.Patching
{
    /// <summary>
    /// SHA-256 によるファイル内容の識別。値は大文字の 16 進数 64 文字で扱う。
    /// </summary>
    internal static class FileHash
    {
        /// <summary>バイト列の SHA-256 を返す。</summary>
        public static string OfBytes(byte[] data)
        {
            if (data == null)
            {
                throw new ArgumentNullException(nameof(data));
            }

            using (SHA256 sha = SHA256.Create())
            {
                return ToHex(sha.ComputeHash(data));
            }
        }

        /// <summary>ファイルの SHA-256 を返す（ファイル全体をメモリーに読み込まずに計算する）。</summary>
        public static string OfFile(string path)
        {
            using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, FileOptions.SequentialScan))
            using (SHA256 sha = SHA256.Create())
            {
                return ToHex(sha.ComputeHash(stream));
            }
        }

        /// <summary>ファイルがあればその SHA-256 を、なければ null を返す。</summary>
        public static string? OfFileIfExists(string path)
        {
            return File.Exists(path) ? OfFile(path) : null;
        }

        /// <summary>16 進数表記の SHA-256 を検証し、大文字にそろえて返す。</summary>
        /// <exception cref="ArgumentException">64 文字の 16 進数でない場合。</exception>
        public static string Normalize(string sha256)
        {
            if (sha256 == null || sha256.Length != 64 || !sha256.All(Uri.IsHexDigit))
            {
                throw new ArgumentException("SHA-256 は 16 進数 64 文字で指定してください: " + sha256, nameof(sha256));
            }

            return sha256.ToUpperInvariant();
        }

        /// <summary>ハッシュ値を大文字の 16 進数の文字列にする。</summary>
        private static string ToHex(byte[] hash)
        {
            var builder = new StringBuilder(hash.Length * 2);
            foreach (byte b in hash)
            {
                builder.Append(b.ToString("X2", System.Globalization.CultureInfo.InvariantCulture));
            }

            return builder.ToString();
        }
    }
}
