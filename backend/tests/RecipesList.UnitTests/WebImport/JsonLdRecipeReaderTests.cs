using RecipesList.Core.Recipes;
using RecipesList.Core.WebImport;

namespace RecipesList.UnitTests.WebImport;

// Every fixture here is written for these tests; no site's content is copied.
public sealed class JsonLdRecipeReaderTests
{
    private const string Minimal = """
        {"@type":"Recipe","name":"Zupa testowa","recipeIngredient":["1 l wody"],"recipeInstructions":"Ugotuj."}
        """;

    private static string Page(params string[] blocks) =>
        "<html><head><title>T</title><script>var a = 1;</script>"
        + string.Concat(blocks.Select(b => $"<script type=\"application/ld+json\">{b}</script>"))
        + "</head><body></body></html>";

    private static ScrapedRecipe Read(string json) => JsonLdRecipeReader.Read(Page(json)).ShouldNotBeNull();

    [Fact]
    public void Reads_a_plain_recipe_object()
    {
        var recipe = Read("""
            {
              "@context": "https://schema.org", "@type": "Recipe",
              "name": "Placki", "description": "Opis placków",
              "image": "https://example.com/a.jpg",
              "prepTime": "PT15M", "cookTime": "PT1H", "recipeYield": 4,
              "keywords": "obiad, wege",
              "recipeIngredient": ["2 jajka", "200 g mąki"],
              "recipeInstructions": [{"@type":"HowToStep","text":"Wymieszaj."},{"@type":"HowToStep","text":"Usmaż."}]
            }
            """);

        recipe.Title.ShouldBe("Placki");
        recipe.Description.ShouldBe("Opis placków");
        recipe.ImageUrl.ShouldBe("https://example.com/a.jpg");
        recipe.PrepMinutes.ShouldBe(15);
        recipe.CookMinutes.ShouldBe(60);
        recipe.Servings.ShouldBe(4);
        recipe.Tags.ShouldBe(["obiad", "wege"]);
        recipe.IngredientLines.ShouldBe(["2 jajka", "200 g mąki"]);
        recipe.InstructionSteps.ShouldBe(["Wymieszaj.", "Usmaż."]);
    }

    [Fact]
    public void Finds_a_recipe_in_a_top_level_array() =>
        Read($$"""[{"@type":"Article","name":"Nie to"},{{Minimal}}]""").Title.ShouldBe("Zupa testowa");

    [Fact]
    public void Finds_a_recipe_in_a_graph() =>
        Read($$"""{"@context":"https://schema.org","@graph":[{"@type":"WebSite","name":"Nie to"},{{Minimal}}]}""").Title.ShouldBe("Zupa testowa");

    [Fact]
    public void Finds_a_recipe_as_the_main_entity() =>
        Read($$"""{"@type":"WebPage","mainEntity":{{Minimal}}}""").Title.ShouldBe("Zupa testowa");

    [Theory]
    [InlineData("\"Recipe\"")]
    [InlineData("[\"Recipe\"]")]
    [InlineData("[\"NewsArticle\",\"Recipe\"]")]
    [InlineData("\"https://schema.org/Recipe\"")]
    [InlineData("\"schema:Recipe\"")]
    public void Accepts_the_type_as_a_string_or_an_array(string type) =>
        Read($$"""{"@type":{{type}},"name":"X","recipeIngredient":["sól"]}""").Title.ShouldBe("X");

    [Fact]
    public void Does_not_take_other_types_or_a_related_recipe()
    {
        JsonLdRecipeReader.Read(Page("""{"@type":"Article","name":"X","recipeIngredient":["sól"]}""")).ShouldBeNull();
        JsonLdRecipeReader.Read(Page($$"""{"@type":"Article","isRelatedTo":{{Minimal}}}""")).ShouldBeNull();
    }

    [Fact]
    public void Skips_malformed_blocks_and_uses_the_next()
    {
        var recipe = JsonLdRecipeReader.Read(Page("{ this is not json", """{"@type":"Recipe","name":"\ud800"}""", Minimal));
        recipe.ShouldNotBeNull().Title.ShouldBe("Zupa testowa");
    }

    [Fact]
    public void A_page_without_ld_json_has_no_recipe()
    {
        JsonLdRecipeReader.Read("<html><body><h1>Przepis</h1></body></html>").ShouldBeNull();
        JsonLdRecipeReader.Read("").ShouldBeNull();
        JsonLdRecipeReader.Read("<script type=\"application/ld+json\">{\"@type\":\"Recipe\"").ShouldBeNull();
    }

    [Fact]
    public void A_recipe_needs_a_name_and_some_content()
    {
        JsonLdRecipeReader.Read(Page("""{"@type":"Recipe","recipeIngredient":["sól"]}""")).ShouldBeNull();
        JsonLdRecipeReader.Read(Page("""{"@type":"Recipe","name":"X"}""")).ShouldBeNull();
    }

    [Fact]
    public void Reads_instructions_as_plain_text_one_step_per_line()
    {
        var recipe = Read("""{"@type":"Recipe","name":"X","recipeInstructions":"Krok 1.<br>Krok 2.\nKrok 3."}""");
        recipe.InstructionSteps.ShouldBe(["Krok 1.", "Krok 2.", "Krok 3."]);
    }

    [Fact]
    public void Flattens_how_to_sections()
    {
        var recipe = Read("""
            {"@type":"Recipe","name":"X","recipeInstructions":[
              {"@type":"HowToSection","name":"Ciasto","itemListElement":[{"@type":"HowToStep","text":"A"},{"@type":"HowToStep","text":"B"}]},
              {"@type":"HowToStep","name":"C bez tekstu"},
              "D"
            ]}
            """);
        recipe.InstructionSteps.ShouldBe(["A", "B", "C bez tekstu", "D"]);
    }

    [Theory]
    [InlineData("PT30M", 30)]
    [InlineData("PT1H30M", 90)]
    [InlineData("PT2H", 120)]
    [InlineData("P1DT2H", 1560)]
    [InlineData("PT90S", 2)]
    [InlineData("PT1.5H", 90)]
    [InlineData("pt45m", 45)]
    [InlineData(" PT5M ", 5)]
    public void Parses_iso_durations(string text, int minutes) =>
        JsonLdRecipeReader.ParseDuration(text).ShouldBe(minutes);

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("P")]
    [InlineData("PT")]
    [InlineData("30 minut")]
    [InlineData("PT0M")] // "not stated" on the pages that print it, and would otherwise make it "szybkie"
    [InlineData("P3D")] // over the 2880 limit
    [InlineData("PTXM")]
    [InlineData("P1Y")]
    public void An_unusable_duration_is_not_stated(string? text) =>
        JsonLdRecipeReader.ParseDuration(text).ShouldBeNull();

    [Theory]
    [InlineData("4", 4)]
    [InlineData("\"4\"", 4)]
    [InlineData("\"4 porcje\"", 4)]
    [InlineData("\"Porcje: 6\"", 6)]
    [InlineData("\"4-6\"", 4)]
    [InlineData("[\"8\",\"8 kawałków\"]", 8)]
    [InlineData("[\"bez liczby\",\"2 porcje\"]", 2)]
    public void Reads_yield_as_a_number_or_text(string yield, int servings) =>
        Read($$"""{"@type":"Recipe","name":"X","recipeIngredient":["sól"],"recipeYield":{{yield}}}""").Servings.ShouldBe(servings);

    [Theory]
    [InlineData("0")]
    [InlineData("101")]
    [InlineData("\"dużo\"")]
    [InlineData("null")]
    [InlineData("{}")]
    public void A_yield_outside_the_limits_is_not_stated(string yield) =>
        Read($$"""{"@type":"Recipe","name":"X","recipeIngredient":["sól"],"recipeYield":{{yield}}}""").Servings.ShouldBeNull();

    [Theory]
    [InlineData("\"https://e.com/a.jpg\"", "https://e.com/a.jpg")]
    [InlineData("[\"https://e.com/a.jpg\",\"https://e.com/b.jpg\"]", "https://e.com/a.jpg")]
    [InlineData("{\"@type\":\"ImageObject\",\"url\":\"https://e.com/a.jpg\"}", "https://e.com/a.jpg")]
    [InlineData("[{\"@type\":\"ImageObject\",\"url\":\"https://e.com/a.jpg\"}]", "https://e.com/a.jpg")]
    [InlineData("{\"contentUrl\":\"/a.jpg\"}", "/a.jpg")]
    public void Reads_the_image_as_a_string_array_or_object(string image, string url) =>
        Read($$"""{"@type":"Recipe","name":"X","recipeIngredient":["sól"],"image":{{image}}}""").ImageUrl.ShouldBe(url);

    [Fact]
    public void Reads_keywords_as_a_string_or_an_array_and_never_imports_szybkie()
    {
        Read("""{"@type":"Recipe","name":"X","recipeIngredient":["s"],"keywords":"zupa, Szybkie, zupa, wege"}""")
            .Tags.ShouldBe(["zupa", "wege"]);
        Read("""{"@type":"Recipe","name":"X","recipeIngredient":["s"],"keywords":["zupa","szybkie","obiad, deser"]}""")
            .Tags.ShouldBe(["zupa", "obiad", "deser"]);
    }

    [Fact]
    public void Strips_entities_and_tags_from_text()
    {
        var recipe = Read("""
            {"@type":"Recipe",
             "name":"Pierogi &amp; <b>kluski</b>",
             "description":"&lt;p&gt;Opis&lt;/p&gt; z&nbsp;tekstem",
             "recipeIngredient":["1 szklanka <a href=\"x\">mąki</a>"],
             "recipeInstructions":"<p>Wymieszaj &amp; odstaw.</p>"}
            """);
        recipe.Title.ShouldBe("Pierogi & kluski");
        recipe.Description.ShouldBe("Opis z tekstem");
        recipe.IngredientLines.ShouldBe(["1 szklanka mąki"]);
        recipe.InstructionSteps[0].ShouldBe("Wymieszaj & odstaw.");
    }

    [Fact]
    public void Text_that_only_looks_like_a_tag_stays()
    {
        HtmlText.Clean("Piecz w 180 <200 stopni").ShouldBe("Piecz w 180 <200 stopni");
    }

    [Fact]
    public void Drops_control_characters_postgres_would_refuse()
    {
        HtmlText.Clean("a\u0000b\u0007c").ShouldBe("a b c");
    }

    [Fact]
    public void Caps_everything_to_the_write_limits()
    {
        var longText = new string('x', 6000);
        var lines = string.Join(',', Enumerable.Range(0, 120).Select(i => $"\"sk{i}\""));
        var steps = string.Join(',', Enumerable.Range(0, 60).Select(i => $"\"krok {i}\""));
        var recipe = Read($$"""
            {"@type":"Recipe","name":"{{longText}}","description":"{{longText}}",
             "recipeIngredient":[{{lines}}],
             "recipeInstructions":[{{steps}},"{{longText}}"]}
            """);

        recipe.Title.Length.ShouldBe(RecipeInputValidator.MaxTitle);
        recipe.Description!.Length.ShouldBe(RecipeInputValidator.MaxDescription);
        recipe.IngredientLines.Count.ShouldBe(RecipeInputValidator.MaxIngredients);
        recipe.InstructionSteps.Count.ShouldBe(RecipeInputValidator.MaxSteps);

        var single = Read($$"""{"@type":"Recipe","name":"X","recipeInstructions":["{{longText}}"]}""");
        single.InstructionSteps[0].Length.ShouldBe(RecipeInputValidator.MaxText);
    }

    [Fact]
    public void Truncating_never_splits_a_surrogate_pair()
    {
        var text = new string('a', 149) + "😀" + "b";
        var cut = HtmlText.Truncate(text, 150);
        cut.ShouldBe(new string('a', 149));
    }
}
