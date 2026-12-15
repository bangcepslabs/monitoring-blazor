using System.Globalization;
using System.IO.Compression;
using System.Net;
using System.Text;
using Microsoft.JSInterop;
using Monitoring.Blazor.Models;
using Monitoring.Blazor.Services;

namespace Monitoring.Blazor.Components.Pages;

public partial class IpAnalysis
{
    private enum IpAnalysisTab
    {
        Single,
        Batch
    }

    private IpApiResult? ipResult;
    private string IpInput { get; set; } = string.Empty;
    private string BatchInput { get; set; } = string.Empty;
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

    private int BatchRequestedCount => IpBatchInputLimits.IsWithinLimit(BatchInput) ? GetBatchInputs().Count : 0;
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
        try
        {
            var result = await IpService.GetIpInfoAsync(input);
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
                    InfoMessage = "위치 정보는 조회되었지만 좌표가 없어 지도를 표시할 수 없습니다.";
                }
            }
            else
            {
                ErrorMessage = "IP 정보를 가져오지 못했습니다. 다시 시도해 주세요.";
            }
        }
        catch (Exception ex)
        {
            Logger.LogWarning("IP lookup failed ({ErrorType}).", ex.GetType().Name);
            ErrorMessage = PageOperationFeedback.For(PageOperation.IpLookup, Language);
            ipResult = null;
        }
        finally
        {
            IsLoading = false;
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
            BatchWarningMessage = "다중 조회는 너무 빠르게 반복할 수 없도록 10초 쿨다운이 적용됩니다. 잠시 후 다시 시도해 주세요.";
            return;
        }

        var parseResult = ParseBatchInputs();
        var ips = parseResult.Inputs;
        if (HasLooseBatchSeparators(BatchInput))
        {
            BatchWarningMessage = "권장 형식은 한 줄에 IP 하나씩입니다. 현재 입력은 구분자를 자동 해석했습니다.";
        }

        if (parseResult.InvalidCount > 0)
        {
            BatchWarningMessage = $"유효하지 않은 항목 {parseResult.InvalidCount}개를 제외했습니다. IP는 한 줄에 하나씩 넣는 것이 가장 안전합니다.";
        }

        if (parseResult.DuplicateCount > 0)
        {
            BatchWarningMessage = AppendWarning(BatchWarningMessage, $"중복 IP {parseResult.DuplicateCount}개를 자동으로 제거했습니다.");
        }

        if (parseResult.Truncated)
        {
            BatchWarningMessage = AppendWarning(BatchWarningMessage, $"입력된 IP가 {parseResult.OriginalCount}개라서 처음 20개만 조회합니다.");
        }

        if (ips.Count == 0)
        {
            BatchResults = [];
            BatchInfoMessage = "최소 1개 이상의 유효한 IP를 입력해 주세요.";
            return;
        }

        IsLoadingBatch = true;
        try
        {
            var results = new List<IpApiResult>(ips.Count);
            for (var index = 0; index < ips.Count; index++)
            {
                var ip = ips[index];
                BatchInfoMessage = $"조회 중: {index + 1}/{ips.Count} - {ip}";
                results.Add(await IpService.GetIpInfoAsync(ip));
            }

            BatchResults = results;
            _lastBatchAnalyzeUtc = now;
            BatchInfoMessage = $"다중 조회 완료: {BatchSuccessCount}개 성공, {BatchFailureCount}개 실패.";
        }
        catch (Exception ex)
        {
            BatchResults = [];
            Logger.LogWarning("Batch IP lookup failed ({ErrorType}).", ex.GetType().Name);
            BatchInfoMessage = PageOperationFeedback.For(PageOperation.IpLookup, Language);
        }
        finally
        {
            IsLoadingBatch = false;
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
            BatchInfoMessage = "내보낼 결과가 없습니다.";
            return;
        }

        var bytes = BuildBatchExcel(BatchResults);
        await JSRuntime.InvokeVoidAsync(
            "exporter.downloadBinary",
            $"ip-analysis-{DateTime.UtcNow:yyyyMMdd-HHmmss}.xlsx",
            bytes,
            "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet");
    }

    private (List<string> Inputs, int OriginalCount, int InvalidCount, int DuplicateCount, bool Truncated) ParseBatchInputs()
    {
        var tokens = (BatchInput ?? string.Empty)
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

    private List<string> GetBatchInputs()
    {
        return ParseBatchInputs().Inputs;
    }

    private static string AppendWarning(string? existing, string next)
        => string.IsNullOrWhiteSpace(existing) ? next : $"{existing} {next}";

    private static bool HasLooseBatchSeparators(string? input)
        => !string.IsNullOrWhiteSpace(input) && (input.Contains(',') || input.Contains(';') || input.Contains('\t'));

    private static byte[] BuildBatchExcel(IReadOnlyList<IpApiResult> rows)
    {
        using var memoryStream = new MemoryStream();
        using (var zip = new ZipArchive(memoryStream, ZipArchiveMode.Create, leaveOpen: true))
        {
            WriteZipEntry(zip, "[Content_Types].xml", BuildContentTypesXml());
            WriteZipEntry(zip, "_rels/.rels", BuildRootRelsXml());
            WriteZipEntry(zip, "xl/workbook.xml", BuildWorkbookXml());
            WriteZipEntry(zip, "xl/_rels/workbook.xml.rels", BuildWorkbookRelsXml());
            WriteZipEntry(zip, "xl/styles.xml", BuildStylesXml());
            WriteZipEntry(zip, "xl/worksheets/sheet1.xml", BuildWorksheetXml(rows));
        }

        return memoryStream.ToArray();
    }

    private static void WriteZipEntry(ZipArchive zip, string path, string content)
    {
        var entry = zip.CreateEntry(path, CompressionLevel.Fastest);
        using var stream = entry.Open();
        using var writer = new StreamWriter(stream, new UTF8Encoding(false));
        writer.Write(content);
    }

    private static string BuildContentTypesXml() => """
<?xml version="1.0" encoding="UTF-8" standalone="yes"?>
<Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types">
  <Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/>
  <Default Extension="xml" ContentType="application/xml"/>
  <Override PartName="/xl/workbook.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml"/>
  <Override PartName="/xl/worksheets/sheet1.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml"/>
  <Override PartName="/xl/styles.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.styles+xml"/>
</Types>
""";

    private static string BuildRootRelsXml() => """
<?xml version="1.0" encoding="UTF-8" standalone="yes"?>
<Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">
  <Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument" Target="xl/workbook.xml"/>
</Relationships>
""";

    private static string BuildWorkbookXml() => """
<?xml version="1.0" encoding="UTF-8" standalone="yes"?>
<workbook xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main" xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships">
  <sheets>
    <sheet name="IP Analysis" sheetId="1" r:id="rId1"/>
  </sheets>
</workbook>
""";

    private static string BuildWorkbookRelsXml() => """
<?xml version="1.0" encoding="UTF-8" standalone="yes"?>
<Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">
  <Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet" Target="worksheets/sheet1.xml"/>
  <Relationship Id="rId2" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/styles" Target="styles.xml"/>
</Relationships>
""";

    private static string BuildStylesXml() => """
<?xml version="1.0" encoding="UTF-8" standalone="yes"?>
<styleSheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main">
  <fonts count="1"><font><sz val="11"/><color rgb="FF000000"/><name val="Calibri"/></font></fonts>
  <fills count="1"><fill><patternFill patternType="none"/></fill></fills>
  <borders count="1"><border><left/><right/><top/><bottom/><diagonal/></border></borders>
  <cellStyleXfs count="1"><xf numFmtId="0" fontId="0" fillId="0" borderId="0"/></cellStyleXfs>
  <cellXfs count="1"><xf numFmtId="0" fontId="0" fillId="0" borderId="0" xfId="0"/></cellXfs>
</styleSheet>
""";

    private static string BuildWorksheetXml(IReadOnlyList<IpApiResult> rows)
    {
        static string Col(int index)
        {
            var dividend = index;
            var columnName = string.Empty;
            while (dividend > 0)
            {
                var modulo = (dividend - 1) % 26;
                columnName = Convert.ToChar('A' + modulo) + columnName;
                dividend = (dividend - modulo) / 26;
            }

            return columnName;
        }

        static string Escape(string? value)
            => System.Security.SecurityElement.Escape(value ?? string.Empty) ?? string.Empty;

        void AppendCell(StringBuilder builder, int column, int row, string? value)
        {
            builder.Append("<c r=\"").Append(Col(column)).Append(row).Append("\" t=\"inlineStr\"><is><t>")
                .Append(Escape(value))
                .AppendLine("</t></is></c>");
        }

        var headers = new[]
        {
            "IP", "Status", "Country", "CountryCode", "Region", "RegionName", "City", "Zip",
            "Lat", "Lon", "Timezone", "ISP", "Org", "AS"
        };

        var sb = new StringBuilder();
        sb.AppendLine("""<?xml version="1.0" encoding="UTF-8" standalone="yes"?>""");
        sb.AppendLine("""<worksheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main">""");
        sb.AppendLine("<sheetData>");
        sb.AppendLine("<row r=\"1\">");
        for (var i = 0; i < headers.Length; i++)
        {
            sb.Append("<c r=\"").Append(Col(i + 1)).Append("1\" t=\"inlineStr\"><is><t>")
                .Append(Escape(headers[i]))
                .AppendLine("</t></is></c>");
        }
        sb.AppendLine("</row>");

        for (var rowIndex = 0; rowIndex < rows.Count; rowIndex++)
        {
            var row = rows[rowIndex];
            var excelRow = rowIndex + 2;
            sb.Append("<row r=\"").Append(excelRow).AppendLine("\">");
            AppendCell(sb, 1, excelRow, row.Ip);
            AppendCell(sb, 2, excelRow, row.Status);
            AppendCell(sb, 3, excelRow, row.Country);
            AppendCell(sb, 4, excelRow, row.CountryCode);
            AppendCell(sb, 5, excelRow, row.Region);
            AppendCell(sb, 6, excelRow, row.RegionName);
            AppendCell(sb, 7, excelRow, row.City);
            AppendCell(sb, 8, excelRow, row.Zip);
            AppendCell(sb, 9, excelRow, row.Lat == 0 ? string.Empty : row.Lat.ToString("0.000000", CultureInfo.InvariantCulture));
            AppendCell(sb, 10, excelRow, row.Lon == 0 ? string.Empty : row.Lon.ToString("0.000000", CultureInfo.InvariantCulture));
            AppendCell(sb, 11, excelRow, row.Timezone);
            AppendCell(sb, 12, excelRow, row.Isp);
            AppendCell(sb, 13, excelRow, row.Org);
            AppendCell(sb, 14, excelRow, row.As);
            sb.AppendLine("</row>");
        }

        sb.AppendLine("</sheetData>");
        sb.AppendLine("</worksheet>");
        return sb.ToString();
    }

    private static bool TryValidateIp(string input, out string errorMessage)
    {
        if (string.IsNullOrWhiteSpace(input))
        {
            errorMessage = "IP를 입력해 주세요.";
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
