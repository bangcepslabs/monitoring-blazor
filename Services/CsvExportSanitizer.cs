namespace Monitoring.Blazor.Services;

public static class CsvExportSanitizer
{
    public static string Escape(string? value)
    {
        var text = value ?? string.Empty;
        var firstMeaningfulCharacter = 0;
        while (firstMeaningfulCharacter < text.Length &&
               (char.IsWhiteSpace(text[firstMeaningfulCharacter]) || char.IsControl(text[firstMeaningfulCharacter])))
        {
            firstMeaningfulCharacter++;
        }

        if (firstMeaningfulCharacter < text.Length && text[firstMeaningfulCharacter] is '=' or '+' or '-' or '@')
        {
            text = $"'{text}";
        }

        return $"\"{text.Replace("\"", "\"\"", StringComparison.Ordinal)}\"";
    }
}
