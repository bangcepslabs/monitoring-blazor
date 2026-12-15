using Microsoft.Extensions.Configuration;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Monitoring.Blazor.Services;
using System.Text.Json;
using Xunit;

namespace Monitoring.Blazor.Tests;

public sealed class SettingsBackupServiceTests
{
    [Fact]
    public async Task CreateArchiveAsync_ConcurrentBackupsDoNotOverwriteEachOther()
    {
        var root = Path.Combine(Path.GetTempPath(), $"settings-backup-archive-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);

        try
        {
            var rig = CreateRig(root);
            var configuration = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["Monitoring:DataDirectory"] = Path.Combine(root, "data"),
                    ["Monitoring:BackupDirectory"] = Path.Combine(root, "archives")
                })
                .Build();
            var archiveService = new SettingsBackupArchiveService(
                rig.Service,
                configuration,
                NullLogger<SettingsBackupArchiveService>.Instance);

            var created = await Task.WhenAll(
                archiveService.CreateArchiveAsync(),
                archiveService.CreateArchiveAsync());

            Assert.All(created, Assert.NotNull);
            Assert.Equal(2, created.Select(item => item!.FileName).Distinct(StringComparer.Ordinal).Count());
            Assert.Equal(2, archiveService.GetRecentArchives().Count);
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void CreateBackup_ExcludesSecretsAndRestoreKeepsLocalValues()
    {
        var root = Path.Combine(Path.GetTempPath(), $"settings-backup-{Guid.NewGuid():N}");
        var destinationRoot = Path.Combine(Path.GetTempPath(), $"settings-backup-target-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        Directory.CreateDirectory(destinationRoot);

        try
        {
            var source = CreateRig(root);
            source.Email.Save(new EmailSettings { SmtpPassword = "smtp-secret-value" });
            source.Notifications.Save(new NotificationSettings
            {
                SlackWebhookUrl = "slack-secret-value",
                TeamsWebhookUrl = "teams-secret-value",
                DoorayApiToken = "dooray-secret-value",
                DiscordWebhookUrl = "discord-secret-value",
                KakaoWorkWebhookUrl = "kakaowork-secret-value",
                WebhookUrl = "generic-secret-value"
            });
            source.SqlTargets.ReplaceAll(new Dictionary<string, SqlTargetSettings>
            {
                ["db-host"] = new() { Server = "db-host", Username = "ops", Password = "sql-secret-value" }
            });

            var backup = source.Service.CreateBackup();
            var json = JsonSerializer.Serialize(backup);

            Assert.DoesNotContain("smtp-secret-value", json);
            Assert.DoesNotContain("slack-secret-value", json);
            Assert.DoesNotContain("teams-secret-value", json);
            Assert.DoesNotContain("dooray-secret-value", json);
            Assert.DoesNotContain("discord-secret-value", json);
            Assert.DoesNotContain("kakaowork-secret-value", json);
            Assert.DoesNotContain("generic-secret-value", json);
            Assert.DoesNotContain("sql-secret-value", json);

            source.Service.Restore(backup);
            Assert.Equal("smtp-secret-value", source.Email.Load(new EmailSettings()).SmtpPassword);
            Assert.Equal("slack-secret-value", source.Notifications.Load(new NotificationSettings()).SlackWebhookUrl);
            Assert.Equal("dooray-secret-value", source.Notifications.Load(new NotificationSettings()).DoorayApiToken);
            Assert.Equal("sql-secret-value", source.SqlTargets.LoadAll()["db-host"].Password);

            var destination = CreateRig(destinationRoot);
            destination.Service.Restore(backup);
            Assert.Null(destination.Email.Load(new EmailSettings()).SmtpPassword);
            Assert.Equal(string.Empty, destination.Notifications.Load(new NotificationSettings()).SlackWebhookUrl);
            Assert.Equal(string.Empty, destination.Notifications.Load(new NotificationSettings()).DoorayApiToken);
            Assert.Equal(string.Empty, destination.SqlTargets.LoadAll()["db-host"].Password);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
            Directory.Delete(destinationRoot, recursive: true);
        }
    }

    private static SettingsRig CreateRig(string root)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Monitoring:DataDirectory"] = Path.Combine(root, "data")
            })
            .Build();
        var environment = new TestHostEnvironment(root);
        var secretProtector = new SettingsSecretProtector(new EphemeralDataProtectionProvider());
        var alertSettings = new AlertSettingsRepository(environment);
        var emailSettings = new EmailSettingsRepository(configuration, secretProtector);
        var notificationSettings = new NotificationSettingsRepository(configuration, secretProtector);
        var runtimeSettings = new RuntimeSettingsRepository(configuration);
        var securitySettings = new SecuritySettingsRepository(configuration);
        var sqlTargetSettings = new SqlTargetSettingsRepository(configuration, secretProtector);
        var serverCatalog = new ServerCatalogRepository(configuration);
        var service = new SettingsBackupService(
            alertSettings,
            emailSettings,
            notificationSettings,
            runtimeSettings,
            securitySettings,
            sqlTargetSettings,
            serverCatalog,
            configuration);

        return new SettingsRig(service, emailSettings, notificationSettings, sqlTargetSettings);
    }

    private sealed record SettingsRig(
        SettingsBackupService Service,
        EmailSettingsRepository Email,
        NotificationSettingsRepository Notifications,
        SqlTargetSettingsRepository SqlTargets);

    private sealed class TestHostEnvironment(string contentRootPath) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = Environments.Development;
        public string ApplicationName { get; set; } = "OpsEye.Tests";
        public string ContentRootPath { get; set; } = contentRootPath;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }
}
