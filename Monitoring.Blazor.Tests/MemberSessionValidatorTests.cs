using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Monitoring.Blazor.Models;
using Monitoring.Blazor.Services;
using Xunit;

namespace Monitoring.Blazor.Tests;

public sealed class MemberSessionValidatorTests
{
    [Fact]
    public async Task IsValidAsync_ThrottlesLastSeenWritesButKeepsSessionValidationFresh()
    {
        var factory = new TestDbContextFactory();
        var now = DateTime.UtcNow;
        await using (var db = factory.CreateDbContext())
        {
            db.Members.Add(new MemberEntity { Id = 7, UserName = "operator", IsActive = true, CreatedUtc = now.AddDays(-1) });
            db.MemberSessions.Add(new MemberSessionEntity
            {
                Id = 11,
                SessionId = SessionTokenHash.Hash("valid-session"),
                MemberId = 7,
                CreatedUtc = now.AddHours(-1),
                LastSeenUtc = now.AddMinutes(-1),
                ExpiresUtc = now.AddHours(1)
            });
            await db.SaveChangesAsync();
        }

        var validator = new MemberSessionValidator(factory);

        Assert.True(await validator.IsValidAsync("valid-session", 7));

        await using var verificationDb = factory.CreateDbContext();
        Assert.Equal(now.AddMinutes(-1), await verificationDb.MemberSessions.Select(session => session.LastSeenUtc).SingleAsync());
    }

    [Fact]
    public async Task IsValidAsync_RejectsRevokedSessionsImmediatelyAndRefreshesStaleLastSeen()
    {
        var factory = new TestDbContextFactory();
        var now = DateTime.UtcNow;
        await using (var db = factory.CreateDbContext())
        {
            db.Members.Add(new MemberEntity { Id = 7, UserName = "operator", IsActive = true, CreatedUtc = now.AddDays(-1) });
            db.MemberSessions.AddRange(
                new MemberSessionEntity
                {
                    Id = 11,
                    SessionId = "old-session",
                    MemberId = 7,
                    CreatedUtc = now.AddHours(-1),
                    LastSeenUtc = now.AddMinutes(-10),
                    ExpiresUtc = now.AddHours(1)
                },
                new MemberSessionEntity
                {
                    Id = 12,
                    SessionId = "revoked-session",
                    MemberId = 7,
                    CreatedUtc = now.AddHours(-1),
                    LastSeenUtc = now.AddMinutes(-1),
                    ExpiresUtc = now.AddHours(1),
                    RevokedUtc = now.AddSeconds(-1)
                });
            await db.SaveChangesAsync();
        }

        var validator = new MemberSessionValidator(factory);

        Assert.True(await validator.IsValidAsync("old-session", 7));
        Assert.False(await validator.IsValidAsync("revoked-session", 7));

        await using var verificationDb = factory.CreateDbContext();
        var upgradedSession = await verificationDb.MemberSessions.SingleAsync(session => session.Id == 11);
        Assert.Equal(SessionTokenHash.Hash("old-session"), upgradedSession.SessionId);
        Assert.True(upgradedSession.LastSeenUtc > now.AddMinutes(-5));
    }

    [Fact]
    public async Task IsValidAsync_ValidatesHashedSessionTokensWithoutStoringTheBearerToken()
    {
        var factory = new TestDbContextFactory();
        var now = DateTime.UtcNow;
        const string token = "a-raw-session-token";
        await using (var db = factory.CreateDbContext())
        {
            db.Members.Add(new MemberEntity { Id = 7, UserName = "operator", IsActive = true, CreatedUtc = now.AddDays(-1) });
            db.MemberSessions.Add(new MemberSessionEntity
            {
                Id = 11,
                SessionId = SessionTokenHash.Hash(token),
                MemberId = 7,
                CreatedUtc = now.AddHours(-1),
                LastSeenUtc = now.AddMinutes(-1),
                ExpiresUtc = now.AddHours(1)
            });
            await db.SaveChangesAsync();
        }

        var validator = new MemberSessionValidator(factory);

        Assert.True(await validator.IsValidAsync(token, 7));
        Assert.False(await validator.IsValidAsync("some-other-token", 7));
    }

    [Fact]
    public async Task RevokeCurrentSessionAsync_InvalidatesHashedAndLegacySessionTokens()
    {
        var factory = new TestDbContextFactory();
        var now = DateTime.UtcNow;
        await using (var db = factory.CreateDbContext())
        {
            db.Members.Add(new MemberEntity { Id = 7, UserName = "operator", IsActive = true, CreatedUtc = now.AddDays(-1) });
            db.MemberSessions.AddRange(
                new MemberSessionEntity
                {
                    Id = 11,
                    SessionId = SessionTokenHash.Hash("hashed-session"),
                    MemberId = 7,
                    CreatedUtc = now.AddHours(-1),
                    LastSeenUtc = now,
                    ExpiresUtc = now.AddHours(1)
                },
                new MemberSessionEntity
                {
                    Id = 12,
                    SessionId = "legacy-session",
                    MemberId = 7,
                    CreatedUtc = now.AddHours(-1),
                    LastSeenUtc = now,
                    ExpiresUtc = now.AddHours(1)
                });
            await db.SaveChangesAsync();
        }

        var sessions = new MemberSessionService(factory, new HttpContextAccessor(), auditLogService: null!);

        Assert.True(await sessions.RevokeCurrentSessionAsync(7, "hashed-session", "logout"));
        Assert.True(await sessions.RevokeCurrentSessionAsync(7, "legacy-session", "logout"));
        Assert.False(await sessions.RevokeCurrentSessionAsync(7, "missing-session", "logout"));

        var validator = new MemberSessionValidator(factory);
        Assert.False(await validator.IsValidAsync("hashed-session", 7));
        Assert.False(await validator.IsValidAsync("legacy-session", 7));
    }

    private sealed class TestDbContextFactory : IDbContextFactory<MonitoringDbContext>
    {
        private readonly DbContextOptions<MonitoringDbContext> _options = new DbContextOptionsBuilder<MonitoringDbContext>()
            .UseInMemoryDatabase($"session-validator-{Guid.NewGuid():N}")
            .Options;

        public MonitoringDbContext CreateDbContext() => new(_options);
        public Task<MonitoringDbContext> CreateDbContextAsync(CancellationToken cancellationToken = default) => Task.FromResult(CreateDbContext());
    }
}
