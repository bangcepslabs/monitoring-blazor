using System.Net;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Monitoring.Blazor.Services;
using Xunit;

namespace Monitoring.Blazor.Tests;

public sealed class SystemInfoCollectorTests
{
    private const string TargetAddress = "https://dev.grac.or.kr/";

    [Fact]
    public async Task GetServerInfoAsync_DevelopmentSkipsExternalTargetProbeByDefault()
    {
        var factory = new RecordingHttpClientFactory();
        var collector = CreateCollector(factory, Environments.Development);

        var result = await collector.GetServerInfoAsync();

        Assert.Empty(factory.RequestUris);
        Assert.Null(result.Status);
        Assert.Equal(TargetAddress, result.TargetUrl);
    }

    [Fact]
    public async Task GetServerInfoAsync_DevelopmentCanExplicitlyEnableExternalTargetProbe()
    {
        var factory = new RecordingHttpClientFactory();
        var collector = CreateCollector(factory, Environments.Development, allowDevelopmentProbe: true);

        var result = await collector.GetServerInfoAsync();

        Assert.Equal([new Uri(TargetAddress)], factory.RequestUris);
        Assert.Equal((int)HttpStatusCode.OK, result.Status);
    }

    [Fact]
    public async Task GetServerInfoAsync_NonDevelopmentContinuesProbingConfiguredTarget()
    {
        var factory = new RecordingHttpClientFactory();
        var collector = CreateCollector(factory, Environments.Production);

        var result = await collector.GetServerInfoAsync();

        Assert.Equal([new Uri(TargetAddress)], factory.RequestUris);
        Assert.Equal((int)HttpStatusCode.OK, result.Status);
    }

    private static SystemInfoCollector CreateCollector(
        RecordingHttpClientFactory factory,
        string environmentName,
        bool allowDevelopmentProbe = false)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Monitoring:TargetAddress"] = TargetAddress,
                ["Monitoring:AllowExternalTargetProbeInDevelopment"] = allowDevelopmentProbe.ToString()
            })
            .Build();

        var services = new ServiceCollection();
        services.AddSingleton<IConfiguration>(configuration);
        services.AddSingleton<IHostEnvironment>(new TestHostEnvironment(environmentName));
        services.AddSingleton<IHttpClientFactory>(factory);
        services.AddSingleton<SystemInfoCollector>();

        return services.BuildServiceProvider().GetRequiredService<SystemInfoCollector>();
    }

    private sealed class RecordingHttpClientFactory : IHttpClientFactory
    {
        public List<Uri> RequestUris { get; } = [];

        public HttpClient CreateClient(string name)
            => new(new RecordingHandler(RequestUris), disposeHandler: false);
    }

    private sealed class RecordingHandler(List<Uri> requestUris) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            requestUris.Add(request.RequestUri!);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK));
        }
    }

    private sealed class TestHostEnvironment(string environmentName) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = environmentName;
        public string ApplicationName { get; set; } = "Monitoring.Blazor.Tests";
        public string ContentRootPath { get; set; } = AppContext.BaseDirectory;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }
}
