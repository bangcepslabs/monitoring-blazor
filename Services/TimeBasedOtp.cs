using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace Monitoring.Blazor.Services;

internal static class TimeBasedOtp
{
    internal const int PeriodSeconds = 30;
    internal const int Digits = 6;

    internal static string GenerateSecret()
    {
        Span<byte> bytes = stackalloc byte[20];
        RandomNumberGenerator.Fill(bytes);
        return EncodeBase32(bytes);
    }

    internal static bool Verify(string secret, string code, DateTimeOffset? nowUtc = null)
        => TryVerify(secret, code, nowUtc, out _);

    internal static bool TryVerify(string secret, string code, DateTimeOffset? nowUtc, out long matchedTimeStep)
    {
        matchedTimeStep = -1;
        if (string.IsNullOrWhiteSpace(secret) || string.IsNullOrWhiteSpace(code))
        {
            return false;
        }

        var normalizedCode = new string(code.Where(char.IsDigit).ToArray());
        if (normalizedCode.Length != Digits)
        {
            return false;
        }

        var secretBytes = DecodeBase32(secret);
        var normalizedCodeBytes = Encoding.ASCII.GetBytes(normalizedCode);
        var timeStep = (nowUtc ?? DateTimeOffset.UtcNow).ToUnixTimeSeconds() / PeriodSeconds;
        for (var offset = -1; offset <= 1; offset++)
        {
            var candidateTimeStep = timeStep + offset;
            var candidateCodeBytes = Encoding.ASCII.GetBytes(GenerateCode(secretBytes, candidateTimeStep));
            if (CryptographicOperations.FixedTimeEquals(candidateCodeBytes, normalizedCodeBytes))
            {
                matchedTimeStep = Math.Max(matchedTimeStep, candidateTimeStep);
            }
        }

        return matchedTimeStep >= 0;
    }

    internal static string GenerateCode(byte[] key, long timestep)
    {
        Span<byte> counter = stackalloc byte[8];
        for (var i = 7; i >= 0; i--)
        {
            counter[i] = (byte)(timestep & 0xFF);
            timestep >>= 8;
        }

        using var hmac = new HMACSHA1(key);
        var hash = hmac.ComputeHash(counter.ToArray());
        var offset = hash[^1] & 0x0F;
        var binary =
            ((hash[offset] & 0x7F) << 24) |
            (hash[offset + 1] << 16) |
            (hash[offset + 2] << 8) |
            hash[offset + 3];

        var otp = binary % (int)Math.Pow(10, Digits);
        return otp.ToString(new string('0', Digits), CultureInfo.InvariantCulture);
    }

    internal static string EncodeBase32(ReadOnlySpan<byte> data)
    {
        const string alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567";
        var output = new StringBuilder((data.Length + 4) / 5 * 8);
        var buffer = 0;
        var bitsLeft = 0;

        foreach (var b in data)
        {
            buffer = (buffer << 8) | b;
            bitsLeft += 8;
            while (bitsLeft >= 5)
            {
                output.Append(alphabet[(buffer >> (bitsLeft - 5)) & 31]);
                bitsLeft -= 5;
            }
        }

        if (bitsLeft > 0)
        {
            output.Append(alphabet[(buffer << (5 - bitsLeft)) & 31]);
        }

        return output.ToString();
    }

    internal static byte[] DecodeBase32(string value)
    {
        const string alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567";
        var normalized = value.Trim().Replace("=", string.Empty).Replace(" ", string.Empty).ToUpperInvariant();
        var bytes = new List<byte>();
        var buffer = 0;
        var bitsLeft = 0;

        foreach (var ch in normalized)
        {
            var index = alphabet.IndexOf(ch);
            if (index < 0)
            {
                continue;
            }

            buffer = (buffer << 5) | index;
            bitsLeft += 5;
            if (bitsLeft >= 8)
            {
                bytes.Add((byte)((buffer >> (bitsLeft - 8)) & 0xFF));
                bitsLeft -= 8;
            }
        }

        return bytes.ToArray();
    }
}
