using System.Security.Claims;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Monitoring.Blazor.Models;

namespace Monitoring.Blazor.Services;

public static class LogEndpointExtensions
{
    internal const int MaxUploadFiles = 5;
    internal const int MaxServerNameLength = 200;
    internal const long MaxUploadBytes = 512L * 1024 * 1024;
    internal const long MaxRequestBytes = MaxUploadBytes + 1024L * 1024;

    public static WebApplication MapLogEndpoints(this WebApplication app)
    {
        app.MapPost("/api/monitor/parse-logs", async (HttpRequest request, IDbContextFactory<MonitoringDbContext> dbFactory, CancellationToken ct) =>
        {
            return await ProcessLogUploadAsync(request, dbFactory, ct);
        }).RequireAuthorization()
          .WithMetadata(
              new RequestSizeLimitAttribute(MaxRequestBytes),
              new RequestFormLimitsAttribute { MultipartBodyLengthLimit = MaxUploadBytes });
        app.MapPost("/parse-logs", async (HttpRequest request, IDbContextFactory<MonitoringDbContext> dbFactory, CancellationToken ct) =>
        {
            return await ProcessLogUploadAsync(request, dbFactory, ct);
        }).RequireAuthorization()
          .WithMetadata(
              new RequestSizeLimitAttribute(MaxRequestBytes),
              new RequestFormLimitsAttribute { MultipartBodyLengthLimit = MaxUploadBytes });

        app.MapPost("/api/log-export/run", async (LogAutoExportService exportService, CancellationToken ct) =>
        {
            var message = await exportService.RunOnceAsync(ct);
            return Results.Ok(new { message });
        }).RequireAuthorization();

        app.MapPost("/api/log-import/run", async (LogAutoImportService importService, CancellationToken ct) =>
        {
            var message = await importService.RunOnceAsync(ct);
            return Results.Ok(new { message });
        }).RequireAuthorization();

        app.MapGet("/api/monitor/history", async (string hostname, int? minutes, IDbContextFactory<MonitoringDbContext> dbFactory, CancellationToken ct) =>
        {
            if (string.IsNullOrWhiteSpace(hostname))
            {
                return Results.BadRequest("hostname required");
            }

            var windowMinutes = Math.Clamp(minutes ?? 60, 1, 10080);
            var since = DateTime.UtcNow.AddMinutes(-windowMinutes);
            var windowSeconds = windowMinutes * 60;
            const int maxPoints = 1_200;
            var bucketSeconds = Math.Max(1, (int)Math.Ceiling(windowSeconds / (double)(maxPoints - 1)));

            await using var db = await dbFactory.CreateDbContextAsync(ct);
            var data = await db.HostSnapshots
                .AsNoTracking()
                .Where(x => x.Hostname == hostname && x.CreatedUtc >= since)
                .GroupBy(x => EF.Functions.DateDiffSecond(since, x.CreatedUtc) / bucketSeconds)
                .OrderBy(group => group.Key)
                .Select(x => new
                {
                    CreatedUtc = x.Min(row => row.CreatedUtc),
                    CpuUsage = x.Average(row => row.CpuUsage),
                    MemoryUsage = x.Average(row => row.MemoryUsage),
                    DiskUsage = x.Average(row => row.DiskUsage),
                    SentMbps = x.Average(row => row.SentMbps),
                    RecvMbps = x.Average(row => row.RecvMbps),
                    Status = x.Max(row => row.Status)
                })
                .ToListAsync(ct);

            return Results.Ok(new { hostname, windowMinutes, bucketSeconds, data });
        }).RequireAuthorization();

        app.MapGet("/api/logs/top-ip-access", async (string? date, int? take, IDbContextFactory<MonitoringDbContext> dbFactory, CancellationToken ct) =>
        {
            var selectedDate = DateOnly.FromDateTime(DateTime.Now);
            if (!string.IsNullOrWhiteSpace(date) && DateOnly.TryParse(date, out var parsedDate))
            {
                selectedDate = parsedDate;
            }

            var limit = take is null or <= 0 ? 3 : Math.Min(take.Value, 10);

            await using var db = await dbFactory.CreateDbContextAsync(ct);
            var rows = await QueryTopIpGroupsAsync(
                db.LogIpDailyStats.AsNoTracking().Where(x => x.LogDate == selectedDate),
                limit,
                ct);

            return Results.Ok(new TopIpResponseDto(selectedDate, limit, rows));
        }).RequireAuthorization();

        app.MapGet("/api/log-parser/workspaces/{workspaceId}/export", async (
            string workspaceId,
            HttpRequest request,
            IisLogWorkspaceStore workspaceStore,
            CancellationToken cancellationToken) =>
        {
            var query = request.Query;
            var criteria = new IisLogFilterCriteria
            {
                StatusGroup = query["statusGroup"].ToString(),
                StatusCode = query["statusCode"].ToString(),
                UrlQuery = query["urlQuery"].ToString(),
                MethodQuery = query["methodQuery"].ToString(),
                TextQuery = query["textQuery"].ToString(),
                ExcludeIpQuery = query["excludeIpQuery"].ToString(),
                Date = query["date"].ToString(),
                Time = query["time"].ToString(),
                Ip = query["ip"].ToString(),
                Method = query["method"].ToString(),
                Uri = query["uri"].ToString(),
                Status = query["status"].ToString(),
                Referrer = query["referrer"].ToString(),
                UserAgent = query["userAgent"].ToString()
            };
            var sorts = ParseLogExportSorts(query["sorts"].ToString());
            var ownerId = request.HttpContext.User.FindFirstValue(ClaimTypes.NameIdentifier);
            if (string.IsNullOrWhiteSpace(ownerId)) return Results.Unauthorized();
            if (!await workspaceStore.CanAccessAsync(workspaceId, ownerId, cancellationToken)) return Results.NotFound();

            return Results.Stream(
                output => workspaceStore.WriteCsvAsync(workspaceId, criteria, sorts, output, cancellationToken, ownerId),
                "text/csv; charset=utf-8",
                $"iis-log-export-{DateTime.UtcNow:yyyyMMdd-HHmmss}.csv");
        }).RequireAuthorization();


        return app;
    }

    static async Task<IResult> ProcessLogUploadAsync(HttpRequest request, IDbContextFactory<MonitoringDbContext> dbFactory, CancellationToken ct)
    {
        if (request.ContentLength > MaxRequestBytes)
        {
            return Results.StatusCode(StatusCodes.Status413PayloadTooLarge);
        }

        if (!request.HasFormContentType)
        {
            return Results.BadRequest("Expected multipart form.");
        }

        var form = await request.ReadFormAsync(ct);
        var files = form.Files;
        if (files.Count > MaxUploadFiles)
        {
            return Results.BadRequest($"A maximum of {MaxUploadFiles} files can be uploaded.");
        }

        long totalFileBytes = 0;
        foreach (var file in files)
        {
            if (file.Length < 0 || file.Length > MaxUploadBytes - totalFileBytes)
            {
                return Results.StatusCode(StatusCodes.Status413PayloadTooLarge);
            }

            totalFileBytes += file.Length;
        }

        var requestedServerName = form["serverName"].ToString().Trim();
        if (requestedServerName.Length > MaxServerNameLength)
        {
            return Results.BadRequest($"serverName cannot exceed {MaxServerNameLength} characters.");
        }

        var serverName = string.IsNullOrWhiteSpace(requestedServerName) ? "unknown" : requestedServerName;
        var nowUtc = DateTime.UtcNow;
        var aggregateMap = new Dictionary<(DateOnly LogDate, string Ip), LogIpAggregate>();

        await using var db = await dbFactory.CreateDbContextAsync(ct);
        try
        {
            foreach (var file in files)
            {
                await using var stream = file.OpenReadStream();
                using var reader = new StreamReader(stream);
                string[]? fieldOrder = null;
                var lines = new List<string>(512);
                await foreach (var line in BoundedTextLineReader.ReadLinesAsync(reader, BoundedTextLineReader.DefaultMaxLineCharacters, ct))
                {
                    lines.Add(line);
                    if (lines.Count < 512)
                    {
                        continue;
                    }

                    var parsedBatch = ApacheLogParser.ParseLines(lines, ref fieldOrder);
                    IisLogAggregationService.AddRows(aggregateMap, parsedBatch, nowUtc);
                    lines.Clear();
                }

                if (lines.Count > 0)
                {
                    var parsedBatch = ApacheLogParser.ParseLines(lines, ref fieldOrder);
                    IisLogAggregationService.AddRows(aggregateMap, parsedBatch, nowUtc);
                }
            }
        }
        catch (LogAggregateLimitExceededException exception)
        {
            return Results.UnprocessableEntity(exception.Message);
        }
        catch (TextLineLimitExceededException exception)
        {
            return Results.UnprocessableEntity(exception.Message);
        }

        await LogIpDailyStatsPersistenceService.AddAggregatesAsync(
            db, serverName, aggregateMap.Values, nowUtc, cancellationToken: ct);
        return Results.Ok(new { files = files.Count, aggregates = aggregateMap.Count });
    }

    static IReadOnlyList<LogRowSort> ParseLogExportSorts(string? value)
    {
        var allowedColumns = new HashSet<string>(StringComparer.Ordinal)
    {
        nameof(ParsedLogRow.Date), nameof(ParsedLogRow.Time), nameof(ParsedLogRow.Ip),
        nameof(ParsedLogRow.Method), nameof(ParsedLogRow.Uri), nameof(ParsedLogRow.Status),
        nameof(ParsedLogRow.Referrer), nameof(ParsedLogRow.UserAgent)
    };
        var sorts = new List<LogRowSort>();
        foreach (var item in (value ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var parts = item.Split(':', StringSplitOptions.TrimEntries);
            if (parts.Length == 2 && allowedColumns.Contains(parts[0]))
            {
                sorts.Add(new LogRowSort(parts[0], !string.Equals(parts[1], "desc", StringComparison.OrdinalIgnoreCase)));
            }
        }

        return sorts.Count > 0 ? sorts : [new LogRowSort(nameof(ParsedLogRow.Date), true)];
    }

    internal sealed record TopIpResponseDto(DateOnly Date, int Take, List<TopIpGroupDto> Items);

    internal sealed record TopIpGroupDto(string ServerName, List<TopIpRowDto> Items);

    internal sealed record TopIpRowDto(string Ip, long RequestCount, long Status2xxCount, long Status3xxCount, long Status4xxCount, long Status5xxCount);

    internal static Task<List<TopIpGroupDto>> QueryTopIpGroupsAsync(
        IQueryable<LogIpDailyStatEntity> stats,
        int limit,
        CancellationToken cancellationToken) => stats
        .GroupBy(x => x.ServerName)
        .OrderBy(group => group.Key)
        .Select(group => new TopIpGroupDto(
            group.Key,
            group.OrderByDescending(x => x.RequestCount)
                .ThenBy(x => x.Ip)
                .Take(limit)
                .Select(x => new TopIpRowDto(x.Ip, x.RequestCount, x.Status2xxCount, x.Status3xxCount, x.Status4xxCount, x.Status5xxCount))
                .ToList()))
        .ToListAsync(cancellationToken);

}
