using Monitoring.Blazor.Services;
using Xunit;

namespace Monitoring.Blazor.Tests;

public sealed class CsvExportSanitizerTests
{
    [Theory]
    [InlineData("=1+1", "'=1+1")]
    [InlineData("  =1+1", "'  =1+1")]
    [InlineData("\t=cmd", "'\t=cmd")]
    [InlineData("+SUM(A1:A2)", "'+SUM(A1:A2)")]
    [InlineData("-1+2", "'-1+2")]
    [InlineData("@SUM(A1:A2)", "'@SUM(A1:A2)")]
    public void Escape_PrefixesSpreadsheetFormulaValues(string value, string expected)
    {
        Assert.Equal($"\"{expected}\"", CsvExportSanitizer.Escape(value));
    }

    [Theory]
    [InlineData("normal text", "\"normal text\"")]
    [InlineData("text,with,commas", "\"text,with,commas\"")]
    [InlineData("text \"quoted\"", "\"text \"\"quoted\"\"\"")]
    public void Escape_QuotesCsvValues(string value, string expected)
    {
        Assert.Equal(expected, CsvExportSanitizer.Escape(value));
    }
}
