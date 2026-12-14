using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;

namespace StaffNavi.Services
{
    /// <summary>
    /// 認証アプリ（Google Authenticator・Microsoft Authenticator など）の確認コード（TOTP・RFC 6238）。
    /// 6桁・30秒ごと・HMAC-SHA1（認証アプリの標準）。前後30秒のずれまで受け付ける。
    /// </summary>
    public static class Totp
    {
        public const int Digits = 6;
        public const int PeriodSeconds = 30;
        private const string Base32Chars = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567";

        /// <summary>新しい秘密鍵（160ビット）を Base32 で作る</summary>
        public static string NewSecret() => ToBase32(RandomNumberGenerator.GetBytes(20));

        /// <summary>今の時刻（30秒単位）</summary>
        public static long CurrentStep() => DateTimeOffset.UtcNow.ToUnixTimeSeconds() / PeriodSeconds;

        /// <summary>
        /// 確認コードを確かめる。合っていれば、そのコードの時刻（30秒単位）を返す。
        /// lastStep 以前のコード（一度使ったコード）は受け付けない。
        /// </summary>
        public static long? Verify(string secret, string? code, long lastStep)
        {
            code = new string((code ?? "").Where(char.IsAsciiDigit).ToArray());
            if (code.Length != Digits)
            {
                return null;
            }
            var key = FromBase32(secret);
            var now = CurrentStep();
            for (var step = now - 1; step <= now + 1; step++)
            {
                if (step <= lastStep)
                {
                    continue;
                }
                if (CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(Compute(key, step)), Encoding.ASCII.GetBytes(code)))
                {
                    return step;
                }
            }
            return null;
        }

        /// <summary>認証アプリに登録する URI（QRコードにする）</summary>
        public static string Uri(string issuer, string account, string secret) =>
            $"otpauth://totp/{System.Uri.EscapeDataString(issuer)}:{System.Uri.EscapeDataString(account)}" +
            $"?secret={secret}&issuer={System.Uri.EscapeDataString(issuer)}&digits={Digits}&period={PeriodSeconds}";

        /// <summary>手入力用に 4文字ずつ区切った秘密鍵</summary>
        public static string Format(string secret) =>
            string.Join(" ", Enumerable.Range(0, (secret.Length + 3) / 4).Select(i => secret.Substring(i * 4, Math.Min(4, secret.Length - i * 4))));

        private static string Compute(byte[] key, long step)
        {
            Span<byte> counter = stackalloc byte[8];
            BinaryPrimitives.WriteInt64BigEndian(counter, step);
            var hash = HMACSHA1.HashData(key, counter);
            var offset = hash[^1] & 0x0F;
            var value = (BinaryPrimitives.ReadInt32BigEndian(hash.AsSpan(offset, 4)) & 0x7FFFFFFF) % 1_000_000;
            return value.ToString("D6");
        }

        private static string ToBase32(byte[] data)
        {
            var sb = new StringBuilder();
            int buffer = 0, bits = 0;
            foreach (var b in data)
            {
                buffer = (buffer << 8) | b;
                bits += 8;
                while (bits >= 5)
                {
                    sb.Append(Base32Chars[(buffer >> (bits - 5)) & 31]);
                    bits -= 5;
                }
            }
            if (bits > 0)
            {
                sb.Append(Base32Chars[(buffer << (5 - bits)) & 31]);
            }
            return sb.ToString();
        }

        private static byte[] FromBase32(string text)
        {
            var bytes = new List<byte>();
            int buffer = 0, bits = 0;
            foreach (var c in text.ToUpperInvariant())
            {
                var v = Base32Chars.IndexOf(c);
                if (v < 0)
                {
                    continue;
                }
                buffer = (buffer << 5) | v;
                bits += 5;
                if (bits >= 8)
                {
                    bytes.Add((byte)((buffer >> (bits - 8)) & 0xFF));
                    bits -= 8;
                }
            }
            return [.. bytes];
        }
    }
}
