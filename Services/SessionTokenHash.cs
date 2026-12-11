using System.Security.Cryptography;
using System.Text;

namespace Monitoring.Blazor.Services;

public static class SessionTokenHash
{
    public static string Hash(string token)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(token);
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token))).ToLowerInvariant();
    }
}
