using Microsoft.EntityFrameworkCore;
using System.Text.Json;

namespace Monitoring.Blazor.Services;

public static class DashboardReportEndpointExtensions
{
    private static readonly JsonSerializerOptions ReportJsonOptions = new() { WriteIndented = true };

    public static WebApplication MapDashboardReportEndpoints(this WebApplication app)
    {
        app.MapGet("/api/reports/dashboard", async (
            MonitorStateService state,
            ServerCatalogRepository serverCatalogRepository,
            IDbContextFactory<MonitoringDbContext> dbFactory,
            HttpContext context,
            CancellationToken ct) =>
        {
            var generatedUtc = DateTime.UtcNow;
            var hosts = state.GetSnapshot(TimeSpan.FromSeconds(15));
            var catalog = serverCatalogRepository.LoadAll();
            await using var db = await dbFactory.CreateDbContextAsync(ct);

            var report = new DashboardReportDto
            {
                GeneratedUtc = generatedUtc,
                HostCount = hosts.Count,
                OnlineCount = hosts.Count(x => x.IsOnline),
                CriticalCount = hosts.Count(x => x.Info.Dynamic.CpuInfo.Usage >= 85 || x.Info.Dynamic.MemoryInfo.Usage >= 90 || x.Info.Dynamic.DiskInfo.Percent >= 95),
                WarningCount = hosts.Count(x => x.Info.Dynamic.CpuInfo.Usage >= 60 || x.Info.Dynamic.MemoryInfo.Usage >= 75 || x.Info.Dynamic.DiskInfo.Percent >= 85),
                Hosts = hosts.Select(host =>
                {
                    catalog.TryGetValue(host.Info.Hostname, out var metadata);
                    return new DashboardReportHostDto
                    {
                        Hostname = host.Info.Hostname,
                        Ip = host.Info.Ip,
                        IsOnline = host.IsOnline,
                        Group = metadata?.Group ?? string.Empty,
                        Tags = metadata?.Tags ?? string.Empty,
                        Cpu = host.Info.Dynamic.CpuInfo.Usage,
                        Memory = host.Info.Dynamic.MemoryInfo.Usage,
                        Disk = host.Info.Dynamic.DiskInfo.Percent
                    };
                }).ToList(),
                RecentAlerts = await db.AlertEvents.OrderByDescending(x => x.TimestampUtc).ThenByDescending(x => x.Id).Take(20).Select(x => new DashboardReportAlertDto
                {
                    TimestampUtc = x.TimestampUtc,
                    Hostname = x.Hostname,
                    Metric = x.Metric,
                    Value = x.Value,
                    Threshold = x.Threshold,
                    Message = x.Message,
                    Type = x.Type.ToString()
                }).ToListAsync(ct),
                RecentLoginFailures = await db.MemberLoginAttempts.Where(x => !x.Success).OrderByDescending(x => x.CreatedUtc).ThenByDescending(x => x.Id).Take(20).Select(x => new DashboardReportLoginDto
                {
                    CreatedUtc = x.CreatedUtc,
                    UserName = x.UserName,
                    Reason = x.Reason,
                    IpAddress = x.IpAddress
                }).ToListAsync(ct)
            };

            return CreateReportFileResult(report, generatedUtc, context.Response);
        });

        app.MapGet("/api/sql/slow-queries", async (string hostname, SlowQueryService service, CancellationToken ct) =>
        {
            if (string.IsNullOrWhiteSpace(hostname))
            {
                return Results.BadRequest("hostname required");
            }

            var result = await service.GetSlowQueriesAsync(hostname, ct);
            if (!result.Success)
            {
                return Results.BadRequest(result.Error ?? "Failed to load slow queries.");
            }

            return Results.Ok(result.Rows);
        });

        app.MapGet("/api/sql/blocking-queries", async (string hostname, SlowQueryService service, CancellationToken ct) =>
        {
            if (string.IsNullOrWhiteSpace(hostname))
            {
                return Results.BadRequest("hostname required");
            }

            var result = await service.GetBlockingQueriesAsync(hostname, ct);
            if (!result.Success)
            {
                return Results.BadRequest(result.Error ?? "Failed to load blocking queries.");
            }

            return Results.Ok(result.Rows);
        });

        app.MapGet("/api/sql/top-io-queries", async (string hostname, SlowQueryService service, CancellationToken ct) =>
        {
            if (string.IsNullOrWhiteSpace(hostname))
            {
                return Results.BadRequest("hostname required");
            }

            var result = await service.GetTopIoQueriesAsync(hostname, ct);
            if (!result.Success)
            {
                return Results.BadRequest(result.Error ?? "Failed to load top IO queries.");
            }

            return Results.Ok(result.Rows);
        });
        return app;
    }

    internal static IResult CreateReportFileResult(
        DashboardReportDto report,
        DateTime generatedUtc,
        HttpResponse response)
    {
        response.Headers.ContentDisposition =
            $"attachment; filename=\"dashboard-report-{generatedUtc:yyyyMMdd-HHmmss}.json\"";
        return Results.Json(report, ReportJsonOptions, "application/json");
    }

    internal sealed class DashboardReportDto
    {
        public DateTime GeneratedUtc { get; set; }
        public int HostCount { get; set; }
        public int OnlineCount { get; set; }
        public int WarningCount { get; set; }
        public int CriticalCount { get; set; }
        public List<DashboardReportHostDto> Hosts { get; set; } = [];
        public List<DashboardReportAlertDto> RecentAlerts { get; set; } = [];
        public List<DashboardReportLoginDto> RecentLoginFailures { get; set; } = [];
    }

    internal sealed class DashboardReportHostDto
    {
        public string Hostname { get; set; } = string.Empty;
        public string Ip { get; set; } = string.Empty;
        public bool IsOnline { get; set; }
        public string Group { get; set; } = string.Empty;
        public string Tags { get; set; } = string.Empty;
        public double Cpu { get; set; }
        public double Memory { get; set; }
        public double Disk { get; set; }
    }

    internal sealed class DashboardReportAlertDto
    {
        public DateTime TimestampUtc { get; set; }
        public string Hostname { get; set; } = string.Empty;
        public string Metric { get; set; } = string.Empty;
        public double Value { get; set; }
        public double Threshold { get; set; }
        public string Message { get; set; } = string.Empty;
        public string Type { get; set; } = string.Empty;
    }

    internal sealed class DashboardReportLoginDto
    {
        public DateTime CreatedUtc { get; set; }
        public string UserName { get; set; } = string.Empty;
        public string Reason { get; set; } = string.Empty;
        public string? IpAddress { get; set; }
    }
}
