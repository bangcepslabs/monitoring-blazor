using System.IO.Compression;
using System.Xml.Linq;
using Monitoring.Blazor.Models;
using Monitoring.Blazor.Services;
using Xunit;

namespace Monitoring.Blazor.Tests;

public sealed class IpAnalysisExcelExporterTests
{
    private static readonly XNamespace SpreadsheetNamespace = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";

    [Fact]
    public void BuildCreatesValidWorkbookAndPreservesUntrustedValuesAsText()
    {
        var result = new IpApiResult
        {
            Ip = "=HYPERLINK(\"https://example.invalid\")",
            Status = "success",
            Country = " North <&>\u0001 South ",
            CountryCode = "NS",
            Region = "R&1",
            RegionName = "Region <One>",
            City = "\"Harbor\"",
            Zip = "00123",
            Lat = 37.1234567,
            Lon = -122.123456,
            Timezone = "Area/Test",
            Isp = "Example ISP",
            Org = "Example Org",
            As = "AS123 Example"
        };

        using var stream = new MemoryStream(IpAnalysisExcelExporter.Build([result]));
        using var archive = new ZipArchive(stream, ZipArchiveMode.Read);

        Assert.Equal(
            ["[Content_Types].xml", "_rels/.rels", "xl/workbook.xml", "xl/_rels/workbook.xml.rels", "xl/styles.xml", "xl/worksheets/sheet1.xml"],
            archive.Entries.Select(entry => entry.FullName));

        var contentTypes = ReadXml(archive, "[Content_Types].xml");
        Assert.Equal("Types", contentTypes.Root?.Name.LocalName);

        var workbook = ReadXml(archive, "xl/workbook.xml");
        Assert.Equal("IP Analysis", workbook.Descendants(SpreadsheetNamespace + "sheet").Single().Attribute("name")?.Value);

        var worksheet = ReadXml(archive, "xl/worksheets/sheet1.xml");
        var rows = worksheet.Root!
            .Element(SpreadsheetNamespace + "sheetData")!
            .Elements(SpreadsheetNamespace + "row")
            .ToArray();
        Assert.Equal(2, rows.Length);

        var headerCells = rows[0].Elements(SpreadsheetNamespace + "c").ToArray();
        Assert.Equal("IP", CellValue(headerCells[0]));
        Assert.Equal("AS", CellValue(headerCells[^1]));

        var cells = rows[1].Elements(SpreadsheetNamespace + "c").ToArray();
        Assert.All(cells.Where((_, index) => index is not (8 or 9)), cell => Assert.Equal("inlineStr", cell.Attribute("t")?.Value));
        Assert.Null(cells[8].Attribute("t"));
        Assert.Null(cells[9].Attribute("t"));
        Assert.Equal("37.123457", cells[8].Element(SpreadsheetNamespace + "v")?.Value);
        Assert.Equal("-122.123456", cells[9].Element(SpreadsheetNamespace + "v")?.Value);
        Assert.Equal("preserve", cells[2].Descendants(SpreadsheetNamespace + "t").Single().Attribute(XNamespace.Xml + "space")?.Value);
        Assert.Empty(worksheet.Descendants(SpreadsheetNamespace + "f"));
        Assert.Equal(
            [
                "=HYPERLINK(\"https://example.invalid\")", "success", " North <&> South ", "NS", "R&1", "Region <One>",
                "\"Harbor\"", "00123", "37.123457", "-122.123456", "Area/Test", "Example ISP", "Example Org", "AS123 Example"
            ],
            cells.Select(CellValue));
    }

    [Fact]
    public void BuildCreatesHeaderOnlyWorksheetWhenThereAreNoResults()
    {
        using var stream = new MemoryStream(IpAnalysisExcelExporter.Build([]));
        using var archive = new ZipArchive(stream, ZipArchiveMode.Read);
        var worksheet = ReadXml(archive, "xl/worksheets/sheet1.xml");
        var rows = worksheet.Root!
            .Element(SpreadsheetNamespace + "sheetData")!
            .Elements(SpreadsheetNamespace + "row")
            .ToArray();

        Assert.Single(rows);
        Assert.Equal(14, rows[0].Elements(SpreadsheetNamespace + "c").Count());
    }

    [Fact]
    public void BuildKeepsZeroCoordinateWhenTheOtherCoordinateIsAvailable()
    {
        using var stream = new MemoryStream(IpAnalysisExcelExporter.Build(
        [
            new IpApiResult { Ip = "192.0.2.1", Lat = 0, Lon = 12.5 },
            new IpApiResult { Ip = "192.0.2.2", Lat = 0, Lon = 0 }
        ]));
        using var archive = new ZipArchive(stream, ZipArchiveMode.Read);
        var worksheet = ReadXml(archive, "xl/worksheets/sheet1.xml");
        var rows = worksheet.Root!
            .Element(SpreadsheetNamespace + "sheetData")!
            .Elements(SpreadsheetNamespace + "row")
            .ToArray();
        var equatorCells = rows[1].Elements(SpreadsheetNamespace + "c").ToArray();
        var missingCoordinateCells = rows[2].Elements(SpreadsheetNamespace + "c").ToArray();

        Assert.Null(equatorCells[8].Attribute("t"));
        Assert.Equal("0.000000", equatorCells[8].Element(SpreadsheetNamespace + "v")?.Value);
        Assert.Equal("12.500000", equatorCells[9].Element(SpreadsheetNamespace + "v")?.Value);
        Assert.Equal("inlineStr", missingCoordinateCells[8].Attribute("t")?.Value);
        Assert.Equal("inlineStr", missingCoordinateCells[9].Attribute("t")?.Value);
        Assert.Equal(string.Empty, CellValue(missingCoordinateCells[8]));
        Assert.Equal(string.Empty, CellValue(missingCoordinateCells[9]));
    }

    private static XDocument ReadXml(ZipArchive archive, string path)
    {
        using var stream = archive.GetEntry(path)!.Open();
        return XDocument.Load(stream);
    }

    private static string? CellValue(XElement cell) =>
        cell.Element(SpreadsheetNamespace + "is")?.Element(SpreadsheetNamespace + "t")?.Value
        ?? cell.Element(SpreadsheetNamespace + "v")?.Value;
}
