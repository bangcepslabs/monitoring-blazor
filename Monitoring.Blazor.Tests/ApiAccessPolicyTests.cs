using Microsoft.AspNetCore.Http;
using Monitoring.Blazor.Services;
using Xunit;

namespace Monitoring.Blazor.Tests;

public sealed class ApiAccessPolicyTests
{
    [Theory]
    [InlineData("/api/settings/backup")]
    [InlineData("/api/sql/slow-queries")]
    [InlineData("/api/sql/blocking-queries")]
    [InlineData("/api/sql/top-io-queries")]
    [InlineData("/api/runtime/ollama")]
    [InlineData("/api/runtime/log-analysis-rules")]
    [InlineData("/api/log-export/run")]
    [InlineData("/api/admin/data-health/cleanup")]
    public void RequiresAdmin_ProtectsSensitiveRoutes(string path)
    {
        Assert.True(ApiAccessPolicy.RequiresAdmin(new PathString(path)));
    }

    [Fact]
    public void IngestEndpointIsTheOnlyPublicApiPath()
    {
        Assert.True(ApiAccessPolicy.IsPublicIngest(new PathString("/api/monitor/client-message")));
        Assert.False(ApiAccessPolicy.IsPublicIngest(new PathString("/api/monitor/all")));
        Assert.False(ApiAccessPolicy.IsPublicIngest(new PathString("/api/monitor/history")));
        Assert.False(ApiAccessPolicy.IsPublicIngest(new PathString("/api/ollama/history")));
    }
}
