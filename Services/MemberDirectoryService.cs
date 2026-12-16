using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using Monitoring.Blazor.Models;

namespace Monitoring.Blazor.Services;

public sealed class MemberDirectoryService(IDbContextFactory<MonitoringDbContext> dbFactory)
{
    private const int MaxMemberSearchLength = 200;
    private static readonly Expression<Func<MemberEntity, AdminMemberSummary>> MemberSummaryProjection = member => new()
    {
        Id = member.Id,
        UserName = member.UserName,
        DisplayName = member.DisplayName,
        Role = member.Role,
        IsActive = member.IsActive,
        FailedLoginCount = member.FailedLoginCount,
        LastFailedLoginUtc = member.LastFailedLoginUtc,
        LockoutUntilUtc = member.LockoutUntilUtc,
        TwoFactorEnabled = member.TwoFactorEnabled,
        TwoFactorEnabledUtc = member.TwoFactorEnabledUtc
    };

    public async Task<AdminMemberPage> GetMembersAsync(
        string? searchText = null,
        string sortColumn = nameof(AdminMemberSummary.UserName),
        bool sortAscending = true,
        int page = 1,
        int pageSize = 60,
        CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var query = db.Members.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(searchText))
        {
            var search = searchText.Trim();
            if (search.Length > MaxMemberSearchLength)
            {
                search = search[..MaxMemberSearchLength];
            }

            search = search.ToUpperInvariant();
            query = query.Where(member =>
                member.UserName.ToUpper().Contains(search) ||
                member.DisplayName.ToUpper().Contains(search) ||
                member.Role.ToUpper().Contains(search));
        }

        var totalCount = await query.CountAsync(ct);
        var boundedPageSize = Math.Clamp(pageSize, 1, 200);
        var pageCount = Math.Max(1, (int)Math.Ceiling(totalCount / (double)boundedPageSize));
        var currentPage = Math.Clamp(page, 1, pageCount);
        var orderedQuery = sortColumn switch
        {
            nameof(AdminMemberSummary.DisplayName) => sortAscending
                ? query.OrderBy(member => member.DisplayName.ToUpper()).ThenBy(member => member.UserName.ToUpper()).ThenBy(member => member.Id)
                : query.OrderByDescending(member => member.DisplayName.ToUpper()).ThenBy(member => member.UserName.ToUpper()).ThenBy(member => member.Id),
            nameof(AdminMemberSummary.Role) => sortAscending
                ? query.OrderBy(member => member.Role.ToUpper()).ThenBy(member => member.UserName.ToUpper()).ThenBy(member => member.Id)
                : query.OrderByDescending(member => member.Role.ToUpper()).ThenBy(member => member.UserName.ToUpper()).ThenBy(member => member.Id),
            nameof(AdminMemberSummary.IsActive) => sortAscending
                ? query.OrderBy(member => member.IsActive).ThenBy(member => member.UserName.ToUpper()).ThenBy(member => member.Id)
                : query.OrderByDescending(member => member.IsActive).ThenBy(member => member.UserName.ToUpper()).ThenBy(member => member.Id),
            _ => sortAscending
                ? query.OrderBy(member => member.UserName.ToUpper()).ThenBy(member => member.Id)
                : query.OrderByDescending(member => member.UserName.ToUpper()).ThenBy(member => member.Id)
        };

        var members = await orderedQuery
            .Skip((currentPage - 1) * boundedPageSize)
            .Take(boundedPageSize)
            .Select(MemberSummaryProjection)
            .ToListAsync(ct);
        return new AdminMemberPage(members, totalCount, currentPage, boundedPageSize);
    }

    public async Task<AdminMemberSummary?> GetMemberSummaryAsync(long memberId, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        return await db.Members
            .AsNoTracking()
            .Where(member => member.Id == memberId)
            .Select(MemberSummaryProjection)
            .FirstOrDefaultAsync(ct);
    }

    public async Task<List<AdminLoginAttemptSummary>> GetRecentLoginAttemptsAsync(
        string? userName = null,
        int take = 20,
        CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var query = db.MemberLoginAttempts.AsQueryable();
        if (!string.IsNullOrWhiteSpace(userName))
        {
            var normalized = MemberAuthService.NormalizeUserName(userName);
            query = query.Where(attempt => attempt.UserName == normalized);
        }

        var limit = take <= 0 ? 20 : Math.Min(take, 100);
        return await query
            .OrderByDescending(attempt => attempt.CreatedUtc)
            .Take(limit)
            .Select(attempt => new AdminLoginAttemptSummary(
                attempt.CreatedUtc,
                attempt.Success,
                attempt.Reason,
                attempt.IpAddress))
            .ToListAsync(ct);
    }
}
