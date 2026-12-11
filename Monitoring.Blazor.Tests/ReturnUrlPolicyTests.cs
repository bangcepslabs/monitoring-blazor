using Monitoring.Blazor.Services;
using Xunit;

namespace Monitoring.Blazor.Tests;

public sealed class ReturnUrlPolicyTests
{
    [Theory]
    [InlineData("https://evil.example/path")]
    [InlineData("//evil.example/path")]
    [InlineData("/\\evil.example/path")]
    [InlineData("/account\\..\\evil.example")]
    [InlineData("javascript:alert(1)")]
    [InlineData("/path\nheader")]
    [InlineData(null)]
    public void Normalize_RejectsNonLocalOrAmbiguousTargets(string? returnUrl)
    {
        Assert.Equal("/", ReturnUrlPolicy.Normalize(returnUrl));
    }

    [Theory]
    [InlineData("/")]
    [InlineData("/admin/data-health")]
    [InlineData("/reports/dashboard?range=24h#summary")]
    public void Normalize_PreservesLocalTargets(string returnUrl)
    {
        Assert.Equal(returnUrl, ReturnUrlPolicy.Normalize(returnUrl));
    }
}
