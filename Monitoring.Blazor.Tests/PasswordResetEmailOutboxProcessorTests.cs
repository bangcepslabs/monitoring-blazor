using Microsoft.AspNetCore.DataProtection;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.DependencyInjection;
using Monitoring.Blazor.Models;
using Monitoring.Blazor.Services;
using Xunit;

namespace Monitoring.Blazor.Tests;

public sealed class PasswordResetEmailOutboxProcessorTests
{
    [Fact]
    public void OutboxService_ProtectsAddressAndResetTokenUntilDelivery()
    {
        var outboxService = new PasswordResetEmailOutboxService(new EphemeralDataProtectionProvider());
        const string email = "person@example.test";
        const string resetUrl = "https://opseye.example/reset-password?token=secret-token";

        var nowUtc = DateTime.UtcNow;
        var item = outboxService.Create(email, "Example Person", resetUrl, nowUtc.AddMinutes(30), nowUtc);
        var payload = outboxService.ReadPayload(item);

        Assert.DoesNotContain(email, item.ProtectedPayload, StringComparison.Ordinal);
        Assert.DoesNotContain("secret-token", item.ProtectedPayload, StringComparison.Ordinal);
        Assert.Equal(email, payload.EmailAddress);
        Assert.Equal("Example Person", payload.DisplayName);
        Assert.Equal(resetUrl, payload.ResetUrl);
    }

    [Fact]
    public void ProtectedPayloadCanBeReadAfterServiceRestart()
    {
        var root = Path.Combine(Path.GetTempPath(), $"opseye-reset-outbox-keys-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        try
        {
            var configuration = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?> { ["Monitoring:DataDirectory"] = root })
                .Build();
            PasswordResetEmailOutboxEntity item;
            using (var firstProvider = CreateOutboxProvider(configuration))
            {
                item = firstProvider.GetRequiredService<PasswordResetEmailOutboxService>().Create(
                    "person@example.test", "Example Person", "https://opseye.example/reset-password?token=restart-token", DateTime.UtcNow.AddMinutes(30), DateTime.UtcNow);
            }

            using var restartedProvider = CreateOutboxProvider(configuration);
            var payload = restartedProvider.GetRequiredService<PasswordResetEmailOutboxService>().ReadPayload(item);

            Assert.Equal("person@example.test", payload.EmailAddress);
            Assert.Contains("restart-token", payload.ResetUrl, StringComparison.Ordinal);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task ProcessDueAsync_WhenDeliverySucceeds_CompletesAndClearsProtectedPayload()
    {
        using var factory = new OutboxDbContextFactory();
        var outboxService = new PasswordResetEmailOutboxService(new EphemeralDataProtectionProvider());
        var item = outboxService.Create(
            "person@example.test", "Example Person", "https://opseye.example/reset-password?token=secret-token", DateTime.UtcNow.AddMinutes(30), DateTime.UtcNow.AddSeconds(-1));
        await factory.SeedAsync(item);
        var sender = new RecordingSender();
        var processor = CreateProcessor(factory, outboxService, sender);

        var processed = await processor.ProcessDueAsync(CancellationToken.None);

        Assert.Equal(1, processed);
        Assert.Equal(["person@example.test"], sender.Addresses);
        await using var db = factory.CreateDbContext();
        var saved = await db.PasswordResetEmailOutbox.SingleAsync();
        Assert.NotNull(saved.CompletedUtc);
        Assert.Null(saved.ProtectedPayload);
        Assert.Null(saved.DeadLetteredUtc);
        Assert.Null(saved.LeaseId);
        Assert.Null(saved.LockedUntilUtc);
    }

    [Fact]
    public async Task ProcessDueAsync_WhenDeliveryFails_StoresOnlyErrorTypeAndSchedulesRetry()
    {
        using var factory = new OutboxDbContextFactory();
        var outboxService = new PasswordResetEmailOutboxService(new EphemeralDataProtectionProvider());
        await factory.SeedAsync(outboxService.Create(
            "person@example.test", null, "https://opseye.example/reset-password?token=secret-token", DateTime.UtcNow.AddMinutes(30), DateTime.UtcNow.AddSeconds(-1)));
        var processor = CreateProcessor(factory, outboxService,
            new RecordingSender(failure: new InvalidOperationException("SMTP host smtp-secret.internal rejected token secret-token")));

        await processor.ProcessDueAsync(CancellationToken.None);

        await using var db = factory.CreateDbContext();
        var saved = await db.PasswordResetEmailOutbox.SingleAsync();
        Assert.Equal(1, saved.AttemptCount);
        Assert.True(saved.NextAttemptUtc > DateTime.UtcNow);
        Assert.Equal(nameof(InvalidOperationException), saved.LastError);
        Assert.DoesNotContain("smtp-secret", saved.LastError, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("secret-token", saved.LastError, StringComparison.Ordinal);
        Assert.Null(saved.CompletedUtc);
        Assert.Null(saved.DeadLetteredUtc);
        Assert.Null(saved.LeaseId);
        Assert.Null(saved.LockedUntilUtc);
    }

    [Fact]
    public async Task ProcessDueAsync_WhenMaximumAttemptIsReached_DeadLettersAndClearsProtectedPayload()
    {
        using var factory = new OutboxDbContextFactory();
        var outboxService = new PasswordResetEmailOutboxService(new EphemeralDataProtectionProvider());
        var item = outboxService.Create(
            "person@example.test", null, "https://opseye.example/reset-password?token=secret-token", DateTime.UtcNow.AddMinutes(30), DateTime.UtcNow.AddSeconds(-1));
        item.AttemptCount = PasswordResetEmailOutboxProcessor.MaxAttempts - 1;
        await factory.SeedAsync(item);
        var processor = CreateProcessor(factory, outboxService, new RecordingSender(failure: new IOException("SMTP unavailable.")));

        await processor.ProcessDueAsync(CancellationToken.None);

        await using var db = factory.CreateDbContext();
        var saved = await db.PasswordResetEmailOutbox.SingleAsync();
        Assert.Equal(PasswordResetEmailOutboxProcessor.MaxAttempts, saved.AttemptCount);
        Assert.NotNull(saved.DeadLetteredUtc);
        Assert.Null(saved.CompletedUtc);
        Assert.Null(saved.ProtectedPayload);
        Assert.Null(saved.LeaseId);
        Assert.Null(saved.LockedUntilUtc);
    }

    [Fact]
    public async Task ProcessDueAsync_WhenDeliveryIsDisabled_KeepsPayloadAndDefersWithoutUsingAttempt()
    {
        using var factory = new OutboxDbContextFactory();
        var outboxService = new PasswordResetEmailOutboxService(new EphemeralDataProtectionProvider());
        var item = outboxService.Create(
            "person@example.test", null, "https://opseye.example/reset-password?token=secret-token", DateTime.UtcNow.AddMinutes(30), DateTime.UtcNow.AddSeconds(-1));
        await factory.SeedAsync(item);
        var processor = CreateProcessor(factory, outboxService, new RecordingSender(result: PasswordResetEmailSendResult.Disabled));

        await processor.ProcessDueAsync(CancellationToken.None);

        await using var db = factory.CreateDbContext();
        var saved = await db.PasswordResetEmailOutbox.SingleAsync();
        Assert.Equal(0, saved.AttemptCount);
        Assert.True(saved.NextAttemptUtc > DateTime.UtcNow);
        Assert.Equal("EmailDeliveryDisabled", saved.LastError);
        Assert.NotNull(saved.ProtectedPayload);
        Assert.Null(saved.CompletedUtc);
        Assert.Null(saved.DeadLetteredUtc);
        Assert.Null(saved.LeaseId);
        Assert.Null(saved.LockedUntilUtc);
    }

    [Fact]
    public async Task ProcessDueAsync_WhenResetTokenExpired_DiscardsPayloadWithoutSending()
    {
        using var factory = new OutboxDbContextFactory();
        var outboxService = new PasswordResetEmailOutboxService(new EphemeralDataProtectionProvider());
        var nowUtc = DateTime.UtcNow;
        await factory.SeedAsync(outboxService.Create(
            "person@example.test", null, "https://opseye.example/reset-password?token=expired-token", nowUtc.AddSeconds(-1), nowUtc.AddSeconds(-2)));
        var sender = new RecordingSender();
        var processor = CreateProcessor(factory, outboxService, sender);

        await processor.ProcessDueAsync(CancellationToken.None);

        Assert.Empty(sender.Addresses);
        await using var db = factory.CreateDbContext();
        var saved = await db.PasswordResetEmailOutbox.SingleAsync();
        Assert.NotNull(saved.DeadLetteredUtc);
        Assert.Equal("ResetTokenExpired", saved.LastError);
        Assert.Null(saved.ProtectedPayload);
        Assert.Null(saved.CompletedUtc);
    }

    [Fact]
    public async Task ProcessDueAsync_WhenLeaseChangesDuringDelivery_DoesNotOverwriteNewOwner()
    {
        using var factory = new OutboxDbContextFactory();
        var outboxService = new PasswordResetEmailOutboxService(new EphemeralDataProtectionProvider());
        var item = outboxService.Create(
            "person@example.test", null, "https://opseye.example/reset-password?token=secret-token", DateTime.UtcNow.AddMinutes(30), DateTime.UtcNow.AddSeconds(-1));
        await factory.SeedAsync(item);
        var replacementLease = Guid.NewGuid();
        var sender = new RecordingSender(onSend: async () =>
        {
            await using var db = factory.CreateDbContext();
            await db.PasswordResetEmailOutbox
                .Where(candidate => candidate.Id == item.Id)
                .ExecuteUpdateAsync(setters => setters
                    .SetProperty(candidate => candidate.LeaseId, (Guid?)replacementLease)
                    .SetProperty(candidate => candidate.LockedUntilUtc, (DateTime?)DateTime.UtcNow.AddMinutes(2)));
        });
        var processor = CreateProcessor(factory, outboxService, sender);

        await processor.ProcessDueAsync(CancellationToken.None);

        await using var verifyDb = factory.CreateDbContext();
        var saved = await verifyDb.PasswordResetEmailOutbox.SingleAsync();
        Assert.Equal(replacementLease, saved.LeaseId);
        Assert.NotNull(saved.LockedUntilUtc);
        Assert.NotNull(saved.ProtectedPayload);
        Assert.Null(saved.CompletedUtc);
    }

    private static PasswordResetEmailOutboxProcessor CreateProcessor(
        OutboxDbContextFactory factory,
        PasswordResetEmailOutboxService outboxService,
        RecordingSender sender) =>
        new(factory, outboxService, sender, NullLogger<PasswordResetEmailOutboxProcessor>.Instance);

    private static ServiceProvider CreateOutboxProvider(IConfiguration configuration)
    {
        var services = new ServiceCollection();
        services.AddOpsEyeDataProtection(configuration, "OpsEye.PasswordResetOutbox.Tests");
        services.AddSingleton<PasswordResetEmailOutboxService>();
        return services.BuildServiceProvider();
    }

    private sealed class RecordingSender(
        Exception? failure = null,
        PasswordResetEmailSendResult result = PasswordResetEmailSendResult.Sent,
        Func<Task>? onSend = null) : IPasswordResetEmailSender
    {
        public List<string> Addresses { get; } = [];

        public async Task<PasswordResetEmailSendResult> SendPasswordResetEmailAsync(string toAddress, string resetUrl, string? displayName, CancellationToken ct)
        {
            Addresses.Add(toAddress);
            if (onSend is not null)
            {
                await onSend();
            }
            if (failure is not null)
            {
                throw failure;
            }
            return result;
        }
    }

    private sealed class OutboxDbContextFactory : IDbContextFactory<MonitoringDbContext>, IDisposable
    {
        private readonly string _databasePath = Path.Combine(Path.GetTempPath(), $"opseye-password-reset-outbox-{Guid.NewGuid():N}.db");

        public MonitoringDbContext CreateDbContext() => new(new DbContextOptionsBuilder<MonitoringDbContext>()
            .UseSqlite($"Data Source={_databasePath}")
            .Options);

        public Task<MonitoringDbContext> CreateDbContextAsync(CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult(CreateDbContext());
        }

        public async Task SeedAsync(PasswordResetEmailOutboxEntity item)
        {
            await using var db = CreateDbContext();
            await db.Database.EnsureCreatedAsync();
            db.PasswordResetEmailOutbox.Add(item);
            await db.SaveChangesAsync();
        }

        public void Dispose()
        {
            SqliteConnection.ClearAllPools();
            if (File.Exists(_databasePath))
            {
                File.Delete(_databasePath);
            }
        }
    }
}
