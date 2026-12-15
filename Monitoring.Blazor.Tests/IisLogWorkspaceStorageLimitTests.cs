using Microsoft.Extensions.Configuration;
using Monitoring.Blazor.Services;
using Xunit;

namespace Monitoring.Blazor.Tests;

public sealed class IisLogWorkspaceStorageLimitTests
{
    [Fact]
    public async Task CreateAsync_ConcurrentReservationsCannotExceedConfiguredTotalStorage()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"iis-quota-race-test-{Guid.NewGuid():N}");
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
            var startGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var attempts = Enumerable.Range(0, 16).Select(async index =>
            {
                await startGate.Task;
                try
                {
                    await using var writer = await store.CreateAsync(
                        0, DateTime.UtcNow, CancellationToken.None, $"member-{index}");
                    await writer.CompleteAsync(CancellationToken.None);
                    return (index, Id: writer.Id);
                }
                catch (IOException)
                {
                    return (index, Id: (string?)null);
                }
            }).ToArray();

            startGate.SetResult();
            var results = await Task.WhenAll(attempts);
            var accepted = results.Where(result => result.Id is not null).ToArray();

            Assert.Single(accepted);
            await store.DeleteAsync(accepted[0].Id, ownerId: $"member-{accepted[0].index}");
        }
        finally
        {
            if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true);
        }
    }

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
