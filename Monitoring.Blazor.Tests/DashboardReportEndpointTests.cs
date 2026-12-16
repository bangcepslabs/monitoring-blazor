using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Monitoring.Blazor.Services;
using Xunit;

namespace Monitoring.Blazor.Tests;

public sealed class DashboardReportEndpointTests
{
    [Fact]
    public async Task CreateReportFileResult_WritesJsonToResponseAndPreservesDownloadName()
    {
        var generatedUtc = new DateTime(2026, 12, 17, 12, 30, 45, DateTimeKind.Utc);
        var report = new DashboardReportEndpointExtensions.DashboardReportDto
        {
            GeneratedUtc = generatedUtc,
            HostCount = 1,
            OnlineCount = 1,
            Hosts = [new DashboardReportEndpointExtensions.DashboardReportHostDto { Hostname = "app-01" }]
        };
        var context = new DefaultHttpContext();
        using var services = new ServiceCollection().AddLogging().AddOptions().BuildServiceProvider();
        context.RequestServices = services;
        await using var responseBody = new MemoryStream();
        context.Response.Body = responseBody;

        var result = DashboardReportEndpointExtensions.CreateReportFileResult(report, generatedUtc, context.Response);
        await result.ExecuteAsync(context);

        Assert.Equal("application/json", context.Response.ContentType);
        Assert.Equal(
            "attachment; filename=\"dashboard-report-20261217-123045.json\"",
            context.Response.Headers.ContentDisposition);
        responseBody.Position = 0;
        using var json = await JsonDocument.ParseAsync(responseBody);
        Assert.Equal(1, json.RootElement.GetProperty("HostCount").GetInt32());
        Assert.Equal("app-01", json.RootElement.GetProperty("Hosts")[0].GetProperty("Hostname").GetString());
    }
}
