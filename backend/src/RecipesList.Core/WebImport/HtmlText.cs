using System.Net;
using System.Text;

namespace RecipesList.Core.WebImport;

/// <summary>Turns text from a page's JSON-LD (which may hold entities and tags) into plain text.</summary>
public static class HtmlText
{
    private static readonly string[] BreakingTags = ["br", "p", "/p", "li", "/li", "div", "/div", "ul", "/ul", "ol", "/ol"];

    /// <summary>
    /// Decodes entities, strips tags and control characters, and collapses whitespace. With <paramref name="keepBreaks"/>
    /// line breaks (including those of <c>&lt;br&gt;</c> and block tags) survive; otherwise the result is one line.
    /// </summary>
    public static string Clean(string? text, bool keepBreaks = false)
    {
        if (string.IsNullOrEmpty(text))
        {
            return "";
        }

        // Twice: pages do double-encode (&amp;lt;b&amp;gt;), and a decoded "<b>" is then stripped like any other tag.
        var stripped = StripTags(WebUtility.HtmlDecode(text));
        var decoded = StripTags(WebUtility.HtmlDecode(stripped));

        var lines = decoded.Split('\n')
            .Select(CollapseLine)
            .Where(line => line.Length > 0);
        return string.Join(keepBreaks ? '\n' : ' ', lines);
    }

    /// <summary>Cuts text to at most <paramref name="max"/> characters without splitting a surrogate pair.</summary>
    public static string Truncate(string text, int max)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (text.Length <= max)
        {
            return text;
        }

        var end = char.IsHighSurrogate(text[max - 1]) ? max - 1 : max;
        return text[..end].TrimEnd();
    }

    private static string StripTags(string text)
    {
        var builder = new StringBuilder(text.Length);
        var position = 0;
        while (position < text.Length)
        {
            var c = text[position];
            if (c == '<' && position + 1 < text.Length && StartsTag(text[position + 1]))
            {
                var close = text.IndexOf('>', position + 1);
                if (close < 0)
                {
                    // Not a tag after all ("a <b" at the very end): keep it as text.
                    builder.Append(text, position, text.Length - position);
                    break;
                }

                if (IsBreakingTag(text.AsSpan(position + 1, close - position - 1)))
                {
                    builder.Append('\n');
                }

                position = close + 1;
                continue;
            }

            builder.Append(c);
            position++;
        }

        return builder.ToString();
    }

    private static bool StartsTag(char c) => char.IsAsciiLetter(c) || c is '/' or '!' or '?';

    private static bool IsBreakingTag(ReadOnlySpan<char> tag)
    {
        var end = tag.IndexOfAny(' ', '/', '>');
        var name = tag.StartsWith("/") ? tag : end > 0 ? tag[..end] : tag;
        foreach (var candidate in BreakingTags)
        {
            if (name.Equals(candidate, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    // Single spaces only; no control characters (PostgreSQL refuses NUL, and the rest has no place in a recipe).
    private static string CollapseLine(string line)
    {
        var builder = new StringBuilder(line.Length);
        var pendingSpace = false;
        foreach (var c in line)
        {
            if (char.IsWhiteSpace(c) || char.IsControl(c) || c == '​')
            {
                pendingSpace = builder.Length > 0;
                continue;
            }

            if (pendingSpace)
            {
                builder.Append(' ');
                pendingSpace = false;
            }

            builder.Append(c);
        }

        return builder.ToString();
    }
}
