using Microsoft.Extensions.Configuration;
using Monitoring.Blazor.Models;
using Monitoring.Blazor.Services;
using Xunit;

namespace Monitoring.Blazor.Tests;

public sealed class IisLogWorkspaceOwnershipTests
{
    [Fact]
    public async Task WorkspaceOperations_DoNotCreateFilesForUnknownIds()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"iis-owner-test-{Guid.NewGuid():N}");
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["Monitoring:DataDirectory"] = directory })
            .Build();
        var store = new IisLogWorkspaceStore(configuration);
        var workspaceId = Guid.NewGuid().ToString("N");
        var workspacePath = Path.Combine(directory, "iis-log-workspaces", $"{workspaceId}.sqlite");

        try
        {
            Assert.False(await store.CanAccessAsync(workspaceId, "member-1"));
            await Assert.ThrowsAsync<UnauthorizedAccessException>(
                () => store.GetCountAsync(workspaceId, new IisLogFilterCriteria(), ownerId: "member-1"));
            Assert.False(File.Exists(workspacePath));
        }
        finally
        {
            if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task WorkspaceOperations_AreLimitedToTheCreatingOwner()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"iis-owner-test-{Guid.NewGuid():N}");
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["Monitoring:DataDirectory"] = directory })
            .Build();
        var store = new IisLogWorkspaceStore(configuration);

        try
        {
            await using var writer = await store.CreateAsync(0, DateTime.UtcNow, CancellationToken.None, "member-1");
            await writer.AppendAsync(
                [new ParsedLogRow { Date = "2026-12-11", Time = "01:00:00", Ip = "192.0.2.10", Uri = "/private" }],
                CancellationToken.None);
            await writer.CompleteAsync(CancellationToken.None);

            Assert.True(await store.CanAccessAsync(writer.Id, "member-1"));
            Assert.False(await store.CanAccessAsync(writer.Id, "member-2"));
            Assert.Equal(1, await store.GetCountAsync(writer.Id, new IisLogFilterCriteria(), ownerId: "member-1"));
            await Assert.ThrowsAsync<UnauthorizedAccessException>(
                () => store.GetCountAsync(writer.Id, new IisLogFilterCriteria(), ownerId: "member-2"));

            await store.DeleteAsync(writer.Id, ownerId: "member-2");
            Assert.True(await store.CanAccessAsync(writer.Id, "member-1"));
        }
        finally
        {
            if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true);
        }
    }
}
