using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Monitoring.Blazor.Services;
using Xunit;

namespace Monitoring.Blazor.Tests;

public sealed class PublicUrlBuilderTests
{
    [Fact]
    public void BuildAbsoluteUrl_UsesConfiguredPublicOriginInsteadOfRequestHost()
    {
        var context = new DefaultHttpContext();
        context.Request.Scheme = "http";
        context.Request.Host = new HostString("attacker.example", 8080);
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Monitoring:PublicBaseUrl"] = "https://ops.example.com"
            })
            .Build();

        var url = PublicUrlBuilder.BuildAbsoluteUrl(context, "/verify-email?token=abc", configuration);

        Assert.Equal("https://ops.example.com/verify-email?token=abc", url);
        Assert.Equal("https://ops.example.com", PublicUrlBuilder.BuildPublicOrigin(context, configuration));
    }

    [Fact]
    public void BuildAbsoluteUrl_UsesRequestAddressWhenPublicOriginIsNotConfigured()
    {
        var context = new DefaultHttpContext();
        context.Request.Scheme = "https";
        context.Request.Host = new HostString("localhost", 8443);
        context.Request.PathBase = "/ops";
        var configuration = new ConfigurationBuilder().Build();

        var url = PublicUrlBuilder.BuildAbsoluteUrl(context, "verify-email?token=abc", configuration);

        Assert.Equal("https://localhost:8443/ops/verify-email?token=abc", url);
    }

    [Theory]
    [InlineData(" ")]
    [InlineData("\t")]
    [InlineData("//attacker.example")]
    [InlineData("https://user:pass@ops.example.com")]
    [InlineData("https://ops.example.com/path")]
    [InlineData("https://ops.example.com/?next=attacker")]
    [InlineData("https://ops.example.com/#fragment")]
    public void BuildAbsoluteUrl_RejectsConfiguredValuesThatAreNotPublicOrigins(string configuredOrigin)
    {
        var context = new DefaultHttpContext();
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Monitoring:PublicBaseUrl"] = configuredOrigin
            })
            .Build();

        Assert.Throws<InvalidOperationException>(
            () => PublicUrlBuilder.BuildAbsoluteUrl(context, "/verify-email", configuration));
    }
}
