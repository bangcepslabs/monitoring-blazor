using Microsoft.AspNetCore.Components;

namespace Monitoring.Blazor.Components.Pages;

public partial class LogParserSummary
{
    [Parameter] public long TotalRequestCount { get; set; }
    [Parameter] public long UniqueIpCount { get; set; }
    [Parameter] public long UniqueUrlCount { get; set; }
    [Parameter] public IReadOnlyList<KeyValuePair<string, long>> StatusSummary { get; set; } = [];
    [Parameter] public IReadOnlyList<KeyValuePair<string, long>> TopUrls { get; set; } = [];
}
