using RecipesList.Core.Quantities;
using RecipesList.Core.WebImport;

namespace RecipesList.UnitTests.WebImport;

public sealed class IngredientLineParserTests
{
    public static TheoryData<string, double> Numbers => new()
    {
        { "2 szklanki mąki", 2 },
        { "1,5 szklanki mąki", 1.5 },
        { "1.5 szklanki mąki", 1.5 },
        { "½ szklanki mąki", 0.5 },
        { "1/2 szklanki mąki", 0.5 },
        { "1 1/2 szklanki mąki", 1.5 },
        { "1½ szklanki mąki", 1.5 },
        { "1 ½ szklanki mąki", 1.5 },
        { "¼ szklanki mąki", 0.25 },
        { "¾ szklanki mąki", 0.75 },
        { "ok. 2 szklanki mąki", 2 },
    };

    [Theory]
    [MemberData(nameof(Numbers))]
    public void Reads_every_form_of_a_number(string line, double value)
    {
        var parsed = IngredientLineParser.Parse(line);
        parsed.Value.ShouldBe((decimal)value);
        parsed.Unit.ShouldBe(Unit.Glass);
        parsed.Name.ShouldBe("mąki");
    }

    [Fact]
    public void A_third_is_rounded()
    {
        IngredientLineParser.Parse("⅓ szklanki mleka").Value.ShouldBe(0.3333m);
    }

    [Theory]
    [InlineData("1 szklanka mleka", Unit.Glass)]
    [InlineData("2 szklanki mleka", Unit.Glass)]
    [InlineData("5 szklanek mleka", Unit.Glass)]
    [InlineData("1 łyżka oliwy", Unit.Tbsp)]
    [InlineData("3 łyżki oliwy", Unit.Tbsp)]
    [InlineData("6 łyżek oliwy", Unit.Tbsp)]
    [InlineData("1 łyżka stołowa oliwy", Unit.Tbsp)]
    [InlineData("1 Łyżeczka soli", Unit.Tsp)]
    [InlineData("2 łyżeczki soli", Unit.Tsp)]
    [InlineData("5 łyżeczek soli", Unit.Tsp)]
    [InlineData("1 kropla olejku", Unit.Drop)]
    [InlineData("2 krople olejku", Unit.Drop)]
    [InlineData("5 kropli olejku", Unit.Drop)]
    [InlineData("1 szczypta soli", Unit.Pinch)]
    [InlineData("2 szczypty soli", Unit.Pinch)]
    [InlineData("5 szczypt soli", Unit.Pinch)]
    [InlineData("200 g mąki", Unit.G)]
    [InlineData("200g mąki", Unit.G)]
    [InlineData("200 gramów mąki", Unit.G)]
    [InlineData("1 kg mąki", Unit.Kg)]
    [InlineData("1kg mąki", Unit.Kg)]
    [InlineData("100 ml mleka", Unit.Ml)]
    [InlineData("1 l mleka", Unit.L)]
    [InlineData("1,5l mleka", Unit.L)]
    [InlineData("2 litry mleka", Unit.L)]
    [InlineData("2 szt. jajek", Unit.Piece)]
    [InlineData("2 szt jajek", Unit.Piece)]
    [InlineData("3 sztuki jajek", Unit.Piece)]
    public void Reads_a_unit_in_any_plural_form(string line, Unit unit)
    {
        var parsed = IngredientLineParser.Parse(line);
        parsed.Unit.ShouldBe(unit);
        parsed.Value.ShouldNotBeNull();
        parsed.Name.ShouldNotBeNull();
        parsed.Name.ShouldNotContain("stołowa");
    }

    [Theory]
    [InlineData("50 dag mąki", 500)]
    [InlineData("50 dkg mąki", 500)]
    [InlineData("1,5 dag mąki", 15)]
    public void Converts_dag_to_grams(string line, int grams)
    {
        var parsed = IngredientLineParser.Parse(line);
        parsed.Unit.ShouldBe(Unit.G);
        parsed.Value.ShouldBe(grams);
        parsed.Name.ShouldBe("mąki");
    }

    [Theory]
    [InlineData("sól do smaku", "sól")]
    [InlineData("Sól, do smaku", "Sól")]
    [InlineData("1 łyżka soli do smaku", "soli")]
    [InlineData("pieprz (do smaku)", "pieprz")]
    public void Do_smaku_means_no_quantity(string line, string name)
    {
        var parsed = IngredientLineParser.Parse(line);
        parsed.Value.ShouldBeNull();
        parsed.Unit.ShouldBeNull();
        parsed.Name.ShouldBe(name);
        parsed.RawText.ShouldBe(line);
    }

    [Theory]
    [InlineData("1 cebula, pokrojona w kostkę", "cebula", "pokrojona w kostkę")]
    [InlineData("200 g mąki (tortowej)", "mąki", "tortowej")]
    [InlineData("mąka, przesiana (tortowa)", "mąka", "przesiana, tortowa")]
    [InlineData("200 g mąki (tortowej) (przesianej)", "mąki", "tortowej, przesianej")]
    public void A_note_comes_after_a_comma_or_in_parentheses(string line, string name, string note)
    {
        var parsed = IngredientLineParser.Parse(line);
        parsed.Name.ShouldBe(name);
        parsed.Note.ShouldBe(note);
    }

    [Theory]
    [InlineData("2 puszki pomidorów", "puszki pomidorów", 2)] // unknown unit: a bare count, kept out of the unit
    [InlineData("2 jajka", "jajka", 2)]
    public void A_number_without_a_known_unit_is_a_bare_count(string line, string name, int value)
    {
        var parsed = IngredientLineParser.Parse(line);
        parsed.Unit.ShouldBeNull();
        parsed.Value.ShouldBe(value);
        parsed.Name.ShouldBe(name);
    }

    [Theory]
    [InlineData("2-3 ząbki czosnku", "ząbki czosnku")]
    [InlineData("2 - 3 łyżki oliwy", "oliwy")]
    [InlineData("1/0 szklanki mąki", "mąki")]
    [InlineData("0 g mąki", "mąki")]
    [InlineData("999999 kg mąki", "mąki")]
    public void A_range_or_nonsense_amount_gives_no_quantity(string line, string name)
    {
        var parsed = IngredientLineParser.Parse(line);
        parsed.Value.ShouldBeNull();
        parsed.Unit.ShouldBeNull();
        parsed.Name.ShouldBe(name);
        parsed.RawText.ShouldBe(line);
    }

    [Theory]
    [InlineData("???")]
    [InlineData("---")]
    [InlineData("123")]
    [InlineData("")]
    [InlineData("  ")]
    public void Garbage_has_no_name_and_no_quantity_unit(string line)
    {
        var parsed = IngredientLineParser.Parse(line);
        parsed.Name.ShouldBeNull();
        parsed.Unit.ShouldBeNull();
    }

    [Fact]
    public void A_line_without_any_amount_is_just_a_name()
    {
        var parsed = IngredientLineParser.Parse("sól");
        parsed.Value.ShouldBeNull();
        parsed.Name.ShouldBe("sól");
    }

    [Fact]
    public void A_spelled_out_unit_without_a_number_is_dropped_from_the_name_and_gives_no_quantity()
    {
        var parsed = IngredientLineParser.Parse("szczypta soli");
        parsed.Value.ShouldBeNull();
        parsed.Unit.ShouldBeNull();
        parsed.Name.ShouldBe("soli");
        parsed.RawText.ShouldBe("szczypta soli");
    }

    [Theory]
    [InlineData("l")]
    [InlineData("gruszka")] // starts like the unit "g"
    [InlineData("łyżka")] // only a unit, nothing to name
    public void A_name_is_not_mistaken_for_a_unit(string line)
    {
        IngredientLineParser.Parse(line).Name.ShouldBe(line);
    }

    [Fact]
    public void Over_long_text_is_cut()
    {
        var parsed = IngredientLineParser.Parse("1 g " + new string('x', 500) + ", " + new string('y', 500));
        parsed.RawText.Length.ShouldBe(IngredientLineParser.MaxRawText);
        parsed.Name!.Length.ShouldBeLessThanOrEqualTo(IngredientLineParser.MaxName);
    }
}
