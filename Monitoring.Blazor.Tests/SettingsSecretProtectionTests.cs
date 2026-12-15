using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Monitoring.Blazor.Services;
using Xunit;

namespace Monitoring.Blazor.Tests;

public sealed class SettingsSecretProtectionTests
{
    [Fact]
    public void NotificationSettings_EncryptsSecretsAndReadsThemBack()
    {
        var root = CreateDataDirectory();
        try
        {
            var repository = new NotificationSettingsRepository(CreateConfiguration(root), CreateProtector());
            var settings = new NotificationSettings
            {
                SlackWebhookUrl = "https://hooks.example.test/slack-secret",
                TeamsWebhookUrl = "https://hooks.example.test/teams-secret",
                DoorayApiToken = "dooray-secret",
                DiscordWebhookUrl = "https://hooks.example.test/discord-secret",
                KakaoWorkWebhookUrl = "https://hooks.example.test/kakaowork-secret",
                WebhookUrl = "https://hooks.example.test/generic-secret"
            };

            repository.Save(settings);

            var saved = File.ReadAllText(Path.Combine(root, "notification-settings.json"));
            Assert.DoesNotContain("slack-secret", saved);
            Assert.DoesNotContain("teams-secret", saved);
            Assert.DoesNotContain("dooray-secret", saved);
            Assert.DoesNotContain("discord-secret", saved);
            Assert.DoesNotContain("kakaowork-secret", saved);
            Assert.DoesNotContain("generic-secret", saved);
            var loaded = repository.Load(new NotificationSettings());
            Assert.Equal(settings.SlackWebhookUrl, loaded.SlackWebhookUrl);
            Assert.Equal(settings.TeamsWebhookUrl, loaded.TeamsWebhookUrl);
            Assert.Equal(settings.DoorayApiToken, loaded.DoorayApiToken);
            Assert.Equal(settings.DiscordWebhookUrl, loaded.DiscordWebhookUrl);
            Assert.Equal(settings.KakaoWorkWebhookUrl, loaded.KakaoWorkWebhookUrl);
            Assert.Equal(settings.WebhookUrl, loaded.WebhookUrl);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void EmailSettings_LoadMigratesLegacyPlaintextToEncryptedStorage()
    {
        var root = CreateDataDirectory();
        try
        {
            File.WriteAllText(Path.Combine(root, "email-settings.json"), "{\"SmtpPassword\":\"legacy-smtp-secret\"}");
            var repository = new EmailSettingsRepository(CreateConfiguration(root), CreateProtector());

            var loaded = repository.Load(new EmailSettings());

            Assert.Equal("legacy-smtp-secret", loaded.SmtpPassword);
            Assert.DoesNotContain("legacy-smtp-secret", File.ReadAllText(Path.Combine(root, "email-settings.json")));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void EmailSettings_ReadinessCheckFindsEnabledLinkFeaturesWithoutMigratingSecrets()
    {
        var root = CreateDataDirectory();
        try
        {
            var path = Path.Combine(root, "email-settings.json");
            const string json = "{\"Enabled\":true,\"VerificationEnabled\":true,\"SmtpPassword\":{\"opaque\":\"secret\"}}";
            File.WriteAllText(path, json);
            var repository = new EmailSettingsRepository(CreateConfiguration(root), CreateProtector());

            var linksEnabled = repository.AreEmailLinksEnabled(new EmailSettings());

            Assert.True(linksEnabled);
            Assert.Equal(json, File.ReadAllText(path));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void SqlTargetSettings_EncryptsPasswordsAndReadsThemBack()
    {
        var root = CreateDataDirectory();
        try
        {
            var repository = new SqlTargetSettingsRepository(CreateConfiguration(root), CreateProtector());
            repository.ReplaceAll(new Dictionary<string, SqlTargetSettings>(StringComparer.OrdinalIgnoreCase)
            {
                ["db-host"] = new() { Server = "db-host", Username = "ops", Password = "sql-secret" }
            });

            Assert.DoesNotContain("sql-secret", File.ReadAllText(Path.Combine(root, "sql-target-settings.json")));
            Assert.Equal("sql-secret", repository.LoadAll()["db-host"].Password);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void DataProtectionRegistration_PersistsKeysUnderDataDirectoryForRestartRecovery()
    {
        var root = CreateDataDirectory();
        try
        {
            var configuration = CreateConfiguration(root);
            var firstServices = new ServiceCollection();
            firstServices.AddOpsEyeDataProtection(configuration, "OpsEye.Tests");
            using var firstProvider = firstServices.BuildServiceProvider();
            var protector = firstProvider.GetRequiredService<SettingsSecretProtector>();
            var encrypted = protector.Protect("persistent-secret");

            var keysDirectory = Path.Combine(root, "protection-keys");
            var keyFiles = Directory.GetFiles(keysDirectory, "*.xml");
            Assert.NotEmpty(keyFiles);
            if (OperatingSystem.IsWindows())
            {
                Assert.Contains("encryptedSecret", File.ReadAllText(keyFiles[0]), StringComparison.OrdinalIgnoreCase);
            }

            var restartedServices = new ServiceCollection();
            restartedServices.AddOpsEyeDataProtection(configuration, "OpsEye.Tests");
            using var restartedProvider = restartedServices.BuildServiceProvider();
            Assert.Equal("persistent-secret", restartedProvider.GetRequiredService<SettingsSecretProtector>().Unprotect(encrypted));

            if (OperatingSystem.IsLinux() || OperatingSystem.IsMacOS())
            {
                Assert.Equal(
                    UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute,
                    File.GetUnixFileMode(keysDirectory));
            }
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    private static string CreateDataDirectory()
    {
        var root = Path.Combine(Path.GetTempPath(), $"opseye-secret-test-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        return root;
    }

    private static IConfiguration CreateConfiguration(string root) => new ConfigurationBuilder()
        .AddInMemoryCollection(new Dictionary<string, string?> { ["Monitoring:DataDirectory"] = root })
        .Build();

    private static SettingsSecretProtector CreateProtector() =>
        new(new EphemeralDataProtectionProvider());
}
