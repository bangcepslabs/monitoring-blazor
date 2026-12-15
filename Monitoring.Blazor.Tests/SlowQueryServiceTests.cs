using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Monitoring.Blazor.Services;
using Xunit;

namespace Monitoring.Blazor.Tests;

public sealed class SlowQueryServiceTests
{
    [Fact]
    public void GetSqlTargetSummaries_ReturnsConfiguredTargetsWithoutCredentials()
    {
        var dataDirectory = Path.Combine(Path.GetTempPath(), $"opseye-sql-target-summaries-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dataDirectory);
        try
        {
            var configuration = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["Monitoring:DataDirectory"] = dataDirectory,
                    ["Monitoring:SqlTargets:node-2"] = "Server=config-db;Database=configured",
                    ["ConnectionStrings:MonitoringDb"] = "Server=shared-db;Database=monitoring"
                })
                .Build();
            var repository = new SqlTargetSettingsRepository(
                configuration,
                new SettingsSecretProtector(new EphemeralDataProtectionProvider()));
            repository.Save("node-1", new SqlTargetSettings
            {
                Server = "db.internal",
                Database = "monitoring",
                Username = "service-user",
                Password = "secret-value"
            });
            var service = new SlowQueryService(
                configuration,
                NullLogger<SlowQueryService>.Instance,
                repository,
                auditLogService: null!);

            var summaries = service.GetSqlTargetSummaries(["node-1", "node-2", "node-3", "node-4"]);

            Assert.Equal(4, summaries.Count);
            Assert.Equal(new SqlTargetSummary("db.internal", "monitoring"), summaries["node-1"]);
            Assert.Equal(new SqlTargetSummary("config-db", "configured"), summaries["node-2"]);
            Assert.Equal(new SqlTargetSummary("shared-db", "monitoring"), summaries["node-3"]);
            Assert.Equal(new SqlTargetSummary("shared-db", "monitoring"), summaries["node-4"]);
        }
        finally
        {
            Directory.Delete(dataDirectory, recursive: true);
        }
    }
}
