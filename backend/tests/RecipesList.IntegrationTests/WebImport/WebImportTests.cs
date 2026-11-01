using System.Collections.Concurrent;
using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using RecipesList.Core.Catalog;
using RecipesList.Core.Common;
using RecipesList.Core.WebImport;
using RecipesList.IntegrationTests.Images;
using RecipesList.IntegrationTests.Infrastructure;

namespace RecipesList.IntegrationTests.WebImport;

/// <summary>A fetcher that answers from a table, so these tests never touch the network.</summary>
internal sealed class FakeFetcher : IWebPageFetcher
{
    public ConcurrentDictionary<string, string> Pages { get; } = new(StringComparer.Ordinal);

    public ConcurrentDictionary<string, byte[]> Images { get; } = new(StringComparer.Ordinal);

    public string? FailWith { get; set; }

    public Task<FetchedPage> FetchPageAsync(Uri url, CancellationToken ct)
    {
        if (FailWith is { } code)
        {
            throw new WebImportException(code);
        }

        return Pages.TryGetValue(url.AbsoluteUri, out var html)
            ? Task.FromResult(new FetchedPage(new Uri(url.AbsoluteUri + "?final=1"), html))
            : throw new WebImportException(ErrorCodes.ImportUrlFetchFailed);
    }

    public Task<byte[]> FetchImageAsync(Uri url, CancellationToken ct) =>
        Images.TryGetValue(url.AbsoluteUri, out var bytes)
            ? Task.FromResult(bytes)
            : throw new WebImportException(ErrorCodes.ImportUrlFetchFailed);
}

/// <summary>POST /recipes/import-url (API.md §4, PROJECT §4.8) with a fake fetcher, except the tests of the real one.</summary>
public sealed class WebImportTests : IClassFixture<ApiFactory>, IAsyncLifetime, IDisposable
{
    private const string PageUrl = "https://example.com/przepis";

    private readonly ApiFactory _factory;
    private readonly FakeFetcher _fetcher = new();
    private readonly WebApplicationFactory<Program> _web;
    private readonly string _imagesPath = Path.Combine(Path.GetTempPath(), "recipes-list-tests", Guid.NewGuid().ToString("N"));

    private ApiClient _ania = null!;
    private Guid _flour;
    private Guid _eggs;
    private Guid _butter;

    public WebImportTests(ApiFactory factory)
    {
        _factory = factory;
        _web = factory.WithWebHostBuilder(b =>
        {
            b.UseSetting("Storage:ImagesPath", _imagesPath);
            b.ConfigureTestServices(s => s.AddSingleton<IWebPageFetcher>(_fetcher));
        });
    }

    private static string RecipePage(string extra = "") => $$"""
        <html><head><script type="application/ld+json">
        {"@context":"https://schema.org","@type":"Recipe","name":"Placki &amp; sos","description":"Opis.",
         "prepTime":"PT10M","cookTime":"PT20M","recipeYield":"4 porcje","keywords":"obiad, szybkie, Nowy Tag"{{extra}},
         "recipeIngredient":["2 szklanki mąki pszennej (tortowej)","2 jajka","50 dag masła, miękkiego","sól do smaku","1 szklanka kalafiora","3 puszki czegoś"],
         "recipeInstructions":[{"@type":"HowToStep","text":"Wymieszaj."},{"@type":"HowToStep","text":"Usmaż."}]}
        </script></head></html>
        """;

    public async ValueTask InitializeAsync()
    {
        await _factory.ResetDatabaseAsync();
        _ania = ApiClients.Create(_web);
        await _ania.LoginAsync("ania");
        await using var db = _factory.CreateDbContext();
        _flour = AddProduct(db, "mąka pszenna", MeasureKind.Mass, gramsPerMl: 0.53m);
        _eggs = AddProduct(db, "jajka", MeasureKind.Count, gramsPerPiece: 60m);
        _butter = AddProduct(db, "masło", MeasureKind.Mass);
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
    }

    public ValueTask DisposeAsync()
    {
        GC.SuppressFinalize(this);
        return ValueTask.CompletedTask;
    }

    public void Dispose()
    {
        _web.Dispose();
        _ania?.Dispose();
        if (Directory.Exists(_imagesPath))
        {
            Directory.Delete(_imagesPath, recursive: true);
        }
    }

    private static Guid AddProduct(RecipesList.Infrastructure.Persistence.AppDbContext db, string name, MeasureKind kind, decimal? gramsPerMl = null, decimal? gramsPerPiece = null)
    {
        var product = new Product
        {
            Name = name,
            NormalizedName = NameNormalizer.Normalize(name),
            MeasureKind = kind,
            DisplayClass = DisplayClass.Weight,
            GramsPerMl = gramsPerMl,
            GramsPerPiece = gramsPerPiece,
            CreatedAt = TestData.Now,
        };
        db.Products.Add(product);
        return product.Id;
    }

    private Task<HttpResponseMessage> ImportAsync(string url = PageUrl) =>
        _ania.PostJsonAsync("/api/v1/recipes/import-url", new { url });

    [Fact]
    public async Task Returns_a_draft_and_saves_no_recipe_and_no_product()
    {
        _fetcher.Pages[PageUrl] = RecipePage();
        await using var before = _factory.CreateDbContext();
        var productsBefore = await before.Products.CountAsync(TestContext.Current.CancellationToken);
        var tagsBefore = await before.Tags.CountAsync(TestContext.Current.CancellationToken);

        var response = await ImportAsync();
        var draft = await ContractAssert.IsJsonAsync(response, HttpStatusCode.OK, "RecipeImportDraft");

        draft.GetProperty("sourceUrl").GetString().ShouldBe(PageUrl + "?final=1");
        draft.GetProperty("title").GetString().ShouldBe("Placki & sos");
        draft.GetProperty("description").GetString().ShouldBe("Opis.");
        draft.GetProperty("prepMinutes").GetInt32().ShouldBe(10);
        draft.GetProperty("cookMinutes").GetInt32().ShouldBe(20);
        draft.GetProperty("servings").GetInt32().ShouldBe(4);
        draft.GetProperty("coverImage").ValueKind.ShouldBe(JsonValueKind.Null);
        draft.GetProperty("tags").EnumerateArray().Select(t => t.GetString()).ShouldBe(["obiad", "Nowy Tag"]);
        draft.GetProperty("prepSteps").GetArrayLength().ShouldBe(0);
        draft.GetProperty("instructionSteps").EnumerateArray().Select(s => s.GetProperty("text").GetString()).ShouldBe(["Wymieszaj.", "Usmaż."]);

        var rows = draft.GetProperty("ingredients").EnumerateArray().ToList();
        rows.Count.ShouldBe(6);

        rows[0].GetProperty("rawText").GetString().ShouldBe("2 szklanki mąki pszennej (tortowej)");
        rows[0].GetProperty("product").GetProperty("id").GetGuid().ShouldBe(_flour);
        rows[0].GetProperty("quantity").GetProperty("unit").GetString().ShouldBe("glass");
        rows[0].GetProperty("quantity").GetProperty("value").GetDecimal().ShouldBe(2m);
        rows[0].GetProperty("note").GetString().ShouldBe("tortowej");

        // A bare count is pieces, once the product is known.
        rows[1].GetProperty("product").GetProperty("id").GetGuid().ShouldBe(_eggs);
        rows[1].GetProperty("quantity").GetProperty("unit").GetString().ShouldBe("piece");

        // dag → g.
        rows[2].GetProperty("product").GetProperty("id").GetGuid().ShouldBe(_butter);
        rows[2].GetProperty("quantity").GetProperty("unit").GetString().ShouldBe("g");
        rows[2].GetProperty("quantity").GetProperty("value").GetDecimal().ShouldBe(500m);
        rows[2].GetProperty("note").GetString().ShouldBe("miękkiego");

        // Not in the catalog: no product, the name to prefill, and the amount kept for when it is resolved.
        rows[3].GetProperty("product").ValueKind.ShouldBe(JsonValueKind.Null);
        rows[3].GetProperty("quantity").ValueKind.ShouldBe(JsonValueKind.Null);
        rows[3].GetProperty("productName").GetString().ShouldBe("sól");
        rows[4].GetProperty("product").ValueKind.ShouldBe(JsonValueKind.Null);
        rows[4].GetProperty("productName").GetString().ShouldBe("kalafiora");
        rows[4].GetProperty("quantity").GetProperty("unit").GetString().ShouldBe("glass");

        // An unknown unit: no quantity at all, and rawText still says it.
        rows[5].GetProperty("quantity").ValueKind.ShouldBe(JsonValueKind.Null);
        rows[5].GetProperty("rawText").GetString().ShouldBe("3 puszki czegoś");

        await using var after = _factory.CreateDbContext();
        (await after.Recipes.CountAsync(TestContext.Current.CancellationToken)).ShouldBe(0);
        (await after.Products.CountAsync(TestContext.Current.CancellationToken)).ShouldBe(productsBefore);
        (await after.Tags.CountAsync(TestContext.Current.CancellationToken)).ShouldBe(tagsBefore);
    }

    [Fact]
    public async Task Drops_a_quantity_the_matched_product_cannot_convert_to()
    {
        // Butter here has no density, so "szklanka" (a volume) can't become grams.
        _fetcher.Pages[PageUrl] = """
            <script type="application/ld+json">{"@type":"Recipe","name":"X","recipeIngredient":["1 szklanka masła"]}</script>
            """;

        var draft = await ContractAssert.IsJsonAsync(await ImportAsync(), HttpStatusCode.OK, "RecipeImportDraft");

        var row = draft.GetProperty("ingredients")[0];
        row.GetProperty("product").GetProperty("id").GetGuid().ShouldBe(_butter);
        row.GetProperty("quantity").ValueKind.ShouldBe(JsonValueKind.Null);
        row.GetProperty("rawText").GetString().ShouldBe("1 szklanka masła");
    }

    [Fact]
    public async Task Stores_the_cover_through_the_image_pipeline()
    {
        _fetcher.Pages[PageUrl] = RecipePage(""","image":"/zdjecie.png" """);
        _fetcher.Images["https://example.com/zdjecie.png"] = ImageFixtures.Png(20, 10);

        var draft = await ContractAssert.IsJsonAsync(await ImportAsync(), HttpStatusCode.OK, "RecipeImportDraft");

        var cover = draft.GetProperty("coverImage");
        cover.GetProperty("width").GetInt32().ShouldBe(20);
        (await _ania.GetAsync(cover.GetProperty("url").GetString()!)).StatusCode.ShouldBe(HttpStatusCode.OK);

        await using var db = _factory.CreateDbContext();
        var image = await db.Images.SingleAsync(TestContext.Current.CancellationToken);
        image.OwnerId.ShouldBe(_ania.UserId);
    }

    [Theory]
    [InlineData(""","image":"https://example.com/brak.png" """)] // the fetch fails
    [InlineData(""","image":"https://example.com/niewazny.png" """)] // not an image
    [InlineData(""","image":"ftp://example.com/a.png" """)]
    [InlineData(""","image":"data:image/png;base64,AAAA" """)]
    public async Task A_cover_failure_leaves_the_cover_empty(string image)
    {
        _fetcher.Pages[PageUrl] = RecipePage(image);
        _fetcher.Images["https://example.com/niewazny.png"] = [1, 2, 3];

        var draft = await ContractAssert.IsJsonAsync(await ImportAsync(), HttpStatusCode.OK, "RecipeImportDraft");

        draft.GetProperty("coverImage").ValueKind.ShouldBe(JsonValueKind.Null);
        await using var db = _factory.CreateDbContext();
        (await db.Images.CountAsync(TestContext.Current.CancellationToken)).ShouldBe(0);
    }

    [Theory]
    [InlineData("")]
    [InlineData("nie adres")]
    [InlineData("ftp://example.com/")]
    [InlineData("https://user:pass@example.com/")]
    [InlineData("https://example.com:8080/")]
    public async Task An_address_that_is_not_allowed_is_400(string url)
    {
        await ContractAssert.IsProblemAsync(await ImportAsync(url), HttpStatusCode.BadRequest, ErrorCodes.ImportUrlInvalid);
    }

    [Fact]
    public async Task A_missing_or_over_long_address_is_400()
    {
        await ContractAssert.IsProblemAsync(
            await _ania.PostJsonAsync("/api/v1/recipes/import-url", new { }), HttpStatusCode.BadRequest, ErrorCodes.ImportUrlInvalid);
        await ContractAssert.IsProblemAsync(
            await ImportAsync("https://example.com/" + new string('a', 2048)), HttpStatusCode.BadRequest, ErrorCodes.ImportUrlInvalid);
    }

    [Fact]
    public async Task A_page_without_json_ld_is_422()
    {
        _fetcher.Pages[PageUrl] = "<html><body>Przepis bez danych</body></html>";
        await ContractAssert.IsProblemAsync(await ImportAsync(), (HttpStatusCode)422, ErrorCodes.ImportUrlNoRecipe);
    }

    [Theory]
    [InlineData(ErrorCodes.ImportUrlTooLarge, HttpStatusCode.RequestEntityTooLarge)]
    [InlineData(ErrorCodes.ImportUrlFetchFailed, (HttpStatusCode)422)]
    [InlineData(ErrorCodes.ImportUrlInvalid, HttpStatusCode.BadRequest)]
    public async Task Fetch_errors_map_to_their_status_and_say_only_the_code(string code, HttpStatusCode status)
    {
        _fetcher.FailWith = code;
        var body = await ContractAssert.IsProblemAsync(await ImportAsync(), status, code);
        body.ToString().ShouldNotContain("example.com");
    }

    [Fact]
    public async Task Requires_a_session_and_the_csrf_header()
    {
        using var anonymous = ApiClients.Create(_web);
        anonymous.EnableCsrfHeader();
        (await anonymous.PostJsonAsync("/api/v1/recipes/import-url", new { url = PageUrl })).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task The_rate_limit_applies()
    {
        _fetcher.Pages[PageUrl] = RecipePage();
        using var limited = _factory.WithWebHostBuilder(b =>
        {
            b.UseSetting("RateLimiting:ImportPerMinute", "2");
            b.ConfigureTestServices(s => s.AddSingleton<IWebPageFetcher>(_fetcher));
        });
        using var client = ApiClients.Create(limited);
        await client.LoginAsync("limited");

        var statuses = new List<HttpStatusCode>();
        for (var i = 0; i < 3; i++)
        {
            statuses.Add((await client.PostJsonAsync("/api/v1/recipes/import-url", new { url = PageUrl })).StatusCode);
        }

        statuses.ShouldBe([HttpStatusCode.OK, HttpStatusCode.OK, HttpStatusCode.TooManyRequests]);
    }

    [Theory]
    [InlineData("http://127.0.0.1/")]
    [InlineData("http://localhost/")]
    [InlineData("http://[::1]/")]
    [InlineData("http://169.254.169.254/latest/meta-data/")]
    public async Task The_real_fetcher_in_the_running_app_refuses_blocked_targets(string url)
    {
        using var real = _factory.WithWebHostBuilder(b => b.UseSetting("Storage:ImagesPath", _imagesPath));
        using var client = ApiClients.Create(real);
        await client.LoginAsync("real");

        var response = await client.PostJsonAsync("/api/v1/recipes/import-url", new { url });

        await ContractAssert.IsProblemAsync(response, HttpStatusCode.BadRequest, ErrorCodes.ImportUrlInvalid);
    }

    [Fact]
    public async Task The_real_fetcher_in_the_running_app_never_reaches_a_local_server()
    {
        using var server = new LocalServer(IPAddress.Loopback);
        using var real = _factory.WithWebHostBuilder(b => b.UseSetting("Storage:ImagesPath", _imagesPath));
        using var client = ApiClients.Create(real);
        await client.LoginAsync("real");

        var response = await client.PostJsonAsync("/api/v1/recipes/import-url", new { url = $"http://127.0.0.1:{server.Port}/" });

        await ContractAssert.IsProblemAsync(response, HttpStatusCode.BadRequest, ErrorCodes.ImportUrlInvalid);
        server.Hits.ShouldBe(0);
    }
}
