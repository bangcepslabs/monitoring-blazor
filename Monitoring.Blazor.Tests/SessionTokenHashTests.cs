using Monitoring.Blazor.Services;
using Xunit;

namespace Monitoring.Blazor.Tests;

public sealed class SessionTokenHashTests
{
    [Fact]
    public void Hash_ReturnsStableSha256HexInsteadOfTheBearerToken()
    {
        const string token = "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";

        var hash = SessionTokenHash.Hash(token);

        Assert.Equal(64, hash.Length);
        Assert.NotEqual(token, hash);
        Assert.Equal(hash, SessionTokenHash.Hash(token));
    }
}
