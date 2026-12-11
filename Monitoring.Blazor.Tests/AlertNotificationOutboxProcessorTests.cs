using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Monitoring.Blazor.Models;
using Monitoring.Blazor.Services;
using Xunit;

namespace Monitoring.Blazor.Tests;

public sealed class AlertNotificationOutboxProcessorTests
{
    [Fact]
    public async Task ProcessDueAsync_PersistsCompletedDeliveryBeforeSendingNextItem()
    {
        var factory = new OutboxDbContextFactory();
        var firstAlert = CreateAlert();
        var secondAlert = CreateAlert();
        await factory.SeedAsync(CreateOutbox(firstAlert));
        await factory.SeedAsync(CreateOutbox(secondAlert));
        var firstItemWasCompletedBeforeSecondSend = false;
        var sender = new RecordingSender(onSend: async sendCount =>
        {
            if (sendCount != 2)
                return;

            await using var db = await factory.CreateDbContextAsync();
            firstItemWasCompletedBeforeSecondSend = await db.AlertNotificationOutbox
                .Where(item => item.AlertId == firstAlert.PersistenceId)
                .AnyAsync(item => item.CompletedUtc != null);
        });
        var processor = CreateProcessor(factory, sender);

        var processed = await processor.ProcessDueAsync(CancellationToken.None);

        Assert.Equal(2, processed);
        Assert.True(firstItemWasCompletedBeforeSecondSend);
    }

    [Fact]
    public async Task ProcessDueAsync_WhenDeliverySucceeds_CompletesOutboxItem()
    {
        var factory = new OutboxDbContextFactory();
        var alert = CreateAlert();
        await factory.SeedAsync(CreateOutbox(alert));
        var sender = new RecordingSender();
        var processor = CreateProcessor(factory, sender);

        var processed = await processor.ProcessDueAsync(CancellationToken.None);

        Assert.Equal(1, processed);
        Assert.Equal(["Slack"], sender.SentChannels);
        await using var db = await factory.CreateDbContextAsync();
        var item = await db.AlertNotificationOutbox.SingleAsync();
        Assert.NotNull(item.CompletedUtc);
        Assert.Null(item.DeadLetteredUtc);
        Assert.Null(item.LeaseId);
        Assert.Null(item.LockedUntilUtc);
        Assert.Equal(0, item.AttemptCount);
    }

    [Fact]
    public async Task ProcessDueAsync_WhenAnotherInstanceHoldsLease_SkipsItem()
    {
        var factory = new OutboxDbContextFactory();
        var alert = CreateAlert();
        var item = CreateOutbox(alert);
        item.LeaseId = Guid.NewGuid();
        item.LockedUntilUtc = DateTime.UtcNow.AddMinutes(2);
        await factory.SeedAsync(item);
        var sender = new RecordingSender();
        var processor = CreateProcessor(factory, sender);

        var processed = await processor.ProcessDueAsync(CancellationToken.None);

        Assert.Equal(0, processed);
        Assert.Empty(sender.SentChannels);
        await using var db = await factory.CreateDbContextAsync();
        Assert.Equal(item.LeaseId, (await db.AlertNotificationOutbox.SingleAsync()).LeaseId);
    }

    [Fact]
    public async Task ProcessDueAsync_WhenDeliveryFails_SchedulesRetryWithoutStoringEndpointDetails()
    {
        var factory = new OutboxDbContextFactory();
        var alert = CreateAlert();
        await factory.SeedAsync(CreateOutbox(alert));
        var processor = CreateProcessor(factory, new RecordingSender(new HttpRequestException("Failed for https://hooks.example.test/secret")));

        await processor.ProcessDueAsync(CancellationToken.None);

        await using var db = await factory.CreateDbContextAsync();
        var item = await db.AlertNotificationOutbox.SingleAsync();
        Assert.Equal(1, item.AttemptCount);
        Assert.True(item.NextAttemptUtc > DateTime.UtcNow);
        Assert.Equal(nameof(HttpRequestException), item.LastError);
        Assert.DoesNotContain("hooks.example.test", item.LastError);
        Assert.Null(item.CompletedUtc);
        Assert.Null(item.DeadLetteredUtc);
        Assert.Null(item.LeaseId);
        Assert.Null(item.LockedUntilUtc);
    }

    [Fact]
    public async Task ProcessDueAsync_WhenMaximumAttemptIsReached_DeadLettersItem()
    {
        var factory = new OutboxDbContextFactory();
        var alert = CreateAlert();
        var item = CreateOutbox(alert);
        item.AttemptCount = AlertNotificationOutboxProcessor.MaxAttempts - 1;
        await factory.SeedAsync(item);
        var processor = CreateProcessor(factory, new RecordingSender(new HttpRequestException("unavailable")));

        await processor.ProcessDueAsync(CancellationToken.None);

        await using var db = await factory.CreateDbContextAsync();
        var dead = await db.AlertNotificationOutbox.SingleAsync();
        Assert.Equal(AlertNotificationOutboxProcessor.MaxAttempts, dead.AttemptCount);
        Assert.NotNull(dead.DeadLetteredUtc);
        Assert.Null(dead.CompletedUtc);
        Assert.Null(dead.LeaseId);
        Assert.Null(dead.LockedUntilUtc);
    }

    private static AlertNotificationOutboxProcessor CreateProcessor(OutboxDbContextFactory factory, RecordingSender sender) =>
        new(factory, sender, NullLogger<AlertNotificationOutboxProcessor>.Instance, new MonitoringHealthState());

    private static AlertMessage CreateAlert() => new(
        "host-1", "127.0.0.1", "Windows", "CPU", 95, 80,
        "CPU threshold exceeded", AlertType.Threshold, DateTime.UtcNow);

    private static AlertNotificationOutboxEntity CreateOutbox(AlertMessage alert) => new()
    {
        AlertId = alert.PersistenceId,
        Channel = "Slack",
        PayloadJson = JsonSerializer.Serialize(alert),
        AttemptCount = 0,
        NextAttemptUtc = DateTime.UtcNow.AddSeconds(-1),
        CreatedUtc = DateTime.UtcNow.AddSeconds(-1)
    };

    private sealed class RecordingSender(Exception? failure = null, Func<int, Task>? onSend = null) : IAlertNotificationSender
    {
        public List<string> SentChannels { get; } = [];
        public IReadOnlyList<string> GetConfiguredChannels() => ["Slack"];
        public Task SendChannelAsync(AlertMessage message, string channel, CancellationToken ct)
        {
            SentChannels.Add(channel);
            return SendAsync();

            async Task SendAsync()
            {
                if (onSend is not null)
                    await onSend(SentChannels.Count);
                if (failure is not null)
                    throw failure;
            }
        }
    }

    private sealed class OutboxDbContextFactory : IDbContextFactory<MonitoringDbContext>
    {
        private readonly string _databaseName = $"opseye-outbox-test-{Guid.NewGuid():N}";

        public MonitoringDbContext CreateDbContext() => new(new DbContextOptionsBuilder<MonitoringDbContext>()
            .UseInMemoryDatabase(_databaseName)
            .Options);

        public Task<MonitoringDbContext> CreateDbContextAsync(CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult(CreateDbContext());
        }

        public async Task SeedAsync(AlertNotificationOutboxEntity item)
        {
            await using var db = CreateDbContext();
            db.AlertNotificationOutbox.Add(item);
            await db.SaveChangesAsync();
        }
    }
}
