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

    private static (AlertEvaluator Evaluator, AlertDispatcher Dispatcher) CreateEvaluator(
        int cpuDurationMinutes,
        int ramThreshold = 101,
        int diskThreshold = 101)
    {
        var settings = new Dictionary<string, string?>
        {
            ["Monitoring:Alerts:Enabled"] = "true",
            ["Monitoring:Alerts:AnomalyEnabled"] = "false",
            ["Monitoring:Alerts:CpuThreshold"] = "80",
            ["Monitoring:Alerts:CpuDurationMinutes"] = cpuDurationMinutes.ToString(),
            ["Monitoring:Alerts:CooldownMinutes"] = "0",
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
