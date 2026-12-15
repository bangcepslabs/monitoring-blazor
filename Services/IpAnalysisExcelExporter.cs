using System.Globalization;
using System.IO.Compression;
using System.Text;
using Monitoring.Blazor.Models;

namespace Monitoring.Blazor.Services;

public static class IpAnalysisExcelExporter
{
    private static readonly string[] Headers =
    [
        "IP", "Status", "Country", "CountryCode", "Region", "RegionName", "City", "Zip",
        "Lat", "Lon", "Timezone", "ISP", "Org", "AS"
    ];

    public static byte[] Build(IReadOnlyList<IpApiResult> rows)
    {
        ArgumentNullException.ThrowIfNull(rows);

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
        static string ColumnName(int index)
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

        static bool IsValidXmlCodePoint(int value) =>
            value is 0x9 or 0xA or 0xD
                || value is >= 0x20 and <= 0xD7FF
                || value is >= 0xE000 and <= 0xFFFD
                || value is >= 0x10000 and <= 0x10FFFF;

        static string Escape(string? value)
        {
            if (string.IsNullOrEmpty(value))
            {
                return string.Empty;
            }

            var escaped = new StringBuilder(value.Length);
            foreach (var rune in value.EnumerateRunes())
            {
                if (!IsValidXmlCodePoint(rune.Value))
                {
                    continue;
                }

                escaped.Append(rune.Value switch
                {
                    '&' => "&amp;",
                    '<' => "&lt;",
                    '>' => "&gt;",
                    '\"' => "&quot;",
                    '\'' => "&apos;",
                    _ => rune.ToString()
                });
            }

            return escaped.ToString();
        }

        static void AppendCell(StringBuilder builder, int column, int row, string? value)
        {
            builder.Append("<c r=\"").Append(ColumnName(column)).Append(row).Append("\" t=\"inlineStr\"><is><t xml:space=\"preserve\">")
                .Append(Escape(value))
                .AppendLine("</t></is></c>");
        }

        static void AppendNumberCell(StringBuilder builder, int column, int row, double value)
        {
            builder.Append("<c r=\"").Append(ColumnName(column)).Append(row).Append("\"><v>")
                .Append(value.ToString("0.000000", CultureInfo.InvariantCulture))
                .AppendLine("</v></c>");
        }

        var builder = new StringBuilder();
        builder.AppendLine("""<?xml version="1.0" encoding="UTF-8" standalone="yes"?>""");
        builder.AppendLine("""<worksheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main">""");
        builder.AppendLine("<sheetData>");
        builder.AppendLine("<row r=\"1\">");
        for (var index = 0; index < Headers.Length; index++)
        {
            AppendCell(builder, index + 1, 1, Headers[index]);
        }
        builder.AppendLine("</row>");

        for (var rowIndex = 0; rowIndex < rows.Count; rowIndex++)
        {
            var row = rows[rowIndex];
            var excelRow = rowIndex + 2;
            builder.Append("<row r=\"").Append(excelRow).AppendLine("\">");
            AppendCell(builder, 1, excelRow, row.Ip);
            AppendCell(builder, 2, excelRow, row.Status);
            AppendCell(builder, 3, excelRow, row.Country);
            AppendCell(builder, 4, excelRow, row.CountryCode);
            AppendCell(builder, 5, excelRow, row.Region);
            AppendCell(builder, 6, excelRow, row.RegionName);
            AppendCell(builder, 7, excelRow, row.City);
            AppendCell(builder, 8, excelRow, row.Zip);
            if (Math.Abs(row.Lat) > 0.000001 || Math.Abs(row.Lon) > 0.000001)
            {
                AppendNumberCell(builder, 9, excelRow, row.Lat);
                AppendNumberCell(builder, 10, excelRow, row.Lon);
            }
            else
            {
                AppendCell(builder, 9, excelRow, string.Empty);
                AppendCell(builder, 10, excelRow, string.Empty);
            }
            AppendCell(builder, 11, excelRow, row.Timezone);
            AppendCell(builder, 12, excelRow, row.Isp);
            AppendCell(builder, 13, excelRow, row.Org);
            AppendCell(builder, 14, excelRow, row.As);
            builder.AppendLine("</row>");
        }

        builder.AppendLine("</sheetData>");
        builder.AppendLine("</worksheet>");
        return builder.ToString();
    }
}
