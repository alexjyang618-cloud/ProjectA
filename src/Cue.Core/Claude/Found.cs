using System.Text;
using System.Text.RegularExpressions;

namespace Cue.Core.Claude;

/// <summary>The web search lane: what the searching process is told, and its find made short.</summary>
internal static partial class Found
{
    /// <summary>It only has to turn the request into good search words, so this is all it is told.</summary>
    public const string Prompt = "You look things up on the web. Call WebSearch once, at once, with good search words, writing nothing before it. Then write what was found, in at most 80 words of plain text.";

    private const int MostPages = 6;

    /// <summary>The findings first, then the pages with their addresses. What Claude Code adds for its own use goes.</summary>
    public static string Tidy(string raw)
    {
        var text = Reminder().Replace(Heading().Replace(raw, ""), "");
        var pages = new StringBuilder();
        text = Links().Replace(text, m =>
        {
            foreach (Match page in Page().Matches(m.Value).Take(MostPages)) pages.Append("\n- ").Append(Plain(page.Groups[1].Value)).Append(": ").Append(Plain(page.Groups[2].Value));
            return "";
        });
        text = Blank().Replace(text.Trim(), "\n");
        if (pages.Length > 0) text += "\nPages:" + pages;
        return text.Trim();
    }

    private static string Plain(string json) => json.Replace("\\\"", "'", StringComparison.Ordinal).Replace("\\/", "/", StringComparison.Ordinal);

    [GeneratedRegex(@"^\s*Web search results for query:.*$", RegexOptions.Multiline)] private static partial Regex Heading();
    [GeneratedRegex(@"\s*REMINDER: You MUST include the sources.*", RegexOptions.Singleline)] private static partial Regex Reminder();
    [GeneratedRegex(@"^Links: \[.*\]\s*$", RegexOptions.Multiline)] private static partial Regex Links();
    [GeneratedRegex(@"\{""title"":""((?:[^""\\]|\\.)*)"",""url"":""((?:[^""\\]|\\.)*)""")] private static partial Regex Page();
    [GeneratedRegex(@"\n\s*\n+")] private static partial Regex Blank();
}
