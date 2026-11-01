using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using RecipesList.Core.Catalog;
using RecipesList.Core.Common;
using RecipesList.Core.Recipes;

namespace RecipesList.Core.WebImport;

/// <summary>What a page's schema.org <c>Recipe</c> says, cleaned and capped to the limits of a recipe write.</summary>
public sealed record ScrapedRecipe(
    string Title,
    string? Description,
    string? ImageUrl,
    int? PrepMinutes,
    int? CookMinutes,
    int? Servings,
    IReadOnlyList<string> Tags,
    IReadOnlyList<string> IngredientLines,
    IReadOnlyList<string> InstructionSteps);

/// <summary>
/// Reads the schema.org <c>Recipe</c> from the <c>application/ld+json</c> blocks of a page (PROJECT §4.8). Pure and
/// tolerant: a malformed block is skipped, an over-long field is cut and an over-long list capped, so that what comes
/// out is always within the limits of <see cref="RecipeInputValidator"/>.
/// </summary>
public static partial class JsonLdRecipeReader
{
    private const int MaxBlocks = 100;
    private const int MaxTags = 20;
    private const int MaxTagName = 60;
    private const int MaxDurationText = 40;
    private const int MinutesPerHour = 60;
    private const int MinutesPerDay = 24 * 60;
    private const int SecondsPerMinute = 60;

    private static readonly string[] ImageUrlProperties = ["url", "contentUrl"];

    private static readonly JsonDocumentOptions ParseOptions = new()
    {
        AllowTrailingCommas = true,
        CommentHandling = JsonCommentHandling.Skip,
        MaxDepth = 64,
    };

    /// <summary>The first usable recipe of the page, or null. A recipe needs a name and some ingredients or instructions.</summary>
    public static ScrapedRecipe? Read(string html)
    {
        ArgumentNullException.ThrowIfNull(html);
        foreach (var block in LdJsonBlocks(html).Take(MaxBlocks))
        {
            var recipe = ReadBlock(block);
            if (recipe is not null)
            {
                return recipe;
            }
        }

        return null;
    }

    /// <summary>Whole minutes of an ISO 8601 duration such as <c>PT1H30M</c>, rounded up. Null when it is not one, is zero, or is over the limit.</summary>
    public static int? ParseDuration(string? text)
    {
        var trimmed = text?.Trim();
        if (string.IsNullOrEmpty(trimmed) || trimmed.Length > MaxDurationText)
        {
            return null;
        }

        var match = DurationPattern().Match(trimmed);
        if (!match.Success
            || !(match.Groups["d"].Success || match.Groups["h"].Success || match.Groups["m"].Success || match.Groups["s"].Success))
        {
            return null;
        }

        var minutes = (Part(match, "d") * MinutesPerDay) + (Part(match, "h") * MinutesPerHour) + Part(match, "m") + (Part(match, "s") / SecondsPerMinute);
        var whole = Math.Ceiling(minutes);

        // PT0M means "not stated" on the pages that print it; as a real 0 it would make the recipe "szybkie" (D-09).
        return whole is > 0 and <= RecipeInputValidator.MaxMinutes ? (int)whole : null;
    }

    private static decimal Part(Match match, string group) =>
        match.Groups[group].Success ? decimal.Parse(match.Groups[group].Value, CultureInfo.InvariantCulture) : 0m;

    // A linear scan rather than a regular expression: the input is an untrusted page of up to 5 MB.
    private static IEnumerable<string> LdJsonBlocks(string html)
    {
        var position = 0;
        while (true)
        {
            var start = html.IndexOf("<script", position, StringComparison.OrdinalIgnoreCase);
            if (start < 0)
            {
                yield break;
            }

            var tagEnd = html.IndexOf('>', start);
            if (tagEnd < 0)
            {
                yield break;
            }

            var end = html.IndexOf("</script", tagEnd, StringComparison.OrdinalIgnoreCase);
            if (end < 0)
            {
                yield break;
            }

            if (html.AsSpan(start, tagEnd - start).Contains("ld+json", StringComparison.OrdinalIgnoreCase))
            {
                yield return html[(tagEnd + 1)..end];
            }

            position = end + 1;
        }
    }

    private static ScrapedRecipe? ReadBlock(string block)
    {
        var json = block.Replace("<![CDATA[", "", StringComparison.Ordinal).Replace("]]>", "", StringComparison.Ordinal).Trim();
        try
        {
            using var document = JsonDocument.Parse(json, ParseOptions);
            return FindRecipes(document.RootElement).Select(Map).FirstOrDefault(r => r is not null);
        }
        catch (JsonException)
        {
            return null;
        }
        catch (InvalidOperationException)
        {
            // A lone surrogate in a string.
            return null;
        }
    }

    // Top-level arrays, @graph and mainEntity; not every property, so "related recipes" are not picked up.
    private static IEnumerable<JsonElement> FindRecipes(JsonElement element)
    {
        if (element.ValueKind == JsonValueKind.Array)
        {
            foreach (var found in element.EnumerateArray().SelectMany(FindRecipes))
            {
                yield return found;
            }
        }
        else if (element.ValueKind == JsonValueKind.Object)
        {
            if (IsRecipe(element))
            {
                yield return element;
            }

            foreach (var name in new[] { "@graph", "mainEntity", "mainEntityOfPage" })
            {
                if (element.TryGetProperty(name, out var nested))
                {
                    foreach (var found in FindRecipes(nested))
                    {
                        yield return found;
                    }
                }
            }
        }
    }

    private static bool IsRecipe(JsonElement element)
    {
        if (!element.TryGetProperty("@type", out var type))
        {
            return false;
        }

        return type.ValueKind switch
        {
            JsonValueKind.String => IsRecipeType(type.GetString()),
            JsonValueKind.Array => type.EnumerateArray().Any(t => t.ValueKind == JsonValueKind.String && IsRecipeType(t.GetString())),
            _ => false,
        };
    }

    // "Recipe", "schema:Recipe", "https://schema.org/Recipe".
    private static bool IsRecipeType(string? type)
    {
        if (type is null)
        {
            return false;
        }

        var name = type[(type.LastIndexOfAny(['/', ':', '#']) + 1)..];
        return name.Equals("Recipe", StringComparison.OrdinalIgnoreCase);
    }

    private static ScrapedRecipe? Map(JsonElement recipe)
    {
        var title = HtmlText.Truncate(Text(recipe, "name"), RecipeInputValidator.MaxTitle);
        var ingredients = Ingredients(recipe);
        var steps = Steps(recipe);
        if (title.Length == 0 || (ingredients.Count == 0 && steps.Count == 0))
        {
            return null;
        }

        var description = HtmlText.Truncate(Text(recipe, "description"), RecipeInputValidator.MaxDescription);
        return new ScrapedRecipe(
            title,
            description.Length > 0 ? description : null,
            ImageUrl(recipe),
            ParseDuration(Raw(recipe, "prepTime")),
            ParseDuration(Raw(recipe, "cookTime")),
            Servings(recipe),
            Tags(recipe),
            ingredients,
            steps);
    }

    private static string? Raw(JsonElement parent, string name) =>
        parent.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static string Text(JsonElement parent, string name, bool keepBreaks = false) =>
        parent.TryGetProperty(name, out var value) ? Flatten(value, keepBreaks) : "";

    // A string, a number, or the first useful item of an array or text-like object.
    private static string Flatten(JsonElement value, bool keepBreaks) => value.ValueKind switch
    {
        JsonValueKind.String => HtmlText.Clean(value.GetString(), keepBreaks),
        JsonValueKind.Array => value.EnumerateArray().Select(v => Flatten(v, keepBreaks)).FirstOrDefault(s => s.Length > 0) ?? "",
        JsonValueKind.Object => FirstOf(value, keepBreaks, "text", "@value", "name"),
        _ => "",
    };

    private static string FirstOf(JsonElement value, bool keepBreaks, params string[] names) =>
        names.Select(n => Text(value, n, keepBreaks)).FirstOrDefault(s => s.Length > 0) ?? "";

    private static List<string> Ingredients(JsonElement recipe)
    {
        var lines = new List<string>();
        foreach (var name in new[] { "recipeIngredient", "ingredients" })
        {
            if (lines.Count == 0 && recipe.TryGetProperty(name, out var value))
            {
                AddLines(value, lines);
            }
        }

        return lines;
    }

    private static void AddLines(JsonElement value, List<string> lines)
    {
        if (value.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in value.EnumerateArray())
            {
                AddLines(item, lines);
            }
        }
        else if (lines.Count < RecipeInputValidator.MaxIngredients)
        {
            var text = Flatten(value, keepBreaks: true);
            lines.AddRange(text.Split('\n', StringSplitOptions.RemoveEmptyEntries).Take(RecipeInputValidator.MaxIngredients - lines.Count));
        }
    }

    private static List<string> Steps(JsonElement recipe)
    {
        var steps = new List<string>();
        if (recipe.TryGetProperty("recipeInstructions", out var value))
        {
            AddSteps(value, steps);
        }

        return steps;
    }

    // Plain text (one step per line), HowToStep, HowToSection (flattened) and arrays of any of them.
    private static void AddSteps(JsonElement value, List<string> steps)
    {
        switch (value.ValueKind)
        {
            case JsonValueKind.Array:
                foreach (var item in value.EnumerateArray())
                {
                    AddSteps(item, steps);
                }

                break;
            case JsonValueKind.Object when value.TryGetProperty("itemListElement", out var items):
                AddSteps(items, steps);
                break;
            case JsonValueKind.Object:
                AddStepText(FirstOf(value, keepBreaks: true, "text", "name"), steps);
                break;
            case JsonValueKind.String:
                foreach (var line in HtmlText.Clean(value.GetString(), keepBreaks: true).Split('\n', StringSplitOptions.RemoveEmptyEntries))
                {
                    AddStepText(line, steps);
                }

                break;
            default:
                break;
        }
    }

    private static void AddStepText(string text, List<string> steps)
    {
        if (text.Length > 0 && steps.Count < RecipeInputValidator.MaxSteps)
        {
            steps.Add(HtmlText.Truncate(text, RecipeInputValidator.MaxText));
        }
    }

    // A string, an array (first one that works) or an object with url / contentUrl.
    private static string? ImageUrl(JsonElement recipe) =>
        recipe.TryGetProperty("image", out var image) ? ImageUrlOf(image) : null;

    private static string? ImageUrlOf(JsonElement image) => image.ValueKind switch
    {
        JsonValueKind.String => image.GetString()?.Trim() is { Length: > 0 } url ? url : null,
        JsonValueKind.Array => image.EnumerateArray().Select(ImageUrlOf).FirstOrDefault(u => u is not null),
        JsonValueKind.Object => ImageUrlProperties
            .Select(n => image.TryGetProperty(n, out var inner) ? ImageUrlOf(inner) : null)
            .FirstOrDefault(u => u is not null),
        _ => null,
    };

    private static int? Servings(JsonElement recipe) =>
        recipe.TryGetProperty("recipeYield", out var value) ? ServingsOf(value) : null;

    // A number, or the first number in a text ("4 porcje", "4-6"); outside 1–100 counts as not stated.
    private static int? ServingsOf(JsonElement value)
    {
        switch (value.ValueKind)
        {
            case JsonValueKind.Number:
                return value.TryGetDecimal(out var number) ? InRange(Math.Round(number)) : null;
            case JsonValueKind.String:
                var match = FirstInteger().Match(value.GetString() ?? "");
                return match.Success && decimal.TryParse(match.Value, CultureInfo.InvariantCulture, out var parsed) ? InRange(parsed) : null;
            case JsonValueKind.Array:
                return value.EnumerateArray().Select(ServingsOf).FirstOrDefault(s => s is not null);
            default:
                return null;
        }
    }

    private static int? InRange(decimal value) =>
        value is >= RecipeInputValidator.MinServings and <= RecipeInputValidator.MaxServings ? (int)value : null;

    private static List<string> Tags(JsonElement recipe)
    {
        var tags = new List<string>();
        if (recipe.TryGetProperty("keywords", out var keywords))
        {
            var seen = new HashSet<string>(StringComparer.Ordinal) { NameNormalizer.Normalize(Tag.QuickTagName) };
            AddTags(keywords, tags, seen);
        }

        return tags;
    }

    // Keywords as a comma-separated string or an array. "szybkie" is computed, never imported (PROJECT §4.3).
    private static void AddTags(JsonElement value, List<string> tags, HashSet<string> seen)
    {
        if (value.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in value.EnumerateArray())
            {
                AddTags(item, tags, seen);
            }
        }
        else if (value.ValueKind == JsonValueKind.String)
        {
            foreach (var part in HtmlText.Clean(value.GetString()).Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                if (tags.Count < MaxTags && part.Length <= MaxTagName && seen.Add(NameNormalizer.Normalize(part)))
                {
                    tags.Add(part);
                }
            }
        }
    }

    [GeneratedRegex(@"^P(?:(?<d>\d{1,6})D)?(?:T(?:(?<h>\d{1,6}(?:\.\d{1,6})?)H)?(?:(?<m>\d{1,6}(?:\.\d{1,6})?)M)?(?:(?<s>\d{1,6}(?:\.\d{1,6})?)S)?)?$", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex DurationPattern();

    [GeneratedRegex(@"\d{1,6}", RegexOptions.CultureInvariant)]
    private static partial Regex FirstInteger();
}
