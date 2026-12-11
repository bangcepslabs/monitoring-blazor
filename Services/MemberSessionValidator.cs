using Microsoft.EntityFrameworkCore;

namespace Monitoring.Blazor.Services;

public sealed class MemberSessionValidator(IDbContextFactory<MonitoringDbContext> dbFactory)
{
    private static readonly TimeSpan LastSeenWriteInterval = TimeSpan.FromMinutes(5);

    public async Task<bool> IsValidAsync(string sessionId, long memberId, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(sessionId)) return false;

        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var nowUtc = DateTime.UtcNow;
        var sessionHash = SessionTokenHash.Hash(sessionId);
        var record = await (
            from session in db.MemberSessions
            join member in db.Members on session.MemberId equals member.Id
            where session.SessionId == sessionHash && session.MemberId == memberId
            select new { Session = session, member.IsActive })
            .FirstOrDefaultAsync(cancellationToken);

        var upgradedLegacySession = false;
        if (record is null)
        {
            record = await (
                from session in db.MemberSessions
                join member in db.Members on session.MemberId equals member.Id
                where session.SessionId == sessionId && session.MemberId == memberId
                select new { Session = session, member.IsActive })
                .FirstOrDefaultAsync(cancellationToken);
            if (record is not null)
            {
                record.Session.SessionId = sessionHash;
                upgradedLegacySession = true;
            }
        }

        if (record is null || !record.IsActive || record.Session.RevokedUtc is not null || record.Session.ExpiresUtc <= nowUtc)
        {
            return false;
        }

        if (upgradedLegacySession || record.Session.LastSeenUtc <= nowUtc - LastSeenWriteInterval)
        {
            record.Session.LastSeenUtc = nowUtc;
            await db.SaveChangesAsync(cancellationToken);
        }

        return true;
    }
}
