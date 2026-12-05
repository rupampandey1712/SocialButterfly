using System.Text.RegularExpressions;

namespace SocialMediaWeb.Services.Agents;

public sealed record CaptionCheck(string Text, IReadOnlyList<string> Warnings);

/// <summary>
/// Deterministic checks on the Editor's final caption. No model call: it cleans harmless wrapping,
/// rejects drafts that leak workflow internals or invent links and contact details, and warns about
/// soft issues the member can fix while reviewing.
/// </summary>
public static partial class CaptionGuard
{
    public const int MaxHashtags = 3;
    private const string Stage = "Verifier";

    public static CaptionCheck Check(string caption, params string?[] sources)
    {
        var text = Clean(caption);
        if (text.Length == 0)
            throw Rejected("The draft came back empty. Please try again.", "empty after cleanup");

        if (StageLabel().IsMatch(text) || text.Contains("\"Request\"", StringComparison.Ordinal)
            || text.Contains("\"Steps\"", StringComparison.Ordinal) || text.Contains("sourceText", StringComparison.OrdinalIgnoreCase))
            throw Rejected("The draft included assistant notes instead of a finished caption. Please try again.", "workflow internals leaked");

        var known = string.Join('\n', sources.Where(s => !string.IsNullOrWhiteSpace(s))).ToLowerInvariant();
        var knownDigits = Digits(known);

        if (Emails().Matches(text).Any(m => !known.Contains(m.Value.ToLowerInvariant(), StringComparison.Ordinal)))
            throw Rejected("The draft included an email address that wasn't in your brief, so it was discarded. Please try again.", "invented email");
        // Emails are checked above; their domains are not links.
        if (Links().Matches(Emails().Replace(text, " ")).Select(m => Normalize(m.Value)).Any(link => !known.Contains(link, StringComparison.Ordinal)))
            throw Rejected("The draft included a link that wasn't in your brief, so it was discarded. Please try again.", "invented link");
        if (Phones().Matches(text).Select(m => Digits(m.Value)).Any(d => d.Length is >= 10 and <= 15 && !knownDigits.Contains(d, StringComparison.Ordinal)))
            throw Rejected("The draft included a phone number that wasn't in your brief, so it was discarded. Please try again.", "invented phone number");

        var warnings = new List<string>();
        var hashtags = Hashtags().Matches(text).Count;
        if (hashtags > MaxHashtags)
            warnings.Add($"This draft has {hashtags} hashtags. We suggest keeping it to {MaxHashtags} or fewer.");
        return new CaptionCheck(text, warnings);
    }

    /// <summary>Removes a leading "Caption:" style label and quotes wrapped around the whole caption.</summary>
    private static string Clean(string caption)
    {
        var text = LeadingLabel().Replace(caption.Trim(), "", 1).Trim();
        foreach (var (open, close) in new[] { ('"', '"'), ('“', '”'), ('\'', '\'') })
        {
            if (text.Length >= 2 && text[0] == open && text[^1] == close && text.IndexOf(close, 1) == text.Length - 1)
            {
                text = text[1..^1].Trim();
                break;
            }
        }
        return text;
    }

    private static string Normalize(string link)
    {
        var value = link.TrimEnd('.', ',', ';', ':', '!', '?', ')', ']', '\'', '"').ToLowerInvariant();
        var scheme = value.IndexOf("://", StringComparison.Ordinal);
        return scheme >= 0 ? value[(scheme + 3)..] : value;
    }

    private static string Digits(string value) => new(value.Where(char.IsAsciiDigit).ToArray());

    private static GenAiContentRejectedException Rejected(string message, string reason) => new(Stage, message, reason);

    [GeneratedRegex(@"^\s*(?:\*\*)?(?:final\s+)?(?:caption|post|draft)(?:\*\*)?\s*:(?:\*\*)?\s*", RegexOptions.IgnoreCase)]
    private static partial Regex LeadingLabel();

    [GeneratedRegex(@"^\s*(?:[#*>\-\s]*)(?:Planner|Writer|Reviewer|Editor|Corrections?|Content plan)(?:'s)?\s*(?:\*\*)?\s*:", RegexOptions.IgnoreCase | RegexOptions.Multiline)]
    private static partial Regex StageLabel();

    [GeneratedRegex(@"(?:https?://|www\.)[^\s<>""]+|\b[a-z0-9][a-z0-9-]*(?:\.[a-z0-9-]+)*\.(?:com|org|net|io|in|co|app|dev|ly|me|info|biz|gg|xyz)\b(?:/[^\s<>""]*)?", RegexOptions.IgnoreCase)]
    private static partial Regex Links();

    [GeneratedRegex(@"[A-Z0-9._%+-]+@[A-Z0-9.-]+\.[A-Z]{2,}", RegexOptions.IgnoreCase)]
    private static partial Regex Emails();

    [GeneratedRegex(@"\+?\d[\d\s().-]{8,}\d")]
    private static partial Regex Phones();

    [GeneratedRegex(@"(?<![\w#])#[\p{L}\p{N}_]+")]
    private static partial Regex Hashtags();
}
