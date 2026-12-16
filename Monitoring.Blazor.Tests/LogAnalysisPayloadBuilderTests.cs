using Monitoring.Blazor.Models;
using Monitoring.Blazor.Services;
using Xunit;

namespace Monitoring.Blazor.Tests;

public sealed class LogAnalysisPayloadBuilderTests
{
    [Fact]
    public void Build_ExcludesStaticAndConfiguredIpRowsFromApplicationMetrics()
    {
        var builder = new LogAnalysisPayloadBuilder(new LogAnalysisRuntimeSettings
        {
            ExcludedIpPatterns = ["10.0.0.5"]
        });
        var rows = new List<ParsedLogRow>
        {
            new() { Ip = "10.0.0.5", Uri = "/assets/app.css", Referrer = "-", Status = "200" },
            new() { Ip = "10.0.0.5", Uri = "/admin", Referrer = "-", Status = "404" },
            new() { Ip = " 192.0.2.1 ", Uri = "/home", Referrer = "-", Status = "200" },
            new() { Ip = "192.0.2.1", Uri = "/home", Referrer = string.Empty, Status = "200" },
            new() { Ip = string.Empty, Uri = "/health", Referrer = "https://example.test/", Status = "200" }
        };

        var result = builder.Build(rows, CancellationToken.None);

        Assert.Equal(5, result.TotalRequestCount);
        Assert.Equal(3, result.AnalyzedRequestCount);
        Assert.Equal(1, result.ExcludedRequestCount);
        Assert.Equal(1, result.ExcludedStaticAssetRequestCount);
        Assert.Equal(1, result.UniqueIpCount);
        Assert.Equal(2d / 3d, result.RefererMissingRatio, precision: 10);
    }

    [Fact]
    public void Build_AggregatesAllProbeCategoriesWithoutChangingOverlappingMatches()
    {
        var builder = new LogAnalysisPayloadBuilder(new LogAnalysisRuntimeSettings
        {
            AdminProbeTokens = ["/admin"],
            BackupProbeTokens = ["/backup"],
            ConfigProbeTokens = ["config"],
            ScriptProbeTokens = ["cmd"]
        });
        var rows = new List<ParsedLogRow>
        {
            new() { Ip = "192.0.2.1", Uri = "/admin-backup-config-cmd", Status = "404" },
            new() { Ip = "192.0.2.1", Uri = "/ADMIN-BACKUP-CONFIG-CMD", Status = "404" },
            new() { Ip = "192.0.2.2", Uri = "/admin-only", Status = "404" },
            new() { Ip = "192.0.2.3", Uri = "/backup-only", Status = "404" },
            new() { Ip = "192.0.2.4", Uri = "/config-only", Status = "404" },
            new() { Ip = "192.0.2.5", Uri = "/cmd-only", Status = "404" }
        };

        var result = builder.Build(rows, CancellationToken.None);

        Assert.Equal(
            [new LogCountItem("/admin-backup-config-cmd", 2), new LogCountItem("/admin-only", 1)],
            result.AdminPageProbes);
        Assert.Equal(
            [new LogCountItem("/admin-backup-config-cmd", 2), new LogCountItem("/backup-only", 1)],
            result.BackupFileProbes);
        Assert.Equal(
            [new LogCountItem("/admin-backup-config-cmd", 2), new LogCountItem("/config-only", 1)],
            result.ConfigFileProbes);
        Assert.Equal(
            [new LogCountItem("/admin-backup-config-cmd", 2), new LogCountItem("/cmd-only", 1)],
            result.ScriptProbeUrls);
    }

    [Fact]
    public void Build_AggregatesSuspiciousQueriesAndPreservesReasonOrdering()
    {
        var builder = new LogAnalysisPayloadBuilder(new LogAnalysisRuntimeSettings());
        var rows = new List<ParsedLogRow>
        {
            new() { Uri = "/search?q=union%20select" },
            new() { Uri = "/search?q=UNION%20SELECT" },
            new() { Uri = "/download?path=../secret" }
        };

        var result = builder.Build(rows, CancellationToken.None);

        Assert.Equal(2, result.SuspiciousQueryStrings.Count);
        Assert.Equal("q=union%20select", result.SuspiciousQueryStrings[0].QueryString);
        Assert.Equal(2, result.SuspiciousQueryStrings[0].Count);
        Assert.Equal(["sqli_pattern"], result.SuspiciousQueryStrings[0].Reasons);
        Assert.Equal("path=../secret", result.SuspiciousQueryStrings[1].QueryString);
        Assert.Equal(["lfi_or_rfi_pattern", "traversal_or_encoded_path"], result.SuspiciousQueryStrings[1].Reasons);
    }

    [Fact]
    public void GetLogDate_CountsWithoutChangingFirstSeenTieBreak()
    {
        var rows = new List<ParsedLogRow>
        {
            new() { Date = "2026-12-15" },
            new() { Date = "2026-12-14" },
            new() { Date = "2026-12-15" },
            new() { Date = "2026-12-14" },
            new() { Date = " " }
        };

        Assert.Equal(new DateOnly(2026, 12, 15), LogAnalysisPayloadBuilder.GetLogDate(rows));
    }

    [Fact]
    public void GetLogDate_StopsImmediatelyWhenCanceled()
    {
        var rows = new List<ParsedLogRow> { new() { Date = "2026-12-15" } };

        Assert.Throws<OperationCanceledException>(() => LogAnalysisPayloadBuilder.GetLogDate(rows, new CancellationToken(canceled: true)));
    }

    [Fact]
    public void BuildScoredIp_CountsEachConfiguredProbeCategory()
    {
        var settings = new LogAnalysisRuntimeSettings
        {
            AdminProbeTokens = ["/admin"],
            BackupProbeTokens = ["backup"],
            ConfigProbeTokens = ["web.config"],
            ScriptProbeTokens = ["cmd"]
        };
        var builder = new ScoredIpBuilder(new LogAnalysisDetectionRules(settings));
        var rows = new List<ParsedLogRow>
        {
            new() { Ip = "192.0.2.10", Uri = "/admin/login", Referrer = "-", Status = "404" },
            new() { Ip = "192.0.2.10", Uri = "/backup.zip", Referrer = "-", Status = "404" },
            new() { Ip = "192.0.2.10", Uri = "/web.config", Referrer = "-", Status = "404" },
            new() { Ip = "192.0.2.10", Uri = "/cmd.exe", Referrer = "-", Status = "404" },
            new() { Ip = "192.0.2.10", Uri = "/home", Referrer = "https://example.test/", Status = "200" }
        };

        var result = builder.Build("192.0.2.10", rows, rows.Count);

        Assert.Equal(1, result.AdminProbeCount);
        Assert.Equal(1, result.BackupProbeCount);
        Assert.Equal(1, result.ConfigProbeCount);
        Assert.Equal(1, result.ScriptProbeCount);
        Assert.Equal(4, result.SensitiveProbeCount);
    }

    [Fact]
    public void BuildScoredIp_AdminProbeErrorTriggersBlockRecommendation()
    {
        var builder = new LogAnalysisPayloadBuilder(new LogAnalysisRuntimeSettings
        {
            AdminProbeTokens = ["/admin"]
        });
        var rows = new List<ParsedLogRow>
        {
            new() { Ip = "192.0.2.10", Uri = "/admin/login", Referrer = "-", Status = "404" },
            new() { Ip = "192.0.2.10", Uri = "/home", Referrer = "https://example.test/", Status = "200" }
        };

        var result = builder.BuildScoredIp("192.0.2.10", rows, rows.Count);

        Assert.Equal("Block", result.RecommendedAction);
    }

    [Fact]
    public void BuildScoredIp_ComputesFiveAndFifteenMinutePeaksForInclusiveWindows()
    {
        var builder = new LogAnalysisPayloadBuilder(new LogAnalysisRuntimeSettings());
        var rows = new List<ParsedLogRow>
        {
            new() { Ip = "192.0.2.10", Uri = "/home", Date = "2026-10-01", Time = "00:00:00", Status = "200", Referrer = "https://example.test/", UserAgent = "agent-a" },
            new() { Ip = "192.0.2.10", Uri = "/home", Date = "2026-10-01", Time = "00:05:00", Status = "200", Referrer = "https://example.test/", UserAgent = "agent-a" },
            new() { Ip = "192.0.2.10", Uri = "/home", Date = "2026-10-01", Time = "00:10:00", Status = "200", Referrer = "https://example.test/", UserAgent = "agent-b" },
            new() { Ip = "192.0.2.10", Uri = "/home", Date = "2026-10-01", Time = "00:15:00", Status = "200", Referrer = "https://example.test/", UserAgent = "-" },
            new() { Ip = "192.0.2.10", Uri = "/home", Date = "invalid", Time = "invalid", Status = "200", Referrer = "https://example.test/", UserAgent = "" }
        };

        var result = builder.BuildScoredIp("192.0.2.10", rows, rows.Count);

        Assert.Equal(2, result.PeakSameUrlRequestsPerFiveMinutes);
        Assert.Equal(4, result.PeakSameUrlRequestsPerFifteenMinutes);
        Assert.Equal(2, result.UserAgentRotationCount);
    }

    [Fact]
    public void BuildScoredIp_ComputesPeakWindowsForOutOfOrderTimestamps()
    {
        var builder = new LogAnalysisPayloadBuilder(new LogAnalysisRuntimeSettings());
        var rows = new List<ParsedLogRow>
        {
            new() { Ip = "192.0.2.10", Uri = "/home", Date = "2026-10-01", Time = "00:06:00", Status = "200" },
            new() { Ip = "192.0.2.10", Uri = "/home", Date = "2026-10-01", Time = "00:00:00", Status = "200" },
            new() { Ip = "192.0.2.10", Uri = "/home", Date = "2026-10-01", Time = "00:02:00", Status = "200" }
        };

        var result = builder.BuildScoredIp("192.0.2.10", rows, rows.Count);

        Assert.Equal(2, result.PeakSameUrlRequestsPerFiveMinutes);
        Assert.Equal(3, result.PeakSameUrlRequestsPerFifteenMinutes);
    }

    [Fact]
    public void BuildScoredIp_DoesNotEnumerateRowsSeparatelyJustToCountThem()
    {
        var enumerationCount = 0;
        IEnumerable<ParsedLogRow> CreateRows()
        {
            enumerationCount++;
            yield return new ParsedLogRow
            {
                Ip = "192.0.2.10",
                Uri = "/home",
                Date = "2026-10-01",
                Time = "00:00:00",
                Status = "200",
                Referrer = "https://example.test/",
                UserAgent = "agent-a"
            };
        }

        var builder = new ScoredIpBuilder(new LogAnalysisDetectionRules(new LogAnalysisRuntimeSettings()));
        var result = builder.Build("192.0.2.10", CreateRows(), 1);

        Assert.Equal(1, result.RequestCount);
        Assert.Equal(2, enumerationCount);
    }

    [Fact]
    public void Build_KeepsHighestScoredIpsAndOrdersTiesByAddress()
    {
        var builder = new LogAnalysisPayloadBuilder(new LogAnalysisRuntimeSettings());
        var rows = Enumerable.Range(1, 50)
            .Reverse()
            .Select(index => new ParsedLogRow
            {
                Ip = $"192.0.2.{index:D2}",
                Uri = "/wp-admin/login",
                Status = "404",
                Referrer = "-"
            })
            .Append(new ParsedLogRow
            {
                Ip = "192.0.2.51",
                Uri = "/web.config",
                Status = "404",
                Referrer = "-"
            })
            .ToList();

        var result = builder.Build(rows, CancellationToken.None);

        Assert.Equal("192.0.2.51", result.ScoredIps[0].Ip);
        Assert.Equal(
            Enumerable.Range(1, 14).Select(index => $"192.0.2.{index:D2}"),
            result.ScoredIps.Skip(1).Select(item => item.Ip));
    }

    [Fact]
    public void Build_KeepsHighestScoredUrlDetailsAndOrdersTiesByRequestCountThenUrl()
    {
        var builder = new LogAnalysisPayloadBuilder(new LogAnalysisRuntimeSettings());
        var rows = Enumerable.Range(1, 31)
            .Reverse()
            .Select(index => new ParsedLogRow
            {
                Ip = "192.0.2.10",
                Uri = $"/web.config/path-{index:D2}",
                Status = "404",
                Referrer = "-"
            })
            .Append(new ParsedLogRow
            {
                Ip = "192.0.2.10",
                Uri = "/web.config/path-31",
                Status = "404",
                Referrer = "-"
            })
            .ToList();

        var result = builder.Build(rows, CancellationToken.None);

        Assert.Equal(30, result.UrlAttackDetails.Count);
        Assert.Equal("/web.config/path-31", result.UrlAttackDetails[0].Url);
        Assert.Equal(2, result.UrlAttackDetails[0].TotalRequests);
        Assert.Equal(
            Enumerable.Range(1, 29).Select(index => $"/web.config/path-{index:D2}"),
            result.UrlAttackDetails.Skip(1).Select(item => item.Url));
    }

    [Fact]
    public void Build_KeepsHighestRisk404IpsAndOrdersTiesByAddress()
    {
        var builder = new LogAnalysisPayloadBuilder(new LogAnalysisRuntimeSettings());
        var rows = Enumerable.Range(1, 50)
            .Reverse()
            .Select(index => new ParsedLogRow
            {
                Ip = $"192.0.2.{index:D2}",
                Uri = "/wp-admin/login",
                Status = "404",
                Referrer = "-"
            })
            .Concat(Enumerable.Range(1, 20).Select(index => new ParsedLogRow
            {
                Ip = "192.0.2.51",
                Uri = $"/web.config/path-{index:D2}",
                Status = "404",
                Referrer = "-"
            }))
            .ToList();

        var result = builder.Build(rows, CancellationToken.None);

        Assert.Equal(15, result.NotFoundScanIps.Count);
        Assert.Equal("192.0.2.51", result.NotFoundScanIps[0].Ip);
        Assert.Equal(20, result.NotFoundScanIps[0].SensitiveProbeCount);
        Assert.Equal(
            Enumerable.Range(1, 14).Select(index => $"192.0.2.{index:D2}"),
            result.NotFoundScanIps.Skip(1).Select(item => item.Ip));
    }

    [Fact]
    public void BuildScoredIp_KeepsStableTopUrlAndUserAgentCounts()
    {
        var builder = new LogAnalysisPayloadBuilder(new LogAnalysisRuntimeSettings());
        var rows = new List<ParsedLogRow>
        {
            new() { Uri = "/board/top", Status = "200", UserAgent = "ua-a", Referrer = "-" },
            new() { Uri = "/board/top", Status = "200", UserAgent = "ua-a", Referrer = "-" },
            new() { Uri = "/board/top", Status = "404", UserAgent = "ua-b", Referrer = "-" },
            new() { Uri = "/board/second", Status = "200", UserAgent = "ua-b", Referrer = "-" },
            new() { Uri = "/board/second", Status = "200", UserAgent = "ua-b", Referrer = "-" },
            new() { Uri = "/health", Status = "200", UserAgent = "ua-c", Referrer = "-" },
            new() { Uri = "/admin", Status = "404", UserAgent = "ua-c", Referrer = "-" },
            new() { Uri = "/assetless", Status = "200", UserAgent = "ua-d", Referrer = "-" },
            new() { Uri = "/assetless", Status = "200", UserAgent = "ua-d", Referrer = "-" },
            new() { Uri = "/assetless", Status = "200", UserAgent = "ua-e", Referrer = "-" },
            new() { Uri = "/zeta", Status = "200", UserAgent = "ua-f", Referrer = "-" },
            new() { Uri = "/alpha", Status = "200", UserAgent = "ua-g", Referrer = "-" }
        };

        var result = builder.BuildScoredIp("192.0.2.20", rows, rows.Count);

        Assert.Equal("/board/top", result.TopUrl);
        Assert.Equal(3, result.TopUrlCount);
        Assert.Equal(
            new[] { "/board/top", "/assetless", "/board/second", "/health", "/admin" },
            result.TopUrls.Select(item => item.Value));
        Assert.Equal(10, result.Http200Count);
        Assert.Equal("/assetless", result.Top200Url);
        Assert.Equal(4, result.BoardAccessCount);
        Assert.Equal(7, result.UserAgentCount);
        Assert.Equal(
            new[] { "ua-b", "ua-a", "ua-c", "ua-d", "ua-e" },
            result.TopUserAgents.Select(item => item.Value));
    }

    [Fact]
    public void Build_KeepsTop404UrlsAndIpsOrderedByCountThenName()
    {
        var builder = new LogAnalysisPayloadBuilder(new LogAnalysisRuntimeSettings());
        var rows = new List<ParsedLogRow>();
        for (var index = 1; index <= 14; index++)
        {
            var count = 31 - index;
            for (var request = 0; request < count; request++)
            {
                rows.Add(new ParsedLogRow
                {
                    Uri = $"/missing/{index:D2}",
                    Ip = $"192.0.2.{index:D2}",
                    Status = "404",
                    UserAgent = "test-agent",
                    Referrer = "-"
                });
            }
        }

        foreach (var (url, ip) in new[]
        {
            ("/missing/zeta", "198.51.100.90"),
            ("/missing/alpha", "198.51.100.20"),
            ("/missing/beta", "198.51.100.10")
        })
        {
            for (var request = 0; request < 16; request++)
            {
                rows.Add(new ParsedLogRow
                {
                    Uri = url,
                    Ip = ip,
                    Status = "404",
                    UserAgent = "test-agent",
                    Referrer = "-"
                });
            }
        }

        var result = builder.Build(rows, CancellationToken.None);

        Assert.Equal(
            Enumerable.Range(1, 14).Select(index => $"/missing/{index:D2}")
                .Concat(["/missing/alpha"]),
            result.Top404Urls.Select(item => item.Value));
        Assert.Equal(
            Enumerable.Range(1, 14).Select(index => $"192.0.2.{index:D2}")
                .Concat(["198.51.100.10"]),
            result.Top404Ips.Select(item => item.Value));
    }

    [Fact]
    public void UrlAttackDetailBuilder_KeepsIpSharesAndRemainderCounts()
    {
        var settings = new LogAnalysisRuntimeSettings();
        var builder = new UrlAttackDetailBuilder(new LogAnalysisDetectionRules(settings));
        var rows = new List<ParsedLogRow>();
        for (var index = 1; index <= 35; index++)
        {
            for (var request = 0; request < 2; request++)
            {
                rows.Add(new ParsedLogRow
                {
                    Uri = "/missing/large-ip-set",
                    Ip = $"192.0.2.{index:D2}",
                    Status = "404",
                    UserAgent = "test-agent",
                    Referrer = "-"
                });
            }
        }

        var detail = Assert.Single(builder.BuildDetails(rows, 30));

        Assert.Equal(70, detail.TotalRequests);
        Assert.Equal(35, detail.UniqueIpCount);
        Assert.Equal(6, detail.Top3IpRequestCount);
        Assert.Equal(20, detail.Top10IpRequestCount);
        Assert.Equal(60, detail.Top30IpRequestCount);
        Assert.Equal(5, detail.RemainingIpCount);
        Assert.Equal(10, detail.RemainingRequestCount);
        Assert.Equal(
            Enumerable.Range(1, 3).Select(index => $"192.0.2.{index:D2}"),
            detail.TopIps.Select(item => item.Ip));
    }

    [Fact]
    public void BuildNotFoundScanIp_KeepsTopUrlAndRepresentativeUserAgentOrdering()
    {
        var settings = new LogAnalysisRuntimeSettings();
        var builder = new NotFoundScanIpBuilder(new LogAnalysisDetectionRules(settings));
        var rows = new List<ParsedLogRow>();
        AddRows("/wp-admin", 5);
        AddRows("/zeta", 4);
        AddRows("/alpha", 4);
        AddRows("/beta", 3);
        AddRows("/gamma", 2);

        var result = builder.BuildNotFoundScanIp("192.0.2.55", rows);

        Assert.Equal(
            new[] { "/wp-admin", "/alpha", "/zeta", "/beta", "/gamma" },
            result.TopUrls.Select(item => item.Value));
        Assert.Equal("ua-a", result.UserAgent);
        Assert.Equal(5, result.SensitiveProbeCount);

        void AddRows(string url, int count)
        {
            for (var request = 0; request < count; request++)
            {
                rows.Add(new ParsedLogRow
                {
                    Uri = url,
                    Status = "404",
                    UserAgent = rows.Count % 2 == 0 ? "ua-z" : "ua-a",
                    Referrer = "-"
                });
            }
        }
    }
}
