using Microsoft.Extensions.Configuration;
using Monitoring.Blazor.Services;
using Xunit;

namespace Monitoring.Blazor.Tests;

public sealed class IisLogWorkspaceStorageLimitTests
{
    [Fact]
    public async Task CreateAsync_RejectsAWorkspaceThatWouldExceedConfiguredTotalStorage()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"iis-quota-test-{Guid.NewGuid():N}");
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Monitoring:DataDirectory"] = directory,
                ["Monitoring:LogWorkspace:MaxTotalBytes"] = (1_500L * 1024).ToString()
            })
            .Build();
        var store = new IisLogWorkspaceStore(configuration);

        try
        {
            string firstId;
            await using (var first = await store.CreateAsync(0, DateTime.UtcNow, CancellationToken.None, "member-1"))
            {
                firstId = first.Id;
                await first.CompleteAsync(CancellationToken.None);
            }

            var exception = await Record.ExceptionAsync(async () =>
            {
                await using var rejected = await store.CreateAsync(0, DateTime.UtcNow, CancellationToken.None, "member-2");
            });
            Assert.IsType<IOException>(exception);

            await store.DeleteAsync(firstId, ownerId: "member-1");
        }
        finally
        {
            if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true);
        }
    }
}
