using System.Text.RegularExpressions;
using PKHeX.Core;

namespace PkGenerator.Engine;

public static class LegalityFeedback
{
    public static string[] Reasons(LegalityAnalysis analysis) => analysis.Valid ? [] : Shorten(analysis.Report());

    public static string[] Shorten(string text)
    {
        var lines = text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries)
            .Select(s => Regex.Replace(s.Trim(), @"\s+", " ")).Where(s => s.Length > 0).ToArray();
        var invalid = lines.Where(s => Regex.IsMatch(s, @"^(Invalid|Fishy|无效|非法|不合法|错误|可疑)", RegexOptions.IgnoreCase)).ToArray();
        return (invalid.Length > 0 ? invalid : lines.Where(s => !s.StartsWith("Valid:", StringComparison.OrdinalIgnoreCase)))
            .Distinct().Take(3).Select(s => s.Length > 180 ? s[..180] + "…" : s).ToArray();
    }
}

public sealed class LegalityFailureException(string context, LegalityAnalysis analysis)
    : InvalidOperationException(context + "\n" + analysis.Report())
{
    public string[] Reasons { get; } = LegalityFeedback.Reasons(analysis);
    public string LegalityReport { get; } = analysis.Report();
}
