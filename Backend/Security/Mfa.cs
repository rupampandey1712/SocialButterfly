using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace SocialMediaWeb.Security
{
    /// <summary>
    /// RFC 6238 time-based one-time passwords, compatible with Google Authenticator, Microsoft
    /// Authenticator, 1Password, Authy etc.: HMAC-SHA1, 6 digits, 30-second steps.
    /// </summary>
    public static class Totp
    {
        public const int Digits = 6;
        public const int StepSeconds = 30;
        /// <summary>Accepts the previous and next step too, for phone clock drift.</summary>
        public const int DriftSteps = 1;

        public static byte[] NewSecret() => RandomNumberGenerator.GetBytes(20); // 160 bits, per RFC 4226.

        public static long StepAt(DateTimeOffset time) => time.ToUnixTimeSeconds() / StepSeconds;

        public static string Code(byte[] secret, long step)
        {
            Span<byte> counter = stackalloc byte[8];
            System.Buffers.Binary.BinaryPrimitives.WriteInt64BigEndian(counter, step);
            var hash = HMACSHA1.HashData(secret, counter);
            var offset = hash[^1] & 0x0F;
            var binary = ((hash[offset] & 0x7F) << 24) | (hash[offset + 1] << 16) | (hash[offset + 2] << 8) | hash[offset + 3];
            return (binary % 1_000_000).ToString("D6", System.Globalization.CultureInfo.InvariantCulture);
        }

        /// <summary>
        /// Returns the matched step, or null. Steps at or before <paramref name="lastUsedStep"/> are
        /// refused, so an intercepted code can't be replayed.
        /// </summary>
        public static long? Verify(byte[] secret, string? code, DateTimeOffset now, long? lastUsedStep)
        {
            var digits = new string((code ?? "").Where(char.IsAsciiDigit).ToArray());
            if (digits.Length != Digits) return null;
            var current = StepAt(now);
            for (var step = current - DriftSteps; step <= current + DriftSteps; step++)
            {
                if (lastUsedStep is { } used && step <= used) continue;
                if (CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(Code(secret, step)), Encoding.ASCII.GetBytes(digits)))
                    return step;
            }
            return null;
        }

        /// <summary>otpauth:// URI for the QR code that authenticator apps scan.</summary>
        public static string ProvisioningUri(byte[] secret, string issuer, string account) =>
            $"otpauth://totp/{Uri.EscapeDataString(issuer)}:{Uri.EscapeDataString(account)}" +
            $"?secret={Base32.Encode(secret)}&issuer={Uri.EscapeDataString(issuer)}&algorithm=SHA1&digits={Digits}&period={StepSeconds}";
    }

    public static class Base32
    {
        private const string Alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567";

        public static string Encode(byte[] data)
        {
            var output = new StringBuilder((data.Length * 8 + 4) / 5);
            int buffer = 0, bits = 0;
            foreach (var b in data)
            {
                buffer = (buffer << 8) | b;
                bits += 8;
                while (bits >= 5)
                {
                    output.Append(Alphabet[(buffer >> (bits - 5)) & 31]);
                    bits -= 5;
                }
            }
            if (bits > 0) output.Append(Alphabet[(buffer << (5 - bits)) & 31]);
            return output.ToString();
        }
    }

    /// <summary>
    /// Encrypts TOTP secrets at rest (AES-256-GCM). The key is Security:MfaKey, or derived from
    /// JWT:Secret when unset. Rotating whichever key is used makes existing authenticator secrets
    /// unreadable; members then sign in with a recovery code and set MFA up again.
    /// </summary>
    public sealed class MfaSecretProtector
    {
        private const byte Version = 1;
        private readonly byte[] _key;

        public MfaSecretProtector(IConfiguration configuration)
        {
            var material = configuration["Security:MfaKey"];
            if (string.IsNullOrWhiteSpace(material)) material = configuration["JWT:Secret"] ?? string.Empty;
            _key = HMACSHA256.HashData(Encoding.UTF8.GetBytes(material), Encoding.UTF8.GetBytes("socialbutterfly-mfa-secret-v1"));
        }

        public string Protect(byte[] secret)
        {
            var nonce = RandomNumberGenerator.GetBytes(12);
            var cipher = new byte[secret.Length];
            var tag = new byte[16];
            using var aes = new AesGcm(_key, tag.Length);
            aes.Encrypt(nonce, secret, cipher, tag, new byte[] { Version });
            return Convert.ToBase64String([Version, .. nonce, .. tag, .. cipher]);
        }

        public byte[]? Unprotect(string? protectedSecret)
        {
            try
            {
                var data = Convert.FromBase64String(protectedSecret ?? "");
                if (data.Length < 1 + 12 + 16 + 1 || data[0] != Version) return null;
                var plain = new byte[data.Length - 29];
                using var aes = new AesGcm(_key, 16);
                aes.Decrypt(data.AsSpan(1, 12), data.AsSpan(29), data.AsSpan(13, 16), plain, new byte[] { Version });
                return plain;
            }
            catch (Exception ex) when (ex is FormatException or CryptographicException) { return null; }
        }
    }

    /// <summary>
    /// "Password (or code / social) was right; now the second factor." A signed, 5-minute token in
    /// an HttpOnly cookie that names the user and their session version. It's single use, and each
    /// token allows a few code attempts (tracked in the shared abuse store).
    /// </summary>
    public sealed class MfaChallengeTokens
    {
        public const string CookieName = "sb_mfa";
        public static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(5);
        public const int MaxAttempts = 5;

        private readonly byte[] _key;
        private readonly TimeProvider _clock;

        public MfaChallengeTokens(IConfiguration configuration, TimeProvider? clock = null)
        {
            var secret = configuration["JWT:Secret"] ?? string.Empty;
            _key = HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), Encoding.UTF8.GetBytes("socialbutterfly-mfa-challenge-v1"));
            _clock = clock ?? TimeProvider.System;
        }

        public sealed record Challenge(int UserId, int SessionVersion, string Id, long ExpiresAt, string? ReturnUrl);

        public string Issue(int userId, int sessionVersion, string? returnUrl = null)
        {
            var challenge = new Challenge(userId, sessionVersion, Convert.ToHexString(RandomNumberGenerator.GetBytes(16)),
                _clock.GetUtcNow().Add(Lifetime).ToUnixTimeSeconds(), returnUrl);
            var body = Base64Url(JsonSerializer.SerializeToUtf8Bytes(challenge));
            return $"{body}.{Base64Url(HMACSHA256.HashData(_key, Encoding.ASCII.GetBytes(body)))}";
        }

        public Challenge? Read(string? token)
        {
            var parts = (token ?? "").Split('.');
            if (parts.Length != 2 || parts[0].Length > 1024) return null;
            var expected = Base64Url(HMACSHA256.HashData(_key, Encoding.ASCII.GetBytes(parts[0])));
            if (!CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(expected), Encoding.ASCII.GetBytes(parts[1]))) return null;
            try
            {
                var challenge = JsonSerializer.Deserialize<Challenge>(FromBase64Url(parts[0]));
                return challenge == null || challenge.ExpiresAt < _clock.GetUtcNow().ToUnixTimeSeconds() ? null : challenge;
            }
            catch (Exception ex) when (ex is JsonException or FormatException) { return null; }
        }

        public static void SetCookie(HttpResponse response, string token, bool secure) =>
            response.Cookies.Append(CookieName, token, new CookieOptions
            {
                HttpOnly = true, Secure = secure, SameSite = SameSiteMode.Strict, Path = "/api/Account/mfa",
                MaxAge = Lifetime, IsEssential = true
            });

        public static void ClearCookie(HttpResponse response, bool secure) =>
            response.Cookies.Delete(CookieName, new CookieOptions { HttpOnly = true, Secure = secure, SameSite = SameSiteMode.Strict, Path = "/api/Account/mfa" });

        private static string Base64Url(byte[] data) => Convert.ToBase64String(data).TrimEnd('=').Replace('+', '-').Replace('/', '_');

        private static byte[] FromBase64Url(string value)
        {
            var padded = value.Replace('-', '+').Replace('_', '/');
            return Convert.FromBase64String(padded + new string('=', (4 - padded.Length % 4) % 4));
        }
    }

    /// <summary>Thrown by the sign-in path when the password/code/social step passed and MFA is next.</summary>
    public sealed class MfaRequiredException(int userId, int sessionVersion)
        : Exception("Enter the code from your authenticator app.")
    {
        public int UserId { get; } = userId;
        public int SessionVersion { get; } = sessionVersion;
    }
}
