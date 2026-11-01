using System.Net;
using System.Text;
using RecipesList.IntegrationTests.Fridges;
using RecipesList.IntegrationTests.Infrastructure;

namespace RecipesList.IntegrationTests.Limits;

/// <summary>D-51 / audit B4: control characters are refused in one place, for JSON strings and for query strings.</summary>
public sealed class ControlCharacterTests(ApiFactory factory) : FridgeTestBase(factory)
{
    // Raw JSON: the escapes reach the API as characters after parsing.
    private static StringContent Json(string json) => new(json, Encoding.UTF8, "application/json");

    private static async Task<HttpResponseMessage> PostRawAsync(ApiClient client, string path, string json) =>
        await client.Http.PostAsync(path, Json(json), TestContext.Current.CancellationToken);

    [Theory]
    [InlineData("a\\u0000b")]
    [InlineData("a\\u0001b")]
    [InlineData("a\\u001Fb")]
    [InlineData("a\\u007Fb")]
    public async Task JsonString_WithAControlCharacter_Returns400AndStoresNothing(string name)
    {
        using var anna = await LoginAsync("anna");

        await ContractAssert.IsProblemAsync(
            await PostRawAsync(anna, "/api/v1/fridges", $$"""{"name":"{{name}}"}"""), HttpStatusCode.BadRequest, "request.invalid");

        var fridges = await ApiClient.ReadJsonAsync(await anna.GetAsync("/api/v1/fridges"));
        fridges.GetArrayLength().ShouldBe(1); // only the automatic default fridge
    }

    [Fact]
    public async Task JsonPropertyName_WithAControlCharacter_Returns400()
    {
        using var anna = await LoginAsync("anna");

        await ContractAssert.IsProblemAsync(
            await PostRawAsync(anna, "/api/v1/fridges", """{"na\u0000me":"x"}"""), HttpStatusCode.BadRequest, "request.invalid");
    }

    [Fact]
    public async Task JsonString_WithTabAndLineBreaks_IsStillAccepted()
    {
        using var anna = await LoginAsync("anna");
        var fridgeId = await DefaultFridgeAsync(anna);

        var response = await PostRawAsync(
            anna,
            $"/api/v1/fridges/{fridgeId}/items",
            $$"""{"productId":"{{Flour}}","packageAmount":500,"remainingPercent":100,"note":"a\tb\r\nc\nd"}""");

        response.StatusCode.ShouldBe(HttpStatusCode.Created, await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
    }

    [Theory]
    [InlineData("/api/v1/recipes?q=%00")]
    [InlineData("/api/v1/recipes?q=a%00b")]
    [InlineData("/api/v1/tags?q=%00")]
    [InlineData("/api/v1/products?q=%1F")]
    [InlineData("/api/v1/recipes?q=a%0Ab")]
    [InlineData("/api/v1/recipes?q=a%09b")]
    [InlineData("/api/v1/recipes?q=a%7Fb")]
    [InlineData("/api/v1/recipes?q%00=x")]
    public async Task QueryString_WithAControlCharacter_Returns400(string path)
    {
        using var anna = await LoginAsync("anna");

        await ContractAssert.IsProblemAsync(await anna.GetAsync(path), HttpStatusCode.BadRequest, "request.invalid");
    }

    [Fact]
    public async Task QueryString_WithOrdinaryText_IsStillAccepted()
    {
        using var anna = await LoginAsync("anna");

        (await anna.GetAsync("/api/v1/recipes?q=mleko%20%C5%BCurek")).StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task RecipeImportFile_WithAControlCharacter_IsRefusedAndStoresNothing()
    {
        using var anna = await LoginAsync("anna");
        var body = new Dictionary<string, object?>
        {
            ["title"] = "Chleb",
            ["description"] = null,
            ["coverImageId"] = null,
            ["prepMinutes"] = null,
            ["cookMinutes"] = null,
            ["tagIds"] = Array.Empty<Guid>(),
            ["utensilIds"] = Array.Empty<Guid>(),
            ["ingredients"] = new object[] { new { id = (Guid?)null, productId = Flour, quantity = new { value = 500, unit = "g" }, note = (string?)null, optional = false } },
            ["prepSteps"] = Array.Empty<object>(),
            ["instructionSteps"] = new object[] { new { id = (Guid?)null, blocks = new object[] { new { type = "text", text = "Piec." } } } },
            ["visibility"] = "private",
        };
        var created = await ApiClient.ReadJsonAsync(await anna.PostJsonAsync("/api/v1/recipes", body));
        var exported = await (await anna.GetAsync($"/api/v1/recipes/{created.GetProperty("id").GetGuid()}/export"))
            .Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        var poisoned = exported.Replace("\"title\":\"Chleb\"", "\"title\":\"Chl\\u0000eb\"", StringComparison.Ordinal);
        poisoned.ShouldNotBe(exported);

        var response = await PostRawAsync(anna, "/api/v1/recipes/import", poisoned);

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        var list = await ApiClient.ReadJsonAsync(await anna.GetAsync("/api/v1/recipes?author=me"));
        list.GetProperty("totalCount").GetInt32().ShouldBe(1);
    }
}
