using System.Net;
using Microsoft.JSInterop;
using Monitoring.Blazor.Models;
using Monitoring.Blazor.Services;

namespace Monitoring.Blazor.Components.Pages;

public partial class IpAnalysis
{
    private readonly CancellationTokenSource _pageLifetimeCts = new();

    private enum IpAnalysisTab
    {
        Single,
        Batch
    }

    private IpApiResult? ipResult;
    private string IpInput { get; set; } = string.Empty;
    private string _batchInput = string.Empty;
    private (List<string> Inputs, int OriginalCount, int InvalidCount, int DuplicateCount, bool Truncated) _batchParseResult = ([], 0, 0, 0, false);
    private string BatchInput
    {
        get => _batchInput;
        set
        {
            value ??= string.Empty;
            if (string.Equals(_batchInput, value, StringComparison.Ordinal))
            {
                return;
            }

            _batchInput = value;
            _batchParseResult = IpBatchInputLimits.IsWithinLimit(value)
                ? ParseBatchInputs(value)
                : ([], 0, 0, 0, false);
        }
    }
    private bool IsLoading { get; set; }
    private bool IsLoadingBatch { get; set; }
    private string? ErrorMessage { get; set; }
    private string? InfoMessage { get; set; }
    private string? BatchInfoMessage { get; set; }
    private string? BatchWarningMessage { get; set; }
    private List<IpApiResult> BatchResults { get; set; } = [];
    private IpAnalysisTab ActiveTab { get; set; } = IpAnalysisTab.Single;
    private DateTimeOffset? _lastBatchAnalyzeUtc;
    private bool _mapInitializationPending;
    private IJSObjectReference? _mapModule;
    private IJSObjectReference? _exportModule;

    private string DisplayIp => ipResult?.Ip ?? "-";
    private string LocationSummary
        => ipResult is null
            ? "-"
            : JoinOrDash(", ", ipResult.Country, ipResult.RegionName, ipResult.City);

    private string DisplayRegion
        => JoinOrDash(" / ", ipResult?.Region, ipResult?.RegionName);

    private string MapStatusText
        => ActiveTab == IpAnalysisTab.Single
            ? (ipResult is null
                ? Language.T("표시할 위치 정보가 없습니다", "No location loaded")
                : HasValidCoordinates(ipResult)
                    ? Language.T("지도에 위치를 표시했습니다", "Location shown on the map")
                    : Language.T("좌표 정보가 없습니다", "Coordinates unavailable"))
            : BatchResults.Count == 0
                ? Language.T("일괄 조회 결과가 없습니다", "No batch results")
                : Language.T($"결과 {BatchResults.Count}개 준비됨", $"{BatchResults.Count} result(s) ready");

    private int BatchRequestedCount => IpBatchInputLimits.IsWithinLimit(BatchInput) ? _batchParseResult.Inputs.Count : 0;
    private int BatchSuccessCount => BatchResults.Count(IsSuccess);
    private int BatchFailureCount => BatchResults.Count(x => !IsSuccess(x));

    private static string DisplayOrDash(string? value)
        => string.IsNullOrWhiteSpace(value) ? "-" : value;

    private static string JoinOrDash(string separator, params string?[] values)
    {
        var text = string.Join(separator, values.Where(value => !string.IsNullOrWhiteSpace(value)));
        return string.IsNullOrWhiteSpace(text) ? "-" : text;
    }

    private static string FormatCoordinate(double value)
        => Math.Abs(value) < 0.000001 ? "-" : value.ToString("0.000000");

    private async Task AnalyzeIpAsync()
    {
        ErrorMessage = null;
        InfoMessage = null;

        var input = IpInput.Trim();
        if (!TryValidateIp(input, out var validationError))
        {
            ErrorMessage = validationError;
            ipResult = null;
            return;
        }

        IsLoading = true;
        var cancellationToken = _pageLifetimeCts.Token;
        try
        {
            var result = await IpService.GetIpInfoAsync(input, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            ipResult = result;

            if (IsSuccess(result))
            {
                if (HasValidCoordinates(result))
                {
                    // The map is initialized after the result is rendered, so the target element
                    // is guaranteed to exist even when the user has just changed tabs.
                    _mapInitializationPending = true;
                }
                else
                {
                    InfoMessage = Language.T(
                        "위치 정보는 조회되었지만 좌표가 없어 지도를 표시할 수 없습니다.",
                        "Location information was retrieved, but coordinates are unavailable for the map.");
                }
            }
            else
            {
                ErrorMessage = Language.T("IP 정보를 가져오지 못했습니다. 다시 시도해 주세요.", "Could not retrieve IP information. Please try again.");
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return;
        }
        catch (Exception ex)
        {
            Logger.LogWarning("IP lookup failed ({ErrorType}).", ex.GetType().Name);
            ErrorMessage = PageOperationFeedback.For(PageOperation.IpLookup, Language);
            ipResult = null;
        }
        finally
        {
            if (!cancellationToken.IsCancellationRequested)
            {
                IsLoading = false;
            }
        }
    }

    private async Task ClearResultAsync()
    {
        ipResult = null;
        _mapInitializationPending = false;
        ErrorMessage = null;
        InfoMessage = null;
        IpInput = string.Empty;
        await Task.CompletedTask;
    }

    private Task SetTabAsync(IpAnalysisTab tab)
    {
        ActiveTab = tab;
        ErrorMessage = null;
        InfoMessage = null;

        if (tab == IpAnalysisTab.Single && ipResult is not null && HasValidCoordinates(ipResult))
        {
            // The #map element is conditionally rendered. Deferring this until
            // OnAfterRenderAsync prevents Leaflet from receiving a missing element.
            _mapInitializationPending = true;
        }
        else if (tab == IpAnalysisTab.Batch)
        {
            _mapInitializationPending = false;
        }

        return Task.CompletedTask;
    }

    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        if (!_mapInitializationPending || ActiveTab != IpAnalysisTab.Single || ipResult is null || !HasValidCoordinates(ipResult))
        {
            return;
        }

        _mapInitializationPending = false;
        _mapModule ??= await JSRuntime.InvokeAsync<IJSObjectReference>("import", "./js/ip-analysis-map.js");
        await _mapModule.InvokeVoidAsync("setupMap", "map", ipResult.Lat, ipResult.Lon);
    }

    public async ValueTask DisposeAsync()
    {
        _pageLifetimeCts.Cancel();

        if (_exportModule is not null)
        {
            try
            {
                await _exportModule.DisposeAsync();
            }
            catch (JSDisconnectedException)
            {
                // The browser circuit may close before the module can be released.
            }
        }

        if (_mapModule is null) return;

        try
        {
            await _mapModule.InvokeVoidAsync("removeMap", "map");
            await _mapModule.DisposeAsync();
        }
        catch (JSDisconnectedException)
        {
            // The browser circuit may close before the module can be released.
        }
    }

    private async Task AnalyzeBatchAsync()
    {
        ErrorMessage = null;
        BatchInfoMessage = null;
        BatchWarningMessage = null;

        if (!IpBatchInputLimits.IsWithinLimit(BatchInput))
        {
            BatchResults = [];
            BatchWarningMessage = Language.T(
                $"일괄 조회 입력은 최대 {IpBatchInputLimits.MaxCharacters:N0}자까지 허용됩니다. 입력을 줄여 주세요.",
                $"Batch lookup input is limited to {IpBatchInputLimits.MaxCharacters:N0} characters. Reduce the input and try again.");
            return;
        }

        var now = DateTimeOffset.UtcNow;
        if (_lastBatchAnalyzeUtc is not null && now - _lastBatchAnalyzeUtc.Value < TimeSpan.FromSeconds(10))
        {
            BatchWarningMessage = Language.T(
                "다중 조회는 너무 빠르게 반복할 수 없도록 10초 쿨다운이 적용됩니다. 잠시 후 다시 시도해 주세요.",
                "Batch lookup has a 10-second cooldown. Wait a moment before trying again.");
            return;
        }

        var parseResult = _batchParseResult;
        var ips = parseResult.Inputs;
        if (HasLooseBatchSeparators(BatchInput))
        {
            BatchWarningMessage = Language.T(
                "권장 형식은 한 줄에 IP 하나씩입니다. 현재 입력은 구분자를 자동 해석했습니다.",
                "The recommended format is one IP per line. Separators in the current input were interpreted automatically.");
        }

        if (parseResult.InvalidCount > 0)
        {
            BatchWarningMessage = Language.T(
                $"유효하지 않은 항목 {parseResult.InvalidCount}개를 제외했습니다. IP는 한 줄에 하나씩 넣는 것이 가장 안전합니다.",
                $"Skipped {parseResult.InvalidCount} invalid entries. For best results, enter one IP address per line.");
        }

        if (parseResult.DuplicateCount > 0)
        {
            BatchWarningMessage = AppendWarning(
                BatchWarningMessage,
                Language.T($"중복 IP {parseResult.DuplicateCount}개를 자동으로 제거했습니다.", $"Removed {parseResult.DuplicateCount} duplicate IP addresses."));
        }

        if (parseResult.Truncated)
        {
            BatchWarningMessage = AppendWarning(
                BatchWarningMessage,
                Language.T($"입력된 IP가 {parseResult.OriginalCount}개라서 처음 20개만 조회합니다.", $"There are {parseResult.OriginalCount} IP addresses; only the first 20 will be looked up."));
        }

        if (ips.Count == 0)
        {
            BatchResults = [];
            ErrorMessage = Language.T("최소 1개 이상의 유효한 IP를 입력해 주세요.", "Enter at least one valid IP address.");
            return;
        }

        IsLoadingBatch = true;
        var cancellationToken = _pageLifetimeCts.Token;
        try
        {
            var results = new List<IpApiResult>(ips.Count);
            for (var index = 0; index < ips.Count; index++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var ip = ips[index];
                BatchInfoMessage = Language.T(
                    $"조회 중: {index + 1}/{ips.Count} - {ip}",
                    $"Looking up {index + 1}/{ips.Count}: {ip}");
                results.Add(await IpService.GetIpInfoAsync(ip, cancellationToken));
            }

            cancellationToken.ThrowIfCancellationRequested();
            BatchResults = results;
            _lastBatchAnalyzeUtc = now;
            BatchInfoMessage = Language.T(
                $"다중 조회 완료: {BatchSuccessCount}개 성공, {BatchFailureCount}개 실패.",
                $"Batch lookup complete: {BatchSuccessCount} succeeded, {BatchFailureCount} failed.");
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return;
        }
        catch (Exception ex)
        {
            BatchResults = [];
            Logger.LogWarning("Batch IP lookup failed ({ErrorType}).", ex.GetType().Name);
            ErrorMessage = PageOperationFeedback.For(PageOperation.IpLookup, Language);
        }
        finally
        {
            if (!cancellationToken.IsCancellationRequested)
            {
                IsLoadingBatch = false;
            }
        }
    }

    private async Task ClearBatchResultAsync()
    {
        BatchResults = [];
        BatchInput = string.Empty;
        BatchInfoMessage = null;
        BatchWarningMessage = null;
        await Task.CompletedTask;
    }

    private async Task ExportBatchToExcelAsync()
    {
        if (BatchResults.Count == 0)
        {
            BatchInfoMessage = Language.T("내보낼 결과가 없습니다.", "There are no results to export.");
            return;
        }

        var bytes = IpAnalysisExcelExporter.Build(BatchResults);
        _exportModule ??= await JSRuntime.InvokeAsync<IJSObjectReference>("import", "./js/export.js");
        await JSRuntime.InvokeVoidAsync(
            "exporter.downloadBinary",
            $"ip-analysis-{DateTime.UtcNow:yyyyMMdd-HHmmss}.xlsx",
            bytes,
            "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet");
    }

    private static (List<string> Inputs, int OriginalCount, int InvalidCount, int DuplicateCount, bool Truncated) ParseBatchInputs(string? input)
    {
        var tokens = (input ?? string.Empty)
            .Split(new[] { '\r', '\n', ',', ';', '\t', ' ' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .ToList();

        var valid = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var invalidCount = 0;
        var duplicateCount = 0;
        foreach (var ip in tokens)
        {
            if (!TryValidateIp(ip, out _))
            {
                invalidCount++;
                continue;
            }

            if (!seen.Add(ip))
            {
                duplicateCount++;
                continue;
            }

            valid.Add(ip);
        }

        var truncated = valid.Count > 20;
        if (truncated)
        {
            return (valid.Take(20).ToList(), tokens.Count, invalidCount, duplicateCount, true);
        }

        return (valid, tokens.Count, invalidCount, duplicateCount, false);
    }

    private static string AppendWarning(string? existing, string next)
        => string.IsNullOrWhiteSpace(existing) ? next : $"{existing} {next}";

    private static bool HasLooseBatchSeparators(string? input)
        => !string.IsNullOrWhiteSpace(input) && (input.Contains(',') || input.Contains(';') || input.Contains('\t'));

    private static bool TryValidateIp(string input, out string errorMessage)
    {
        if (string.IsNullOrWhiteSpace(input))
        {
            errorMessage = "IP를 입력해 주세요.";
            return false;
        }

        if (input.Length > IpBatchInputLimits.MaxAddressLength)
        {
            errorMessage = $"IP 주소는 최대 {IpBatchInputLimits.MaxAddressLength}자까지 입력할 수 있습니다.";
            return false;
        }

        if (!IPAddress.TryParse(input, out _))
        {
            errorMessage = "올바른 IP 형식이 아닙니다.";
            return false;
        }

        errorMessage = string.Empty;
        return true;
    }

    private static bool IsSuccess(IpApiResult result)
        => string.Equals(result.Status, "success", StringComparison.OrdinalIgnoreCase);

    private static bool HasValidCoordinates(IpApiResult result)
        => Math.Abs(result.Lat) > 0.000001 || Math.Abs(result.Lon) > 0.000001;
}
