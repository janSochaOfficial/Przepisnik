using System.Text;
using RecipesList.Core.Common;

namespace RecipesList.Core.WebImport;

/// <summary>A catalog product as the matcher sees it.</summary>
public sealed record CatalogName(Guid Id, string Name, string NormalizedName);

/// <summary>
/// Matches an ingredient name from a web page to a catalog product (PROJECT §4.8): an exact normalized match, otherwise
/// a cautious fuzzy match for inflected forms ("mąki pszennej" → "mąka pszenna"). A wrong confident match is worse than
/// none, so plain trigram similarity is not enough ("maki" is closer to "mak" than to "mąka"). A fuzzy candidate needs:
/// the same number of words; for each word a shared stem followed only by ordinary Polish endings, with ą/ę kept apart
/// from a/e; a trigram similarity of at least <see cref="MinSimilarity"/>; and a clear lead over the runner-up.
/// </summary>
public static class ProductMatcher
{
    /// <summary>The lowest trigram similarity (computed like PostgreSQL's <c>similarity()</c>) of a fuzzy match.</summary>
    public const double MinSimilarity = 0.4;

    /// <summary>How far the best fuzzy candidate must be ahead of the next one.</summary>
    public const double MinLead = 0.05;

    private const int MinStem = 3;
    private const int MinStemWhenOneIsBare = 4;

    // Noun and adjective endings, in the folded form of StemKey ("ów" → "ow", "ą" and "ę" → "ą").
    private static readonly HashSet<string> Endings = new(StringComparer.Ordinal)
    {
        "", "a", "ą", "e", "i", "y", "o", "u", "ej", "ie", "ow", "om", "ami", "ach", "em", "ego", "emu", "ym", "ymi", "ych", "im", "imi", "ich",
    };

    /// <summary>The matching catalog entry, or null when nothing is a confident match.</summary>
    public static CatalogName? Match(string name, IReadOnlyCollection<CatalogName> catalog)
    {
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(catalog);

        var normalized = NameNormalizer.Normalize(name);
        if (normalized.Length == 0)
        {
            return null;
        }

        var exact = catalog.FirstOrDefault(c => c.NormalizedName == normalized);
        if (exact is not null)
        {
            return exact;
        }

        var words = Words(name);
        var trigrams = Trigrams(normalized);
        var ranked = catalog
            .Where(c => SameStems(words, Words(c.Name)))
            .Select(c => (Entry: c, Score: Similarity(trigrams, Trigrams(c.NormalizedName))))
            .Where(c => c.Score >= MinSimilarity)
            .OrderByDescending(c => c.Score)
            .Take(2)
            .ToList();

        return ranked switch
        {
            [var only] => only.Entry,
            [var best, var next] when best.Score - next.Score >= MinLead => best.Entry,
            _ => null,
        };
    }

    /// <summary>The share of trigrams two normalized names have in common, like PostgreSQL's <c>similarity()</c>.</summary>
    public static double Similarity(string a, string b)
    {
        ArgumentNullException.ThrowIfNull(a);
        ArgumentNullException.ThrowIfNull(b);
        return Similarity(Trigrams(a), Trigrams(b));
    }

    private static double Similarity(HashSet<string> a, HashSet<string> b)
    {
        if (a.Count == 0 || b.Count == 0)
        {
            return 0;
        }

        var shared = a.Count(b.Contains);
        return (double)shared / (a.Count + b.Count - shared);
    }

    private static HashSet<string> Trigrams(string normalized)
    {
        var result = new HashSet<string>(StringComparer.Ordinal);
        foreach (var word in normalized.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            var padded = "  " + word + " ";
            for (var i = 0; i + 3 <= padded.Length; i++)
            {
                result.Add(padded.Substring(i, 3));
            }
        }

        return result;
    }

    private static string[] Words(string name) =>
        [.. name.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Select(StemKey)];

    // Lower case, no diacritics, except that ą and ę stay apart from a and e: "mąki" must not meet "mak".
    private static string StemKey(string word)
    {
        var builder = new StringBuilder(word.Length);
        foreach (var c in word.ToLowerInvariant().Normalize(NormalizationForm.FormC))
        {
            builder.Append(c is 'ą' or 'ę' ? 'ą' : NameNormalizer.Normalize(c.ToString()));
        }

        return builder.ToString();
    }

    private static bool SameStems(string[] a, string[] b)
    {
        if (a.Length != b.Length)
        {
            return false;
        }

        for (var i = 0; i < a.Length; i++)
        {
            if (!SameStem(a[i], b[i]))
            {
                return false;
            }
        }

        return true;
    }

    private static bool SameStem(string a, string b)
    {
        if (a == b)
        {
            return true;
        }

        var shared = 0;
        while (shared < a.Length && shared < b.Length && a[shared] == b[shared])
        {
            shared++;
        }

        var tailA = a[shared..];
        var tailB = b[shared..];
        var needed = tailA.Length == 0 || tailB.Length == 0 ? MinStemWhenOneIsBare : MinStem;
        return shared >= needed && Endings.Contains(tailA) && Endings.Contains(tailB);
    }
}
