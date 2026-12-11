using System.Text;
using Monitoring.Blazor.Services;
using Xunit;

namespace Monitoring.Blazor.Tests;

public sealed class MemberAuthServiceTests
{
    [Fact]
    public void NormalizeUserName_TrimsAndLowercases()
    {
        Assert.Equal("admin", MemberAuthService.NormalizeUserName("  Admin "));
    }

    [Theory]
    [InlineData("short1!A")]
    [InlineData("alllowercase123!")]
    [InlineData("NoNumber!Password")]
    [InlineData("NoSpecial123Password")]
    public void ValidatePasswordPolicy_RejectsWeakPasswords(string password)
    {
        Assert.NotNull(MemberAuthService.ValidatePasswordPolicy("user", password));
    }

    [Fact]
    public void ValidatePasswordPolicy_AcceptsStrongPassword()
    {
        Assert.Null(MemberAuthService.ValidatePasswordPolicy("user", "Strong!Password123"));
    }

    [Theory]
    [InlineData(1L, "287082")]
    [InlineData(37_037_036L, "081804")]
    [InlineData(37_037_037L, "050471")]
    public void GenerateTotp_MatchesRfc6238SixDigitSha1Vectors(long timeStep, string expected)
    {
        var actual = TimeBasedOtp.GenerateCode(Encoding.ASCII.GetBytes("12345678901234567890"), timeStep);

        Assert.Equal(expected, actual);
    }

    [Fact]
    public void Base32Secret_RoundTripsAndMatchesAuthenticatorEncoding()
    {
        var secretBytes = Encoding.ASCII.GetBytes("12345678901234567890");

        var encoded = TimeBasedOtp.EncodeBase32(secretBytes);

        Assert.Equal("GEZDGNBVGY3TQOJQGEZDGNBVGY3TQOJQ", encoded);
        Assert.Equal(secretBytes, TimeBasedOtp.DecodeBase32(encoded));
    }

    [Fact]
    public void Verify_AcceptsRfcCodeAtSpecifiedTime()
    {
        const string secret = "GEZDGNBVGY3TQOJQGEZDGNBVGY3TQOJQ";

        Assert.True(TimeBasedOtp.Verify(secret, "287082", DateTimeOffset.FromUnixTimeSeconds(59)));
        Assert.False(TimeBasedOtp.Verify(secret, "287083", DateTimeOffset.FromUnixTimeSeconds(59)));
    }
}
