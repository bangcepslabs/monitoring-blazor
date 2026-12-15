using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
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
        var environment = CreateEnvironment(Environments.Production);

        var url = PublicUrlBuilder.BuildAbsoluteUrl(context, "/verify-email?token=abc", configuration, environment);

        Assert.Equal("https://ops.example.com/verify-email?token=abc", url);
        Assert.Equal("https://ops.example.com", PublicUrlBuilder.BuildPublicOrigin(context, configuration, environment));
    }

    [Fact]
    public void BuildAbsoluteUrl_UsesRequestAddressWhenPublicOriginIsNotConfigured()
    {
        var context = new DefaultHttpContext();
        context.Request.Scheme = "https";
        context.Request.Host = new HostString("localhost", 8443);
        context.Request.PathBase = "/ops";
        var configuration = new ConfigurationBuilder().Build();
        var environment = CreateEnvironment(Environments.Development);

        var url = PublicUrlBuilder.BuildAbsoluteUrl(context, "verify-email?token=abc", configuration, environment);

        Assert.Equal("https://localhost:8443/ops/verify-email?token=abc", url);
    }

    [Fact]
    public void BuildAbsoluteUrl_RequiresConfiguredPublicOriginOutsideDevelopment()
    {
        var context = new DefaultHttpContext();
        context.Request.Scheme = "https";
        context.Request.Host = new HostString("attacker.example");
        var configuration = new ConfigurationBuilder().Build();
        var hostBuilder = Host.CreateApplicationBuilder();
        hostBuilder.Environment.EnvironmentName = Environments.Production;

        var exception = Assert.Throws<InvalidOperationException>(() =>
            PublicUrlBuilder.BuildAbsoluteUrl(context, "/verify-email", configuration, hostBuilder.Environment));

        Assert.Contains("Monitoring:PublicBaseUrl", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void BuildAbsoluteUrl_RejectsHttpPublicOriginOutsideDevelopment()
    {
        var context = new DefaultHttpContext();
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Monitoring:PublicBaseUrl"] = "http://ops.example.com"
            })
            .Build();
        var environment = CreateEnvironment(Environments.Production);

        var exception = Assert.Throws<InvalidOperationException>(
            () => PublicUrlBuilder.BuildAbsoluteUrl(context, "/verify-email", configuration, environment));

        Assert.Contains("HTTPS origin", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void BuildAbsoluteUrl_AllowsHttpPublicOriginInDevelopment()
    {
        var context = new DefaultHttpContext();
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Monitoring:PublicBaseUrl"] = "http://localhost:5099"
            })
            .Build();
        var environment = CreateEnvironment(Environments.Development);

        var url = PublicUrlBuilder.BuildAbsoluteUrl(context, "/verify-email", configuration, environment);

        Assert.Equal("http://localhost:5099/verify-email", url);
    }

    [Fact]
    public void IsOriginPolicySatisfied_RequiresHttpsOriginOutsideDevelopment()
    {
        var production = CreateEnvironment(Environments.Production);
        var development = CreateEnvironment(Environments.Development);

        Assert.False(PublicUrlBuilder.IsOriginPolicySatisfied(new ConfigurationBuilder().Build(), production));
        Assert.False(PublicUrlBuilder.IsOriginPolicySatisfied(
            new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Monitoring:PublicBaseUrl"] = "http://ops.example.com"
            }).Build(),
            production));
        Assert.True(PublicUrlBuilder.IsOriginPolicySatisfied(
            new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Monitoring:PublicBaseUrl"] = "https://ops.example.com"
            }).Build(),
            production));
        Assert.True(PublicUrlBuilder.IsOriginPolicySatisfied(new ConfigurationBuilder().Build(), development));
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
        var environment = CreateEnvironment(Environments.Development);

        Assert.Throws<InvalidOperationException>(
            () => PublicUrlBuilder.BuildAbsoluteUrl(context, "/verify-email", configuration, environment));
    }

    private static IHostEnvironment CreateEnvironment(string environmentName)
    {
        var builder = Host.CreateApplicationBuilder();
        builder.Environment.EnvironmentName = environmentName;
        return builder.Environment;
    }
}
