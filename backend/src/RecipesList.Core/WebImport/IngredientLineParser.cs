using System.Globalization;
using System.Text.RegularExpressions;
using RecipesList.Core.Common;
using RecipesList.Core.Quantities;
using RecipesList.Core.Recipes;

namespace RecipesList.Core.WebImport;

/// <summary>
/// One parsed ingredient line. <see cref="Value"/> without <see cref="Unit"/> is a bare count ("2 jajka"), which only
/// means pieces once a product is matched. <see cref="Name"/> is the text a product is looked up by, still inflected.
/// </summary>
public sealed record ParsedIngredient(string RawText, string? Name, decimal? Value, Unit? Unit, string? Note);

/// <summary>
/// Parses a Polish ingredient line into an amount, a unit, a name and a note (PROJECT §4.8, §5.5). Cautious by design:
/// a range, a zero, an unknown unit or "do smaku" gives no quantity, and the amount stays visible through
/// <see cref="ParsedIngredient.RawText"/>.
/// </summary>
public static partial class IngredientLineParser
{
    public const int MaxRawText = 300;
    public const int MaxName = 120;

    private const int FractionDecimals = 4;
    private const decimal MaxValue = 100_000m;
    private const decimal GramsPerDag = 10m;

    private static readonly Dictionary<string, (Unit Unit, decimal Factor)> Units = BuildUnits();

    private static readonly Dictionary<char, string> VulgarFractions = new()
    {
        ['¼'] = "1/4",
        ['½'] = "1/2",
        ['¾'] = "3/4",
        ['⅓'] = "1/3",
        ['⅔'] = "2/3",
        ['⅕'] = "1/5",
        ['⅖'] = "2/5",
        ['⅗'] = "3/5",
        ['⅘'] = "4/5",
        ['⅙'] = "1/6",
        ['⅚'] = "5/6",
        ['⅛'] = "1/8",
        ['⅜'] = "3/8",
        ['⅝'] = "5/8",
        ['⅞'] = "7/8",
    };

    // After a unit: "1 łyżka stołowa oliwy" means the same as "1 łyżka oliwy". In normalized form.
    private static readonly HashSet<string> UnitQualifiers = new(StringComparer.Ordinal) { "stolowa", "stolowe", "stolowej", "stolowych" };

    /// <summary>Parses one line of text.</summary>
    public static ParsedIngredient Parse(string line)
    {
        var raw = HtmlText.Truncate(HtmlText.Clean(line), MaxRawText);
        var toTaste = ToTastePattern().IsMatch(raw);
        var work = ToTastePattern().Replace(raw, " ");

        var notes = new List<string>();
        work = ParenthesesPattern().Replace(work, match =>
        {
            notes.Add(match.Groups[1].Value.Trim());
            return " ";
        });

        work = ExpandFractions(work);
        work = ApproximatelyPattern().Replace(work, "");

        var (value, afterNumber) = ReadNumber(work);
        var (unit, afterUnit, factor) = ReadUnit(afterNumber, hasNumber: value is not null);

        var comma = afterUnit.IndexOf(',', StringComparison.Ordinal);
        var name = comma >= 0 ? afterUnit[..comma] : afterUnit;
        if (comma >= 0)
        {
            notes.Insert(0, afterUnit[(comma + 1)..].Trim());
        }

        var cleanName = CleanName(name);
        var note = string.Join(", ", notes.Where(n => n.Length > 0));
        var amount = toTaste || value is null ? null : Scale(value.Value, factor);
        return new ParsedIngredient(
            raw,
            cleanName.Length > 0 ? HtmlText.Truncate(cleanName, MaxName) : null,
            amount,
            amount is null ? null : unit,
            note.Length > 0 ? HtmlText.Truncate(note, RecipeInputValidator.MaxNote) : null);
    }

    private static decimal? Scale(decimal value, decimal factor)
    {
        var scaled = Math.Round(value * factor, FractionDecimals, MidpointRounding.AwayFromZero);
        return scaled is > 0 and <= MaxValue ? scaled : null;
    }

    private static string ExpandFractions(string text)
    {
        foreach (var (symbol, fraction) in VulgarFractions)
        {
            text = text.Replace(symbol.ToString(), $" {fraction} ", StringComparison.Ordinal);
        }

        return text.Trim();
    }

    // The value and the text after it. A range ("2-3") or a broken fraction ("1/0") is consumed but gives no value.
    private static (decimal? Value, string Remainder) ReadNumber(string text)
    {
        var match = NumberPattern().Match(text);
        if (!match.Success)
        {
            return (null, text);
        }

        var rest = text[match.Length..];
        var range = RangePattern().Match(rest);
        if (range.Success)
        {
            return (null, rest[range.Length..]);
        }

        return (NumberValue(match), rest);
    }

    private static decimal? NumberValue(Match match)
    {
        if (match.Groups["dec"].Success)
        {
            return decimal.TryParse(match.Groups["dec"].Value.Replace(',', '.'), NumberStyles.Number, CultureInfo.InvariantCulture, out var plain) ? plain : null;
        }

        if (!decimal.TryParse(match.Groups["num"].Value, CultureInfo.InvariantCulture, out var numerator)
            || !decimal.TryParse(match.Groups["den"].Value, CultureInfo.InvariantCulture, out var denominator)
            || denominator == 0)
        {
            return null;
        }

        var whole = match.Groups["whole"].Success && decimal.TryParse(match.Groups["whole"].Value, CultureInfo.InvariantCulture, out var w) ? w : 0m;
        return whole + (numerator / denominator);
    }

    // A known unit in any form. Without a number only a spelled-out one counts ("szczypta soli"), and it gives no quantity.
    private static (Unit? Unit, string Remainder, decimal Factor) ReadUnit(string text, bool hasNumber)
    {
        var match = UnitTokenPattern().Match(text);
        if (!match.Success)
        {
            return (null, text, 1m);
        }

        var token = NameNormalizer.Normalize(match.Groups["token"].Value);
        if (!Units.TryGetValue(token, out var unit))
        {
            return (null, text, 1m);
        }

        var rest = text[match.Length..];
        if (!hasNumber && (token.Length <= 3 || rest.Trim().Length == 0))
        {
            return (null, text, 1m);
        }

        var qualifier = UnitTokenPattern().Match(rest);
        if (qualifier.Success && UnitQualifiers.Contains(NameNormalizer.Normalize(qualifier.Groups["token"].Value)))
        {
            rest = rest[qualifier.Length..];
        }

        return (unit.Unit, rest, unit.Factor);
    }

    // Without its surrounding punctuation; text with no letter at all is not a name.
    private static string CleanName(string name)
    {
        var cleaned = name.Trim(':', ';', '.', '-', '–', '—', '*', '•', ' ');
        return cleaned.Any(char.IsLetter) ? cleaned : "";
    }

    // The plural forms of PROJECT §5.5 and the other cases recipes use, in normalized form (no diacritics).
    private static Dictionary<string, (Unit, decimal)> BuildUnits()
    {
        var units = new Dictionary<string, (Unit, decimal)>(StringComparer.Ordinal);
        void Add(Unit unit, decimal factor, params string[] forms)
        {
            foreach (var form in forms)
            {
                units[form] = (unit, factor);
            }
        }

        Add(Unit.Glass, 1m, "szklanka", "szklanki", "szklanek", "szklanke", "szklance", "szkl");
        Add(Unit.Tbsp, 1m, "lyzka", "lyzki", "lyzek", "lyzke", "lyzce", "lyz");
        Add(Unit.Tsp, 1m, "lyzeczka", "lyzeczki", "lyzeczek", "lyzeczke", "lyzeczce");
        Add(Unit.Drop, 1m, "kropla", "krople", "kropli");
        Add(Unit.Pinch, 1m, "szczypta", "szczypty", "szczypt", "szczypte", "szczypcie");
        Add(Unit.G, 1m, "g", "gr", "gram", "gramy", "gramow", "grama");
        Add(Unit.G, GramsPerDag, "dag", "dkg", "deka", "dekagram", "dekagramy", "dekagramow", "dekagrama");
        Add(Unit.Kg, 1m, "kg", "kilogram", "kilogramy", "kilogramow", "kilograma");
        Add(Unit.Ml, 1m, "ml", "mililitr", "mililitry", "mililitrow", "mililitra");
        Add(Unit.L, 1m, "l", "litr", "litry", "litrow", "litra");
        Add(Unit.Piece, 1m, "szt", "sztuka", "sztuki", "sztuk", "sztuke");
        return units;
    }

    [GeneratedRegex(@"\bdo\s+smaku\b", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex ToTastePattern();

    [GeneratedRegex(@"\(([^()]*)\)", RegexOptions.CultureInvariant)]
    private static partial Regex ParenthesesPattern();

    // "ok. 200 g", "około 2"; the amount is still the best thing the page says.
    [GeneratedRegex(@"^\s*(?:ok\.|oko[lł]o|ca\.?)\s+", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex ApproximatelyPattern();

    [GeneratedRegex(@"^\s*(?:(?<whole>\d{1,6})\s+(?<num>\d{1,6})\s*/\s*(?<den>\d{1,6})|(?<num>\d{1,6})\s*/\s*(?<den>\d{1,6})|(?<dec>\d{1,6}(?:[.,]\d{1,6})?))", RegexOptions.CultureInvariant)]
    private static partial Regex NumberPattern();

    [GeneratedRegex(@"^\s*[-–—]\s*[\d.,/ ]*\d", RegexOptions.CultureInvariant)]
    private static partial Regex RangePattern();

    [GeneratedRegex(@"^\s*(?<token>\p{L}+)(?:\.|(?=[\s,;:)]|$))", RegexOptions.CultureInvariant)]
    private static partial Regex UnitTokenPattern();
}
