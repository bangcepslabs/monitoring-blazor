using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Monitoring.Blazor.Models;
using Monitoring.Blazor.Services;
using Xunit;

namespace Monitoring.Blazor.Tests;

public sealed class AlertEvaluatorSettingsReloadTests
{
    [Fact]
    public void Evaluate_UsesHostOverridesAfterConfigurationReload()
    {
        var settings = new Dictionary<string, string?>
        {
            ["Monitoring:Alerts:Enabled"] = "true",
            ["Monitoring:Alerts:AnomalyEnabled"] = "false",
            ["Monitoring:Alerts:CpuThreshold"] = "80",
            ["Monitoring:Alerts:CpuDurationMinutes"] = "0",
            ["Monitoring:Alerts:CooldownMinutes"] = "0",
            ["Monitoring:Alerts:RecoveryEnabled"] = "false",
            ["Monitoring:Alerts:RamThreshold"] = "101",
            ["Monitoring:Alerts:DiskThreshold"] = "101"
        };
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(settings).Build();
        var contentRoot = Path.Combine(Path.GetTempPath(), $"opseye-alert-overrides-{Guid.NewGuid():N}");
        Directory.CreateDirectory(contentRoot);
        try
        {
            var settingsRepository = new AlertSettingsRepository(new TestHostEnvironment(contentRoot));
            var dispatcher = new AlertDispatcher(NullLogger<AlertDispatcher>.Instance);
            using var evaluator = new AlertEvaluator(
                configuration,
                dispatcher,
                new AlertSuppressor(dbFactory: null!),
                settingsRepository,
                NullLogger<AlertEvaluator>.Instance);

            evaluator.Evaluate(CreateHost());
            Assert.Single(ReadAlerts(dispatcher));

            configuration["Monitoring:Alerts:Overrides:node-1:Enabled"] = "false";
            configuration.Reload();
            evaluator.Evaluate(CreateHost());
            Assert.Empty(ReadAlerts(dispatcher));

            configuration["Monitoring:Alerts:Overrides:node-1:Enabled"] = "true";
            configuration.Reload();
            evaluator.Evaluate(CreateHost());
            Assert.Single(ReadAlerts(dispatcher));
        }
        finally
        {
            Directory.Delete(contentRoot, recursive: true);
        }
    }

    [Fact]
    public void Evaluate_UsesAlertSettingsSavedWhileTheApplicationIsRunning()
    {
        var settings = new Dictionary<string, string?>
        {
            ["Monitoring:Alerts:Enabled"] = "true",
            ["Monitoring:Alerts:AnomalyEnabled"] = "false",
            ["Monitoring:Alerts:CpuThreshold"] = "80",
            ["Monitoring:Alerts:CpuDurationMinutes"] = "0",
            ["Monitoring:Alerts:CooldownMinutes"] = "0",
            ["Monitoring:Alerts:RecoveryEnabled"] = "false",
            ["Monitoring:Alerts:RamThreshold"] = "101",
            ["Monitoring:Alerts:DiskThreshold"] = "101"
        };
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(settings).Build();
        var contentRoot = Path.Combine(Path.GetTempPath(), $"opseye-alert-settings-reload-{Guid.NewGuid():N}");
        Directory.CreateDirectory(contentRoot);
        try
        {
            var settingsRepository = new AlertSettingsRepository(new TestHostEnvironment(contentRoot));
            var dispatcher = new AlertDispatcher(NullLogger<AlertDispatcher>.Instance);
            using var evaluator = new AlertEvaluator(
                configuration,
                dispatcher,
                new AlertSuppressor(dbFactory: null!),
                settingsRepository,
                NullLogger<AlertEvaluator>.Instance);

            evaluator.Evaluate(CreateHost());
            settingsRepository.Save(CreateSavedSettings(enabled: false));
            evaluator.Evaluate(CreateHost());
            var alertsAfterDisable = ReadAlerts(dispatcher);

            settingsRepository.Save(CreateSavedSettings(enabled: true));
            evaluator.Evaluate(CreateHost());
            var alertsAfterReenable = ReadAlerts(dispatcher);

            Assert.Single(alertsAfterDisable);
            Assert.Single(alertsAfterReenable);
            Assert.Equal(AlertType.Threshold, alertsAfterReenable[0].Type);
        }
        finally
        {
            Directory.Delete(contentRoot, recursive: true);
        }
    }

    private static AlertSettings CreateSavedSettings(bool enabled) => new()
    {
        Enabled = enabled,
        CpuThreshold = 80,
        CpuDurationMinutes = 0,
        CooldownMinutes = 0,
        RecoveryEnabled = false,
        RamThreshold = 101,
        DiskThreshold = 101
    };

    private static MonitoringInfo CreateHost() => new()
    {
        Hostname = "node-1",
        Dynamic = new DynamicInfo
        {
            CpuInfo = new CpuInfo { Usage = 90 },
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
