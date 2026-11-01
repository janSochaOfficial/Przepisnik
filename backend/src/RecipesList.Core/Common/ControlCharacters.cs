using System.Text.Json;

namespace RecipesList.Core.Common;

/// <summary>
/// The one definition of a refused control character (PROJECT D-51): U+0000–U+001F and U+007F. PostgreSQL cannot store
/// U+0000 in text, and the others have no place in names or search terms. In JSON text, tab, LF and CR are allowed.
/// </summary>
public static class ControlCharacters
{
    /// <summary>Whether <paramref name="c"/> is U+0000–U+001F or U+007F.</summary>
    public static bool IsControl(char c) => c < ' ' || c == '\u007F';

    /// <summary>Whether <paramref name="text"/> has any control character (a query-string or route value).</summary>
    public static bool Contains(ReadOnlySpan<char> text)
    {
        foreach (var c in text)
        {
            if (IsControl(c))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Whether a JSON document has a property name or a string value with a control character once escapes are decoded
    /// (<c>"a\u0000b"</c> does). Tab, LF and CR are allowed. Malformed JSON gives false: the normal binding reports it.
    /// </summary>
    public static bool ContainsInJson(ReadOnlySpan<byte> json)
    {
        var reader = new Utf8JsonReader(json, new JsonReaderOptions { MaxDepth = 256 });
        try
        {
            while (reader.Read())
            {
                if (reader.TokenType is JsonTokenType.String or JsonTokenType.PropertyName && HasForbidden(ref reader))
                {
                    return true;
                }
            }
        }
        catch (JsonException)
        {
            return false;
        }

        return false;
    }

    private static bool HasForbidden(ref Utf8JsonReader reader)
    {
        if (!reader.ValueIsEscaped)
        {
            // Raw bytes: the reader already rejects U+0000–U+001F inside a string, so only DEL can be here.
            return reader.ValueSpan.IndexOf((byte)0x7F) >= 0;
        }

        return reader.GetString() is { } text && HasForbiddenChars(text);
    }

    private static bool HasForbiddenChars(string text)
    {
        foreach (var c in text)
        {
            if (IsControl(c) && c is not ('\t' or '\n' or '\r'))
            {
                return true;
            }
        }

        return false;
    }
}
