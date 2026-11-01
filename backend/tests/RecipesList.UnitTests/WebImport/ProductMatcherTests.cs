using RecipesList.Core.Common;
using RecipesList.Core.WebImport;

namespace RecipesList.UnitTests.WebImport;

public sealed class ProductMatcherTests
{
    private static readonly CatalogName[] Catalog =
    [
        Entry("mąka pszenna"),
        Entry("mąka żytnia"),
        Entry("mak"),
        Entry("mleko"),
        Entry("mleczko kokosowe"),
        Entry("jajka"),
        Entry("cebula"),
        Entry("masło"),
        Entry("maślanka"),
        Entry("oliwa z oliwek"),
        Entry("oliwki"),
        Entry("ser żółty"),
        Entry("serek śmietankowy"),
        Entry("cukier"),
        Entry("cukier puder"),
        Entry("pomidor"),
        Entry("woda"),
        Entry("śmietana 18%"),
    ];

    private static CatalogName Entry(string name) => new(Guid.NewGuid(), name, NameNormalizer.Normalize(name));

    private static string? Match(string name, params CatalogName[] catalog) =>
        ProductMatcher.Match(name, catalog.Length > 0 ? catalog : Catalog)?.Name;

    [Theory]
    [InlineData("mleko", "mleko")]
    [InlineData("MLEKO", "mleko")]
    [InlineData("  mleko ", "mleko")]
    [InlineData("Maka Pszenna", "mąka pszenna")] // normalized: diacritics don't count for an exact match
    [InlineData("śmietana 18%", "śmietana 18%")]
    [InlineData("mak", "mak")]
    public void An_exact_normalized_name_matches(string name, string product) =>
        Match(name).ShouldBe(product);

    [Theory]
    [InlineData("mąki pszennej", "mąka pszenna")]
    [InlineData("mące pszennej", null)] // ą/ę alternation with a changed consonant is beyond a cautious match
    [InlineData("mąkę pszenną", "mąka pszenna")]
    [InlineData("mąki żytniej", "mąka żytnia")]
    [InlineData("mleka", "mleko")]
    [InlineData("jajko", "jajka")]
    [InlineData("cebuli", "cebula")]
    [InlineData("cebulę", "cebula")]
    [InlineData("masła", "masło")]
    [InlineData("pomidorów", "pomidor")]
    [InlineData("wody", "woda")]
    public void An_inflected_form_matches(string name, string? product) =>
        Match(name).ShouldBe(product);

    [Theory]
    [InlineData("mąki")] // not "mak", whatever trigrams think; and "mąka" alone isn't in this catalog
    [InlineData("maki")] // no diacritics: too close to "mak" to call
    [InlineData("oliwy")] // not "oliwki"
    [InlineData("oliwek")]
    [InlineData("mleczka")] // not "mleko"
    [InlineData("maślanki pszennej")]
    [InlineData("sera")] // not "serek"
    [InlineData("seler")]
    [InlineData("makaron")]
    [InlineData("cukru")] // the stem changes; left to the user
    [InlineData("kalafior")]
    [InlineData("puszki pomidorów")] // a word too many
    [InlineData("mąka pszenna typ 500")]
    [InlineData("pszenna")] // a word too few
    [InlineData("x")]
    [InlineData("")]
    public void Anything_less_certain_is_no_match(string name) =>
        Match(name).ShouldBeNull();

    [Fact]
    public void Mąki_finds_the_flour_rather_than_the_poppy_seed_when_both_exist() =>
        Match("mąki", Entry("mąka"), Entry("mak")).ShouldBe("mąka");

    [Fact]
    public void Two_equally_good_candidates_are_no_match() =>
        Match("cebuli", Entry("cebula"), Entry("cebule")).ShouldBeNull();

    [Fact]
    public void The_threshold_is_enforced_on_the_similarity()
    {
        // Same stems by the word rule, but only just over 0.4 and just under it.
        ProductMatcher.Similarity("wody", "woda").ShouldBeGreaterThanOrEqualTo(ProductMatcher.MinSimilarity);
        ProductMatcher.Similarity("sera", "serek").ShouldBeLessThan(ProductMatcher.MinSimilarity);
        ProductMatcher.Similarity("maki pszennej", "maka pszenna").ShouldBe(0.5, 0.001);
    }

    [Fact]
    public void Similarity_behaves_like_pg_trgm()
    {
        ProductMatcher.Similarity("mleko", "mleko").ShouldBe(1);
        ProductMatcher.Similarity("mleko", "xyz").ShouldBe(0);
        ProductMatcher.Similarity("", "mleko").ShouldBe(0);
    }
}
