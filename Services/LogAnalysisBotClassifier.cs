using Monitoring.Blazor.Models;

namespace Monitoring.Blazor.Services;

internal static class LogAnalysisBotClassifier
{
    private static readonly (string Pattern, string Name, string Category)[] Candidates =
    [
        ("googlebot", "Googlebot", "search-engine"),
        ("bingbot", "Bingbot", "search-engine"),
        ("yandexbot", "YandexBot", "search-engine"),
        ("baiduspider", "BaiduSpider", "search-engine"),
        ("duckduckbot", "DuckDuckBot", "search-engine"),
        ("slurp", "Yahoo Slurp", "search-engine"),
        ("naverbot", "NaverBot", "search-engine"),
        ("yeti", "Naver Yeti", "search-engine"),
        ("daum", "Daum", "search-engine"),
        ("gptbot", "GPTBot", "ai"),
        ("chatgpt-user", "ChatGPT-User", "ai"),
        ("claude", "Claude", "ai"),
        ("perplexitybot", "PerplexityBot", "ai"),
        ("bytespider", "Bytespider", "ai"),
        ("ccbot", "CCBot", "ai"),
        ("anthropic-ai", "Anthropic-AI", "ai"),
        ("applebot", "Applebot", "crawler"),
        ("facebookexternalhit", "FacebookExternalHit", "crawler"),
        ("facebookbot", "FacebookBot", "crawler"),
        ("sogou", "Sogou", "crawler"),
        ("qwantbot", "QwantBot", "crawler"),
        ("mj12bot", "MJ12bot", "crawler")
    ];

    internal static BotMatch? Classify(string? userAgent)
    {
        if (string.IsNullOrWhiteSpace(userAgent) || userAgent == "-")
        {
            return null;
        }

        var value = userAgent.Trim();
        foreach (var candidate in Candidates)
        {
            if (value.Contains(candidate.Pattern, StringComparison.OrdinalIgnoreCase))
            {
                return new BotMatch(candidate.Name, candidate.Category);
            }
        }

        return null;
    }

    internal static bool IsSuspicious(string? userAgent)
    {
        if (string.IsNullOrWhiteSpace(userAgent) || userAgent.Trim() == "-")
        {
            return false;
        }

        var value = userAgent.Trim();
        return value.Length < 12 ||
            System.Text.RegularExpressions.Regex.IsMatch(
                value,
                @"(?i)(sqlmap|nikto|nmap|masscan|zgrab|whatweb|acunetix|nessus|wpscan|gobuster|dirbuster|python-requests|python-urllib|curl/|wget/|go-http-client|java/|libwww-perl|scrapy)");
    }
}
