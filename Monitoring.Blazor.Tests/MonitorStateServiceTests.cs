using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Monitoring.Blazor.Models;
using Monitoring.Blazor.Services;
using Xunit;

namespace Monitoring.Blazor.Tests;

public sealed class MonitorStateServiceTests
{
    [Fact]
    public void GetSnapshot_ReturnsStableStateWhenHostIsUpdatedAndCallerChangesSnapshot()
    {
        var service = CreateService();
        service.UpdateServer(new MonitoringInfo { Hostname = "node-1", Ip = "10.0.0.1" });

        var firstSnapshot = Assert.Single(service.GetSnapshot(TimeSpan.FromMinutes(5)));
        service.UpdateServer(new MonitoringInfo { Hostname = "node-1", Ip = "10.0.0.2" });
        firstSnapshot.IsOnline = false;

        var currentSnapshot = Assert.Single(service.GetSnapshot(TimeSpan.FromMinutes(5)));

        Assert.Equal("10.0.0.1", firstSnapshot.Info.Ip);
        Assert.Equal("10.0.0.2", currentSnapshot.Info.Ip);
        Assert.True(currentSnapshot.IsOnline);
    }

    private static MonitorStateService CreateService()
    {
        var configuration = new ConfigurationBuilder().Build();
        var environment = new TestHostEnvironment(Path.Combine(Path.GetTempPath(), $"opseye-monitor-state-{Guid.NewGuid():N}"));
        var settingsRepository = new AlertSettingsRepository(environment);
        var evaluator = new AlertEvaluator(
            configuration,
            dispatcher: null!,
            suppressor: null!,
            settingsRepository,
            NullLogger<AlertEvaluator>.Instance);

        return new MonitorStateService(evaluator, new MonitoringSnapshotQueue());
    }

    private sealed class TestHostEnvironment(string contentRootPath) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = Environments.Development;
        public string ApplicationName { get; set; } = "OpsEye.Tests";
        public string ContentRootPath { get; set; } = contentRootPath;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }
}
