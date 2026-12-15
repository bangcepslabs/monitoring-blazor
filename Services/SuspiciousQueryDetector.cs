using System.Net;
using System.Text.RegularExpressions;

namespace Monitoring.Blazor.Services;

public sealed record SuspiciousQueryMatch(string QueryString, IReadOnlyList<string> Reasons);

public static class SuspiciousQueryDetector
{
    private static readonly string[] TraversalPatterns =
    [
        "%2e%2e", "../", "..\\", "%5c", "%2f", "%252e%252e", "..%2f", "..%5c"
    ];

    private static readonly string[] XssPatterns =
    [
        "<script", "%3cscript", "onerror=", "onload=", "alert(", "javascript:", "document.cookie", "svg/onload", "img src=x"
    ];

    private static readonly string[] SqlInjectionPatterns =
    [
        "union select", "information_schema", " or 1=1", "' or '1'='1", "\" or \"1\"=\"1", "sleep(", "benchmark(",
        "waitfor delay", "xp_cmdshell", "select@@version", "cast(", "convert("
    ];

    private static readonly string[] CommandInjectionPatterns =
    [
        "cmd=", "exec=", "powershell", "wget ", "curl ", "bash ", "cmd.exe", "/bin/sh", "/bin/bash", "nc -e", "certutil", "tftp "
    ];

    private static readonly string[] ProbingPatterns =
    [
        "/etc/passwd", "web.config", "win.ini", "administrator", "phpmyadmin", "wp-", ".git/config", ".svn/entries", "id_rsa",
        "docker-compose", "application.properties"
    ];

    private static readonly string[] FileInclusionPatterns =
    [
        "file=", "path=", "page=", "include=", "template=", "php://", "file://", "data://", "expect://"
    ];

    private static readonly string[] RemoteCodeExecutionPatterns =
    [
        "${jndi:", "${::-j}", "#{", "class.module.classloader", "_method=delete", "_method=put", "deserialize", "ysoserial"
    ];

    private static readonly Regex TraversalMatcher = CreateMatcher(TraversalPatterns);
    private static readonly Regex XssMatcher = CreateMatcher(XssPatterns);
    private static readonly Regex SqlInjectionMatcher = CreateMatcher(SqlInjectionPatterns);
    private static readonly Regex CommandInjectionMatcher = CreateMatcher(CommandInjectionPatterns);
    private static readonly Regex ProbingMatcher = CreateMatcher(ProbingPatterns);
    private static readonly Regex FileInclusionMatcher = CreateMatcher(FileInclusionPatterns);
    private static readonly Regex RemoteCodeExecutionMatcher = CreateMatcher(RemoteCodeExecutionPatterns);

    public static SuspiciousQueryMatch? Detect(string? uri)
    {
        if (string.IsNullOrWhiteSpace(uri)) return null;
        var questionIndex = uri.IndexOf('?');
        if (questionIndex < 0 || questionIndex == uri.Length - 1) return null;
        var query = uri[(questionIndex + 1)..];
        var hashIndex = query.IndexOf('#');
        if (hashIndex >= 0) query = query[..hashIndex];
        query = query.Trim();
        if (string.IsNullOrWhiteSpace(query)) return null;

        var reasons = new List<string>();
        var queryVariants = ExpandQueryVariants(query);

        if (query.Length >= 120) reasons.Add("long_query");
        if (ContainsAny(queryVariants, TraversalMatcher))
            reasons.Add("traversal_or_encoded_path");
        if (ContainsAny(queryVariants, XssMatcher))
            reasons.Add("xss_pattern");
        if (ContainsAny(queryVariants, SqlInjectionMatcher))
            reasons.Add("sqli_pattern");
        if (ContainsAny(queryVariants, CommandInjectionMatcher))
            reasons.Add("command_injection_pattern");
        if (ContainsAny(queryVariants, ProbingMatcher))
            reasons.Add("probing_pattern");
        if (ContainsAny(queryVariants, FileInclusionMatcher))
            reasons.Add("lfi_or_rfi_pattern");
        if (ContainsAny(queryVariants, RemoteCodeExecutionMatcher))
            reasons.Add("rce_or_framework_probe_pattern");
        if (query.Count(character => character == '&') >= 6) reasons.Add("many_parameters");

        return reasons.Count == 0 ? null : new SuspiciousQueryMatch(query, reasons);
    }

    private static bool ContainsAny(IReadOnlyList<string> variants, Regex matcher)
    {
        foreach (var variant in variants)
        {
            if (matcher.IsMatch(variant)) return true;
        }

        return false;
    }

    private static Regex CreateMatcher(IEnumerable<string> patterns) => new(
        $"(?:{string.Join('|', patterns.Select(Regex.Escape))})",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);

    private static IReadOnlyList<string> ExpandQueryVariants(string query)
    {
        var values = new List<string> { query };
        var current = query;
        for (var i = 0; i < 2; i++)
        {
            string decoded;
            try { decoded = WebUtility.UrlDecode(current); }
            catch { break; }
            if (string.IsNullOrWhiteSpace(decoded) || values.Contains(decoded, StringComparer.OrdinalIgnoreCase)) break;
            values.Add(decoded);
            current = decoded;
        }
        return values;
    }
}
