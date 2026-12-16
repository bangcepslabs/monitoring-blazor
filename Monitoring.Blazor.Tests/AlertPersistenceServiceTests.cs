using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Monitoring.Blazor.Models;
using Monitoring.Blazor.Services;
using Xunit;

namespace Monitoring.Blazor.Tests;

public sealed class AlertPersistenceServiceTests
{
    [Fact]
    public async Task PersistAsync_WhenFirstAttemptFails_RetriesAndPersistsAlert()
    {
        var factory = new TestDbContextFactory($"alert-retry-{Guid.NewGuid():N}", failuresBeforeSuccess: 1);
        var health = new MonitoringHealthState();
        var service = new AlertPersistenceService(factory, NullLogger<AlertPersistenceService>.Instance, health);

        var persisted = await service.PersistAsync(CreateMessage(), CancellationToken.None);

        Assert.True(persisted);
        Assert.Equal(2, factory.CreateAttempts);
        Assert.NotNull(health.Get("alert-persistence").LastSuccessUtc);
        await using var db = factory.CreateDbContext();
        Assert.Equal(1, await db.AlertEvents.CountAsync());
    }

    [Fact]
    public async Task PersistAsync_WhenSameMessageIsRepeated_DoesNotInsertDuplicateEvent()
    {
        var factory = new TestDbContextFactory($"alert-idempotency-{Guid.NewGuid():N}");
        var service = new AlertPersistenceService(
            factory,
            NullLogger<AlertPersistenceService>.Instance,
            new MonitoringHealthState());
        var message = CreateMessage();

        Assert.True(await service.PersistAsync(message, CancellationToken.None));
        Assert.True(await service.PersistAsync(message, CancellationToken.None));

        await using var db = factory.CreateDbContext();
        var events = await db.AlertEvents.ToListAsync();
        var alert = Assert.Single(events);
        Assert.Equal(message.PersistenceId, alert.AlertId);
    }

    [Fact]
    public async Task PersistAsync_WhenChannelsAreConfigured_PersistsPerChannelOutboxWithTheAlert()
    {
        var factory = new TestDbContextFactory($"alert-outbox-{Guid.NewGuid():N}");
        var service = new AlertPersistenceService(
            factory,
            NullLogger<AlertPersistenceService>.Instance,
            new MonitoringHealthState());
        var message = CreateMessage();

        Assert.True(await service.PersistAsync(message, ["Dooray", "Slack"], CancellationToken.None));

        await using var db = factory.CreateDbContext();
        var alert = Assert.Single(await db.AlertEvents.ToListAsync());
        var deliveries = await db.AlertNotificationOutbox.OrderBy(item => item.Channel).ToListAsync();
        Assert.Equal(["Dooray", "Slack"], deliveries.Select(item => item.Channel));
        Assert.All(deliveries, item =>
        {
            Assert.Equal(message.PersistenceId, item.AlertId);
            Assert.Equal(0, item.AttemptCount);
            Assert.Null(item.CompletedUtc);
            Assert.Contains(message.Hostname, item.PayloadJson);
        });
        Assert.Equal(alert.AlertId, deliveries[0].AlertId);
    }

    [Fact]
    public async Task PersistAsync_WhenAllAttemptsFail_StopsAtConfiguredLimit()
    {
        var factory = new TestDbContextFactory($"alert-fail-{Guid.NewGuid():N}", failuresBeforeSuccess: int.MaxValue);
        var health = new MonitoringHealthState();
        var logger = new RecordingLogger();
        var service = new AlertPersistenceService(factory, logger, health);

        var persisted = await service.PersistAsync(CreateMessage(), CancellationToken.None);

        Assert.False(persisted);
        Assert.Equal(AlertPersistenceService.MaxAttempts, factory.CreateAttempts);
        Assert.NotNull(health.Get("alert-persistence").LastFailureUtc);
        Assert.Equal(AlertPersistenceService.MaxAttempts, logger.Events.Count);
        Assert.All(logger.Events, entry =>
        {
            Assert.Null(entry.Exception);
            Assert.Contains(nameof(InvalidOperationException), entry.Message, StringComparison.Ordinal);
            Assert.DoesNotContain("Synthetic database unavailability", entry.Message, StringComparison.Ordinal);
        });
        Assert.Contains("persistence failed", logger.Events[^1].Message, StringComparison.Ordinal);
    }

    private static AlertMessage CreateMessage() => new(
        "host-1", "127.0.0.1", "Windows", "CPU", 95, 80,
        "CPU threshold exceeded", AlertType.Threshold, DateTime.UtcNow);

    private sealed class TestDbContextFactory(string databaseName, int failuresBeforeSuccess = 0)
        : IDbContextFactory<MonitoringDbContext>
    {
        public int CreateAttempts { get; private set; }

        public MonitoringDbContext CreateDbContext()
        {
            CreateAttempts++;
            if (CreateAttempts <= failuresBeforeSuccess)
            {
                throw new InvalidOperationException("Synthetic database unavailability.");
            }

            var options = new DbContextOptionsBuilder<MonitoringDbContext>()
                .UseInMemoryDatabase(databaseName)
                .Options;
            return new MonitoringDbContext(options);
        }

        public Task<MonitoringDbContext> CreateDbContextAsync(CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult(CreateDbContext());
        }
    }

    private sealed class RecordingLogger : ILogger<AlertPersistenceService>
    {
        public List<(string Message, Exception? Exception)> Events { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            Events.Add((formatter(state, exception), exception));
        }
    }
}
