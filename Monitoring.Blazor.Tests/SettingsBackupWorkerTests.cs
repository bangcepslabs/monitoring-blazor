using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Monitoring.Blazor.Services;
using Xunit;

namespace Monitoring.Blazor.Tests;

public sealed class SettingsBackupWorkerTests
{
    [Fact]
    public async Task CreateBackupIfNeededAsync_WhenArchiveCreationReturnsNull_ReportsFailureForRetry()
    {
        var root = Path.Combine(Path.GetTempPath(), $"settings-backup-worker-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        try
        {
            var fileUsedAsDirectory = Path.Combine(root, "not-a-directory");
            await File.WriteAllTextAsync(fileUsedAsDirectory, "blocker");
            var configuration = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["Monitoring:BackupDirectory"] = Path.Combine(fileUsedAsDirectory, "archives")
                })
                .Build();
            var archiveService = new SettingsBackupArchiveService(
                backupService: null!,
                configuration,
                NullLogger<SettingsBackupArchiveService>.Instance);
            var worker = new SettingsBackupWorker(archiveService, NullLogger<SettingsBackupWorker>.Instance);

            var succeeded = await worker.CreateBackupIfNeededAsync(CancellationToken.None);

            Assert.False(succeeded);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }
}
