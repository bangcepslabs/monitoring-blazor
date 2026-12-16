using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Monitoring.Blazor.Models;
using Monitoring.Blazor.Services;
using System.Text.Json;
using Xunit;

namespace Monitoring.Blazor.Tests;

public sealed class MonitorStateServiceTests
{
    [Fact]
    public async Task TryUpdateClientFromJson_RejectsInputThatCannotBePersistedSafely()
    {
        var service = CreateService();
        var invalidPayloads = new[]
        {
            new MonitoringInfo { Hostname = new string('h', 201) },
            new MonitoringInfo { Hostname = "node-1", Ip = new string('i', 201) },
            new MonitoringInfo { Hostname = "node-1", Os = new string('o', 201) },
            new MonitoringInfo { Hostname = "node-1", TargetUrl = new string('u', 1001) },
            new MonitoringInfo { Hostname = "node-1", Dynamic = null! }
        };

        foreach (var info in invalidPayloads)
        {
            Assert.Equal(
                MonitoringIngestResult.InvalidPayload,
                await service.ProcessClientJsonAsync(JsonSerializer.Serialize(info), CancellationToken.None));
        }

        Assert.Empty(service.GetSnapshot(TimeSpan.FromMinutes(1)));
    }

    [Fact]
    public async Task GetSnapshot_ReturnsStableStateWhenHostIsUpdatedAndCallerChangesSnapshot()
    {
        var service = CreateService();
        await service.UpdateServerAsync(CreateValidInfo("node-1", "10.0.0.1"));

        var firstSnapshot = Assert.Single(service.GetSnapshot(TimeSpan.FromMinutes(5)));
        await service.UpdateServerAsync(CreateValidInfo("node-1", "10.0.0.2"));
        firstSnapshot.IsOnline = false;

        var currentSnapshot = Assert.Single(service.GetSnapshot(TimeSpan.FromMinutes(5)));

        Assert.Equal("10.0.0.1", firstSnapshot.Info.Ip);
        Assert.Equal("10.0.0.2", currentSnapshot.Info.Ip);
        Assert.True(currentSnapshot.IsOnline);
    }

    [Fact]
    public async Task GetSnapshot_ReturnsHostsInCaseInsensitiveHostnameOrder()
    {
        var service = CreateService();
        await service.UpdateServerAsync(CreateValidInfo("zeta"));
        await service.UpdateServerAsync(CreateValidInfo("Alpha"));
        await service.UpdateServerAsync(CreateValidInfo("beta"));

        var hostnames = service.GetSnapshot(TimeSpan.FromMinutes(1))
            .Select(host => host.Info.Hostname)
            .ToArray();

        Assert.Equal(["Alpha", "beta", "zeta"], hostnames);
    }

    [Fact]
    public async Task ProcessClientJson_RejectsNewHostsAtCapacityButAcceptsKnownHosts()
    {
        var now = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var service = CreateService(maxHostCount: 2, utcNow: () => now);

        Assert.Equal(MonitoringIngestResult.Accepted, await ProcessAsync(service, "node-1"));
        Assert.Equal(MonitoringIngestResult.Accepted, await ProcessAsync(service, "node-2"));
        Assert.Equal(MonitoringIngestResult.HostCapacityReached, await ProcessAsync(service, "node-3"));
        Assert.Equal(MonitoringIngestResult.Accepted, await ProcessAsync(service, "node-1"));

        Assert.Equal(2, service.GetSnapshot(TimeSpan.FromMinutes(1)).Count);
    }

    [Fact]
    public async Task ProcessClientJson_ReclaimsHostsAfterRetentionPeriod()
    {
        var now = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var service = CreateService(maxHostCount: 1, utcNow: () => now);

        Assert.Equal(MonitoringIngestResult.Accepted, await ProcessAsync(service, "stale-node"));
        now = now.AddDays(31);

        Assert.Equal(MonitoringIngestResult.Accepted, await ProcessAsync(service, "new-node"));
        Assert.Equal("new-node", Assert.Single(service.GetSnapshot(TimeSpan.FromMinutes(1))).Info.Hostname);
    }

    [Fact]
    public async Task ProcessClientJson_EnforcesProductionHostLimit()
    {
        var service = CreateService();

        for (var index = 0; index < MonitorStateService.MaxHostCount; index++)
        {
            Assert.Equal(MonitoringIngestResult.Accepted, await ProcessAsync(service, $"node-{index}"));
        }

        Assert.Equal(MonitoringIngestResult.HostCapacityReached, await ProcessAsync(service, "one-host-too-many"));
        Assert.Equal(MonitorStateService.MaxHostCount, service.GetSnapshot(TimeSpan.FromMinutes(1)).Count);
    }

    [Fact]
    public async Task ProcessClientJson_ConcurrentNewHostsCannotExceedCapacity()
    {
        const int capacity = 32;
        var service = CreateService(maxHostCount: capacity);
        var results = new System.Collections.Concurrent.ConcurrentBag<MonitoringIngestResult>();

        await Task.WhenAll(Enumerable.Range(0, 256).Select(async index =>
            results.Add(await ProcessAsync(service, $"node-{index}"))));

        Assert.Equal(capacity, results.Count(result => result == MonitoringIngestResult.Accepted));
        Assert.Equal(256 - capacity, results.Count(result => result == MonitoringIngestResult.HostCapacityReached));
        Assert.Equal(capacity, service.GetSnapshot(TimeSpan.FromMinutes(1)).Count);
    }

    [Fact]
    public async Task ProcessClientJson_DoesNotAcceptHostWhenDurableQueueWriteFails()
    {
        var service = CreateService(snapshotQueue: MonitoringSnapshotQueueTestFactory.CreateFailing());

        var result = await ProcessAsync(service, "node-1");

        Assert.Equal(MonitoringIngestResult.SnapshotPersistenceUnavailable, result);
        Assert.Empty(service.GetSnapshot(TimeSpan.FromMinutes(1)));
    }

    private static Task<MonitoringIngestResult> ProcessAsync(MonitorStateService service, string hostname) =>
        service.ProcessClientJsonAsync(JsonSerializer.Serialize(CreateValidInfo(hostname)), CancellationToken.None);

    private static MonitoringInfo CreateValidInfo(string hostname, string ip = "unknown") => new()
    {
        Hostname = hostname,
        Ip = ip,
        Dynamic = new DynamicInfo { CpuInfo = new CpuInfo { Processor = 1 } }
    };

    private static MonitorStateService CreateService(
        int maxHostCount = MonitorStateService.MaxHostCount,
        Func<DateTime>? utcNow = null,
        MonitoringSnapshotQueue? snapshotQueue = null)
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

        return new MonitorStateService(
            evaluator,
            snapshotQueue ?? MonitoringSnapshotQueueTestFactory.Create(),
            maxHostCount,
            MonitorStateService.HostRetention,
            utcNow ?? (() => DateTime.UtcNow));
    }

    private sealed class TestHostEnvironment(string contentRootPath) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = Environments.Development;
        public string ApplicationName { get; set; } = "OpsEye.Tests";
        public string ContentRootPath { get; set; } = contentRootPath;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }
}
