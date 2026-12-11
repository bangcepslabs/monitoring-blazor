using Monitoring.Blazor.Models;
using Monitoring.Blazor.Services;
using Microsoft.EntityFrameworkCore;
using System.Text.Json;
using System.Globalization;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.JSInterop;

namespace Monitoring.Blazor.Components.Pages;

public partial class LogParser
{
    private async Task ExportToExcel()
    {
        if (IsWorkspaceMode)
        {
            var criteria = BuildFilterCriteria();
            var values = new Dictionary<string, string>
            {
                ["statusGroup"] = criteria.StatusGroup,
                ["statusCode"] = criteria.StatusCode,
                ["urlQuery"] = criteria.UrlQuery,
                ["methodQuery"] = criteria.MethodQuery,
                ["textQuery"] = criteria.TextQuery,
                ["excludeIpQuery"] = criteria.ExcludeIpQuery,
                ["date"] = criteria.Date,
                ["time"] = criteria.Time,
                ["ip"] = criteria.Ip,
                ["method"] = criteria.Method,
                ["uri"] = criteria.Uri,
                ["status"] = criteria.Status,
                ["referrer"] = criteria.Referrer,
                ["userAgent"] = criteria.UserAgent,
                ["sorts"] = string.Join(',', Sorts.Select(sort => $"{sort.Column}:{(sort.Ascending ? "asc" : "desc")}"))
            };
            var queryString = string.Join('&', values.Select(pair => $"{Uri.EscapeDataString(pair.Key)}={Uri.EscapeDataString(pair.Value)}"));
            var exportUri = new Uri(new Uri(NavigationManager.BaseUri), $"api/log-parser/workspaces/{WorkspaceId}/export?{queryString}");
            NavigationManager.NavigateTo(exportUri.ToString(), forceLoad: true);
            return;
        }

        var rows = GetFilteredRows();
        var header = "date,time,ip,method,uri,status,referrer,user_agent";
        var lines = new List<string> { header };

        foreach (var row in rows)
        {
            lines.Add(string.Join(separator: ",", new[]
            {
                Csv(row.Date),
                Csv(row.Time),
                Csv(row.Ip),
                Csv(row.Method),
                Csv(row.Uri),
                Csv(row.Status),
                Csv(row.Referrer),
                Csv(row.UserAgent)
            }));
        }

        var csv = "\uFEFF" + string.Join("\n", lines);
        await JS.InvokeVoidAsync("exporter.download", "log-export.csv", csv);
    }

    private async Task RunExportNow()
    {
        if (IsRunningExport)
        {
            return;
        }

        IsRunningExport = true;
        ExportMessage = null;
        try
        {
            var response = await JS.InvokeAsync<BrowserApiResponse>(
                "monitorSettings.postJson", "api/log-export/run", new { }, null);
            if (!response.Ok)
            {
                Logger.LogWarning("Log export request returned HTTP {StatusCode}.", response.Status);
                ExportMessage = LogParserFeedback.ForFailure(LogParserOperation.Export, Language);
                return;
            }

            var payload = string.IsNullOrWhiteSpace(response.Body)
                ? null
                : JsonSerializer.Deserialize<Dictionary<string, string>>(response.Body, JsonSerializerOptions.Web);
            ExportMessage = LogParserFeedback.ExportResult(payload?.GetValueOrDefault("message"), Language);
        }
        catch (Exception ex)
        {
            Logger.LogWarning("Log export request failed ({ErrorType}).", ex.GetType().Name);
            ExportMessage = LogParserFeedback.ForFailure(LogParserOperation.Export, Language);
        }
        finally
        {
            IsRunningExport = false;
        }
    }

}
