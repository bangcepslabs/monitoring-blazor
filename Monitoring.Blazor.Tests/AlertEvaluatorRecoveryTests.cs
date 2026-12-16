using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Monitoring.Blazor.Models;
using Monitoring.Blazor.Services;
using Xunit;

namespace Monitoring.Blazor.Tests;

public sealed class AlertEvaluatorRecoveryTests
{
    [Fact]
    public void Evaluate_DoesNotEmitRecoveryForAnUnsustainedCpuThresholdBreach()
    {
        var (evaluator, dispatcher) = CreateEvaluator(cpuDurationMinutes: 5);

        evaluator.Evaluate(CreateHost(90));
        evaluator.Evaluate(CreateHost(20));

        Assert.Empty(ReadAlerts(dispatcher));
    }

    [Fact]
    public void Evaluate_EmitsRecoveryAfterAThresholdAlertWasEmitted()
    {
        var (evaluator, dispatcher) = CreateEvaluator(cpuDurationMinutes: 0);

        evaluator.Evaluate(CreateHost(90));
        evaluator.Evaluate(CreateHost(20));

        Assert.Equal(
            [AlertType.Threshold, AlertType.Recovery],
            ReadAlerts(dispatcher).Select(alert => alert.Type));
    }

    [Fact]
    public void Evaluate_DoesNotEmitRecoveryForThresholdAlertsDroppedByAFullQueue()
    {
        var (evaluator, dispatcher) = CreateEvaluator(cpuDurationMinutes: 0, ramThreshold: 80, diskThreshold: 80);
        for (var index = 0; index < AlertDispatcher.Capacity; index++)
        {
            dispatcher.Enqueue(CreateQueuedAlert());
        }

        evaluator.Evaluate(CreateHost(cpuUsage: 0, memoryUsage: 90, diskUsage: 90));
        Assert.Equal(2, dispatcher.DroppedCount);
        _ = ReadAlerts(dispatcher);

        evaluator.Evaluate(CreateHost(cpuUsage: 0, memoryUsage: 0, diskUsage: 0));

        Assert.Empty(ReadAlerts(dispatcher));
    }

    [Fact]
    public void Evaluate_RetriesThresholdAlertAfterQueueHasSpace()
    {
        var (evaluator, dispatcher) = CreateEvaluator(cpuDurationMinutes: 0, cooldownMinutes: 30);
        FillQueue(dispatcher);

        evaluator.Evaluate(CreateHost(90));
        Assert.Equal(1, dispatcher.DroppedCount);
        _ = ReadAlerts(dispatcher);

        evaluator.Evaluate(CreateHost(90));

        Assert.Equal(AlertType.Threshold, Assert.Single(ReadAlerts(dispatcher)).Type);
    }

    [Fact]
    public void Evaluate_RetriesRecoveryAlertAfterQueueHasSpace()
    {
        var (evaluator, dispatcher) = CreateEvaluator(cpuDurationMinutes: 0);
        evaluator.Evaluate(CreateHost(90));
        for (var index = 0; index < AlertDispatcher.Capacity - 1; index++)
        {
            dispatcher.Enqueue(CreateQueuedAlert());
        }

        evaluator.Evaluate(CreateHost(20));
        Assert.Equal(1, dispatcher.DroppedCount);
        _ = ReadAlerts(dispatcher);

        evaluator.Evaluate(CreateHost(20));

        Assert.Equal(AlertType.Recovery, Assert.Single(ReadAlerts(dispatcher)).Type);
    }

    [Theory]
    [InlineData("RAM")]
    [InlineData("DISK")]
    public void Evaluate_RetriesRamOrDiskRecoveryAlertAfterQueueHasSpace(string metric)
    {
        var (evaluator, dispatcher) = CreateEvaluator(
            cpuDurationMinutes: 0,
            ramThreshold: metric == "RAM" ? 80 : 101,
            diskThreshold: metric == "DISK" ? 80 : 101);
        evaluator.Evaluate(CreateHost(
            cpuUsage: 0,
            memoryUsage: metric == "RAM" ? 90 : 0,
            diskUsage: metric == "DISK" ? 90 : 0));
        for (var index = 0; index < AlertDispatcher.Capacity - 1; index++)
        {
            dispatcher.Enqueue(CreateQueuedAlert());
        }

        evaluator.Evaluate(CreateHost(0));
        Assert.Equal(1, dispatcher.DroppedCount);
        _ = ReadAlerts(dispatcher);

        evaluator.Evaluate(CreateHost(0));

        Assert.Equal(AlertType.Recovery, Assert.Single(ReadAlerts(dispatcher)).Type);
    }

    [Fact]
    public void Evaluate_RetriesAnomalyAfterQueueHasSpaceWithoutLearningDroppedSpike()
    {
        var (evaluator, dispatcher) = CreateEvaluator(
            cpuDurationMinutes: 0,
            cpuThreshold: 101,
            anomalyEnabled: true,
            anomalyWindow: 1);
        evaluator.Evaluate(CreateHost(0));
        FillQueue(dispatcher);

        evaluator.Evaluate(CreateHost(100));
        Assert.Equal(1, dispatcher.DroppedCount);
        _ = ReadAlerts(dispatcher);

        evaluator.Evaluate(CreateHost(100));

        Assert.Equal(AlertType.Anomaly, Assert.Single(ReadAlerts(dispatcher)).Type);
    }

    private static (AlertEvaluator Evaluator, AlertDispatcher Dispatcher) CreateEvaluator(
        int cpuDurationMinutes,
        int ramThreshold = 101,
        int diskThreshold = 101,
        int cooldownMinutes = 0,
        int cpuThreshold = 80,
        bool anomalyEnabled = false,
        int anomalyWindow = 20)
    {
        var settings = new Dictionary<string, string?>
        {
            ["Monitoring:Alerts:Enabled"] = "true",
            ["Monitoring:Alerts:AnomalyEnabled"] = anomalyEnabled.ToString(),
            ["Monitoring:Alerts:AnomalyWindow"] = anomalyWindow.ToString(),
            ["Monitoring:Alerts:AnomalyStdDev"] = "0",
            ["Monitoring:Alerts:AnomalyMinDelta"] = "1",
            ["Monitoring:Alerts:AnomalyCooldownMinutes"] = "30",
            ["Monitoring:Alerts:CpuThreshold"] = cpuThreshold.ToString(),
            ["Monitoring:Alerts:CpuDurationMinutes"] = cpuDurationMinutes.ToString(),
            ["Monitoring:Alerts:CooldownMinutes"] = cooldownMinutes.ToString(),
            ["Monitoring:Alerts:RecoveryEnabled"] = "true",
            ["Monitoring:Alerts:RecoveryCooldownMinutes"] = "0",
            ["Monitoring:Alerts:RamThreshold"] = ramThreshold.ToString(),
            ["Monitoring:Alerts:DiskThreshold"] = diskThreshold.ToString()
        };
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(settings).Build();
        var contentRoot = Path.Combine(Path.GetTempPath(), $"opseye-alert-cpu-recovery-{Guid.NewGuid():N}");
        var settingsRepository = new AlertSettingsRepository(new TestHostEnvironment(contentRoot));
        var dispatcher = new AlertDispatcher(NullLogger<AlertDispatcher>.Instance);
        var evaluator = new AlertEvaluator(
            configuration,
            dispatcher,
            new AlertSuppressor(dbFactory: null!),
            settingsRepository,
            NullLogger<AlertEvaluator>.Instance);

        return (evaluator, dispatcher);
    }

    private static MonitoringInfo CreateHost(double cpuUsage, double memoryUsage = 0, double diskUsage = 0) => new()
    {
        Hostname = "node-1",
        Dynamic = new DynamicInfo
        {
            CpuInfo = new CpuInfo { Usage = cpuUsage },
            MemoryInfo = new MemoryInfo { Usage = memoryUsage },
            DiskInfo = new DiskInfo { Percent = diskUsage }
        }
    };

    private static AlertMessage CreateQueuedAlert() => new(
        "placeholder",
        "unknown",
        "unknown",
        "test",
        0,
        0,
        "placeholder",
        AlertType.Threshold,
        DateTime.UtcNow);

    private static void FillQueue(AlertDispatcher dispatcher)
    {
        for (var index = 0; index < AlertDispatcher.Capacity; index++)
        {
            Assert.True(dispatcher.Enqueue(CreateQueuedAlert()));
        }
    }

    private static List<AlertMessage> ReadAlerts(AlertDispatcher dispatcher)
    {
        var alerts = new List<AlertMessage>();
        while (dispatcher.Reader.TryRead(out var alert))
        {
            alerts.Add(alert);
        }

        return alerts;
    }

    private sealed class TestHostEnvironment(string contentRootPath) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = Environments.Development;
        public string ApplicationName { get; set; } = "OpsEye.Tests";
        public string ContentRootPath { get; set; } = contentRootPath;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }
}
