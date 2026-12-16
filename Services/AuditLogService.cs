using System.Security.Claims;
using System.Text;
using Microsoft.Data.SqlClient;
using Monitoring.Blazor.Models;
using Microsoft.EntityFrameworkCore;

namespace Monitoring.Blazor.Services;

public sealed class AuditLogService(
    IDbContextFactory<MonitoringDbContext> dbFactory,
    IHttpContextAccessor httpContextAccessor,
    ILogger<AuditLogService> logger)
{
    private const int MaxDetailsLength = 2000;

    public async Task WriteChangeAsync(
        string action,
        string? targetUserName,
        IEnumerable<AuditChange> changes,
        bool success = true,
        string? summary = null,
        CancellationToken ct = default)
    {
        var details = new StringBuilder(MaxDetailsLength);
        if (!string.IsNullOrWhiteSpace(summary))
        {
            AppendBoundedLine(details, summary);
        }

        foreach (var change in changes)
        {
            if (details.Length >= MaxDetailsLength)
            {
                break;
            }

            var before = IsSensitiveField(change.Field) ? DescribeSecret(change.Before) : FormatValue(change.Before);
            var after = IsSensitiveField(change.Field) ? DescribeSecret(change.After) : FormatValue(change.After);
            AppendBoundedLine(details, $"{change.Field}: {before} -> {after}");
        }

        await WriteAsync(action, targetUserName, success, details.ToString(), ct);
    }

    public async Task WriteAsync(string action, string? targetUserName, bool success, string? details, CancellationToken ct = default)
    {
        try
        {
            await using var db = await dbFactory.CreateDbContextAsync(ct);
            db.MemberAuditLogs.Add(new MemberAuditLogEntity
            {
                ActorUserName = TextLengthPolicy.Limit(ResolveActorUserName(), 100) ?? "system",
                TargetUserName = TextLengthPolicy.Limit(targetUserName?.ToLowerInvariant(), 100),
                Action = TextLengthPolicy.Limit(action, 100) ?? "unknown",
                Details = TextLengthPolicy.Limit(details, MaxDetailsLength),
                Success = success,
                CreatedUtc = DateTime.UtcNow
            });
            await db.SaveChangesAsync(ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            logger.LogWarning(
                "Failed to write audit log for {Action} ({ErrorType}, SQL error {SqlErrorNumber}).",
                action,
                ex.GetType().Name,
                FindSqlErrorNumber(ex));
        }
    }

    public Task WriteSystemAsync(string action, string? targetUserName, bool success, string? details, CancellationToken ct = default)
    {
        return WriteAsync(action, targetUserName, success, details, ct);
    }

    private string ResolveActorUserName()
    {
        var principal = httpContextAccessor.HttpContext?.User;
        var userName = principal?.FindFirstValue(MemberClaimTypes.UserName)
            ?? principal?.FindFirstValue(ClaimTypes.Name);
        return string.IsNullOrWhiteSpace(userName) ? "system" : userName.Trim().ToLowerInvariant();
    }

    private static bool IsSensitiveField(string field)
    {
        var normalized = string.Concat(field.Where(char.IsLetterOrDigit)).ToLowerInvariant();
        return normalized.Contains("password", StringComparison.Ordinal)
            || normalized.Contains("secret", StringComparison.Ordinal)
            || normalized.Contains("apikey", StringComparison.Ordinal)
            || normalized.Contains("apitoken", StringComparison.Ordinal)
            || normalized.Contains("webhook", StringComparison.Ordinal);
    }

    private static string DescribeSecret(string? value) =>
        string.IsNullOrWhiteSpace(value) ? "not configured" : "configured";

    private static int? FindSqlErrorNumber(Exception exception)
    {
        for (var current = exception; current is not null; current = current.InnerException)
        {
            if (current is SqlException sqlException)
            {
                return sqlException.Number;
            }
        }

        return null;
    }

    private static string FormatValue(string? value) => TextLengthPolicy.Limit(value, MaxDetailsLength) ?? "-";

    private static void AppendBoundedLine(StringBuilder builder, string value)
    {
        if (builder.Length >= MaxDetailsLength)
        {
            return;
        }

        if (builder.Length > 0)
        {
            var remaining = MaxDetailsLength - builder.Length;
            if (remaining <= Environment.NewLine.Length)
            {
                return;
            }

            builder.Append(Environment.NewLine);
        }

        var available = MaxDetailsLength - builder.Length;
        builder.Append(TextLengthPolicy.Limit(value, available));
    }
}

public sealed record AuditChange(string Field, string? Before, string? After);
