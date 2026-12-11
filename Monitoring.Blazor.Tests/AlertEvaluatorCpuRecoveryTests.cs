using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Monitoring.Blazor.Models;
using Monitoring.Blazor.Services;
using Xunit;

namespace Monitoring.Blazor.Tests;

public sealed class AlertEvaluatorCpuRecoveryTests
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

    private static (AlertEvaluator Evaluator, AlertDispatcher Dispatcher) CreateEvaluator(int cpuDurationMinutes)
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
            ["Monitoring:Alerts:RamThreshold"] = "101",
            ["Monitoring:Alerts:DiskThreshold"] = "101"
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

    private static MonitoringInfo CreateHost(double cpuUsage) => new()
    {
        Hostname = "node-1",
        Dynamic = new DynamicInfo
        {
            CpuInfo = new CpuInfo { Usage = cpuUsage },
            MemoryInfo = new MemoryInfo { Usage = 0 },
            DiskInfo = new DiskInfo { Percent = 0 }
        }
    };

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
