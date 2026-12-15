using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using Monitoring.Blazor.Models;

namespace Monitoring.Blazor.Services;

public sealed class MemberSessionService(
    IDbContextFactory<MonitoringDbContext> dbFactory,
    IHttpContextAccessor httpContextAccessor,
    AuditLogService auditLogService)
{
    internal static readonly TimeSpan DefaultSessionDuration = TimeSpan.FromHours(8);
    internal static readonly TimeSpan PersistentSessionDuration = TimeSpan.FromDays(30);

    public async Task<string> CreateSessionAsync(long memberId, bool rememberMe, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var sessionId = GenerateSessionId();
        var nowUtc = DateTime.UtcNow;
        var expiresUtc = nowUtc.Add(rememberMe ? PersistentSessionDuration : DefaultSessionDuration);

        db.MemberSessions.Add(new MemberSessionEntity
        {
            SessionId = SessionTokenHash.Hash(sessionId),
            MemberId = memberId,
            IpAddress = TextLengthPolicy.Limit(httpContextAccessor.HttpContext?.Connection.RemoteIpAddress?.ToString(), 100),
            UserAgent = TextLengthPolicy.Limit(httpContextAccessor.HttpContext?.Request.Headers.UserAgent.ToString(), 500),
            IsPersistent = rememberMe,
            CreatedUtc = nowUtc,
            LastSeenUtc = nowUtc,
            ExpiresUtc = expiresUtc
        });
        await db.SaveChangesAsync(ct);
        return sessionId;
    }

    public async Task<MemberSessionPage> GetActiveSessionsAsync(
        long memberId,
        string? currentSessionToken,
        int page = 1,
        int pageSize = 60,
        CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var nowUtc = DateTime.UtcNow;
        var currentSessionHash = string.IsNullOrWhiteSpace(currentSessionToken)
            ? null
            : SessionTokenHash.Hash(currentSessionToken);

        var query = db.MemberSessions
            .Where(x => x.MemberId == memberId && x.RevokedUtc == null && x.ExpiresUtc > nowUtc);
        var totalCount = await query.CountAsync(ct);
        var boundedPageSize = Math.Clamp(pageSize, 1, 200);
        var pageCount = Math.Max(1, (int)Math.Ceiling(totalCount / (double)boundedPageSize));
        var currentPage = Math.Clamp(page, 1, pageCount);
        var sessions = await query
            .OrderByDescending(x => x.LastSeenUtc)
            .ThenByDescending(x => x.Id)
            .Skip((currentPage - 1) * boundedPageSize)
            .Take(boundedPageSize)
            .AsNoTracking()
            .Select(session => new MemberSessionSummary(
                session.Id,
                session.CreatedUtc,
                session.LastSeenUtc,
                session.ExpiresUtc,
                session.IpAddress,
                session.RevokedUtc,
                currentSessionHash != null && (session.SessionId == currentSessionHash || session.SessionId == currentSessionToken)))
            .ToListAsync(ct);
        return new MemberSessionPage(sessions, totalCount, currentPage, boundedPageSize);
    }

    public async Task RevokeSessionAsync(long memberId, long sessionRecordId, string reason, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var session = await db.MemberSessions.FirstOrDefaultAsync(x => x.Id == sessionRecordId && x.MemberId == memberId, ct);
        if (session is null)
        {
            return;
        }

        session.RevokedUtc = DateTime.UtcNow;
        session.RevokeReason = string.IsNullOrWhiteSpace(reason) ? "revoked" : reason.Trim();
        await db.SaveChangesAsync(ct);
        var userName = await db.Members
            .AsNoTracking()
            .Where(x => x.Id == memberId)
            .Select(x => x.UserName)
            .FirstOrDefaultAsync(ct);
        if (userName is not null)
        {
            await auditLogService.WriteAsync("session_revoke", userName, true, session.RevokeReason, ct);
        }
    }

    public async Task<bool> RevokeCurrentSessionAsync(long memberId, string? sessionToken, string reason, CancellationToken ct = default)
    {
        if (memberId <= 0 || string.IsNullOrWhiteSpace(sessionToken))
        {
            return false;
        }

        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var tokenHash = SessionTokenHash.Hash(sessionToken);
        var session = await db.MemberSessions.FirstOrDefaultAsync(
            item => item.MemberId == memberId &&
                    (item.SessionId == tokenHash || item.SessionId == sessionToken) &&
                    item.RevokedUtc == null,
            ct);
        if (session is null)
        {
            return false;
        }

        session.RevokedUtc = DateTime.UtcNow;
        session.RevokeReason = TextLengthPolicy.Limit(reason, 200) ?? "revoked";
        await db.SaveChangesAsync(ct);
        return true;
    }

    public async Task RevokeOtherSessionsAsync(long memberId, string? currentSessionToken, string reason = "revoked other sessions", CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(currentSessionToken))
        {
            return;
        }

        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var nowUtc = DateTime.UtcNow;
        var currentSessionHash = SessionTokenHash.Hash(currentSessionToken);
        await db.MemberSessions
            .Where(x => x.MemberId == memberId && x.RevokedUtc == null && x.ExpiresUtc > nowUtc &&
                        x.SessionId != currentSessionHash && x.SessionId != currentSessionToken)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(x => x.RevokedUtc, nowUtc)
                .SetProperty(x => x.RevokeReason, reason), ct);
        var userName = await db.Members
            .AsNoTracking()
            .Where(x => x.Id == memberId)
            .Select(x => x.UserName)
            .FirstOrDefaultAsync(ct);
        if (userName is not null)
        {
            await auditLogService.WriteAsync("session_revoke_others", userName, true, reason, ct);
        }
    }

    public async Task RevokeAllSessionsAsync(long memberId, string reason = "revoked all", CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var nowUtc = DateTime.UtcNow;
        await db.MemberSessions
            .Where(x => x.MemberId == memberId && x.RevokedUtc == null && x.ExpiresUtc > nowUtc)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(x => x.RevokedUtc, nowUtc)
                .SetProperty(x => x.RevokeReason, reason), ct);
        var userName = await db.Members
            .AsNoTracking()
            .Where(x => x.Id == memberId)
            .Select(x => x.UserName)
            .FirstOrDefaultAsync(ct);
        if (userName is not null)
        {
            await auditLogService.WriteAsync("session_revoke_all", userName, true, reason, ct);
        }
    }

    private static string GenerateSessionId()
    {
        Span<byte> bytes = stackalloc byte[32];
        RandomNumberGenerator.Fill(bytes);
        return Convert.ToHexString(bytes).ToLowerInvariant();
    }
}
