using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Monitoring.Blazor.Models;
using Monitoring.Blazor.Services;
using Xunit;

namespace Monitoring.Blazor.Tests;

public sealed class AlertEvaluatorConcurrencyTests
{
    [Fact]
    public async Task Evaluate_EmitsOneAnomalyPerHostForConcurrentUpdates()
    {
        var settings = new Dictionary<string, string?>
        {
            ["Monitoring:Alerts:Enabled"] = "true",
            ["Monitoring:Alerts:AnomalyEnabled"] = "true",
            ["Monitoring:Alerts:AnomalyWindow"] = "1",
            ["Monitoring:Alerts:AnomalyStdDev"] = "0",
            ["Monitoring:Alerts:AnomalyMinDelta"] = "1",
            ["Monitoring:Alerts:AnomalyCooldownMinutes"] = "15",
            ["Monitoring:Alerts:CpuThreshold"] = "101",
            ["Monitoring:Alerts:RamThreshold"] = "101",
            ["Monitoring:Alerts:DiskThreshold"] = "101",
            ["Monitoring:Alerts:RecoveryEnabled"] = "false"
        };
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(settings).Build();
        var contentRoot = Path.Combine(Path.GetTempPath(), $"opseye-alert-evaluator-{Guid.NewGuid():N}");
        var settingsRepository = new AlertSettingsRepository(new TestHostEnvironment(contentRoot));
        var dispatcher = new AlertDispatcher(NullLogger<AlertDispatcher>.Instance);
        var evaluator = new AlertEvaluator(
            configuration,
            dispatcher,
            new AlertSuppressor(dbFactory: null!),
            settingsRepository,
            NullLogger<AlertEvaluator>.Instance);

        evaluator.Evaluate(CreateHost(0));
        using var start = new ManualResetEventSlim();
        var concurrentUpdates = Enumerable.Range(0, 64)
            .Select(_ => Task.Run(() =>
            {
                start.Wait();
                evaluator.Evaluate(CreateHost(100));
            }))
            .ToArray();
        start.Set();
        await Task.WhenAll(concurrentUpdates);

        evaluator.Evaluate(CreateHost(0, "node-2"));
        evaluator.Evaluate(CreateHost(100, "node-2"));

        var alerts = new List<AlertMessage>();
        while (dispatcher.Reader.TryRead(out var alert))
        {
            alerts.Add(alert);
        }

        var anomalies = alerts.Where(alert => alert.Type == AlertType.Anomaly).ToArray();
        Assert.Equal(2, anomalies.Length);
        Assert.Contains(anomalies, alert => alert.Hostname == "node-1");
        Assert.Contains(anomalies, alert => alert.Hostname == "node-2");
    }

    private static MonitoringInfo CreateHost(double cpuUsage, string hostname = "node-1") => new()
    {
        Hostname = hostname,
        Dynamic = new DynamicInfo
        {
            CpuInfo = new CpuInfo { Usage = cpuUsage },
            MemoryInfo = new MemoryInfo { Usage = 0 },
            DiskInfo = new DiskInfo { Percent = 0 }
        }
    };

    private sealed class TestHostEnvironment(string contentRootPath) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = Environments.Development;
        public string ApplicationName { get; set; } = "OpsEye.Tests";
        public string ContentRootPath { get; set; } = contentRootPath;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }
}
