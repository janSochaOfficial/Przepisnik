using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using RecipesList.Core.Common;
using RecipesList.IntegrationTests.Infrastructure;
using RecipesList.IntegrationTests.Recipes;

namespace RecipesList.IntegrationTests.WebImport;

/// <summary>The lock on a recipe imported from a web page, across every path it could be lost on (PROJECT §4.8, D-50).</summary>
public sealed class ImportLockTests(ApiFactory factory) : RecipeTestBase(factory)
{
    private const string Source = "https://example.com/przepis";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private Dictionary<string, object?> ImportedDraft(string title = "Z sieci", string visibility = "private")
    {
        var draft = Draft(title);
        draft["sourceUrl"] = Source;
        draft["visibility"] = visibility;
        return draft;
    }

    private static Task<HttpResponseMessage> SetVisibilityAsync(ApiClient client, Guid id, string visibility) =>
        client.PutJsonAsync($"/api/v1/recipes/{id}/visibility", new { visibility });

    private static Guid IdOf(JsonElement detail) => detail.GetProperty("id").GetGuid();

    private static async Task<JsonElement> ReadAsync(ApiClient client, Guid id) =>
        await ContractAssert.IsJsonAsync(await client.GetAsync($"/api/v1/recipes/{id}"), HttpStatusCode.OK, "RecipeDetail");

    private async Task<(ApiClient Ania, JsonElement Recipe)> ImportedAsync()
    {
        var ania = await LoginAsync("ania");
        return (ania, await CreateAsync(ania, ImportedDraft()));
    }

    private static async Task<JsonElement> PutAsync(ApiClient client, JsonElement detail, Action<Dictionary<string, object?>>? change = null)
    {
        var body = UpdateBody(detail);
        change?.Invoke(body);
        var response = await client.PutJsonAsync($"/api/v1/recipes/{IdOf(detail)}", body);
        return await ContractAssert.IsJsonAsync(response, HttpStatusCode.OK, "RecipeDetail");
    }

    [Fact]
    public async Task Create_with_a_source_stores_it_and_locks()
    {
        var (_, recipe) = await ImportedAsync();
        recipe.GetProperty("sourceUrl").GetString().ShouldBe(Source);
        recipe.GetProperty("importLocked").GetBoolean().ShouldBeTrue();
        recipe.GetProperty("visibility").GetString().ShouldBe("private");
    }

    [Theory]
    [InlineData("public")]
    [InlineData("fridges")]
    public async Task Create_with_a_source_and_another_visibility_is_409(string visibility)
    {
        var ania = await LoginAsync("ania");
        var response = await ania.PostJsonAsync("/api/v1/recipes", ImportedDraft(visibility: visibility));
        await ContractAssert.IsProblemAsync(response, HttpStatusCode.Conflict, ErrorCodes.RecipeImportLocked);

        await using var db = Factory.CreateDbContext();
        (await db.Recipes.CountAsync(Ct)).ShouldBe(0);
    }

    [Theory]
    [InlineData("javascript:alert(1)")]
    [InlineData("ftp://example.com/")]
    [InlineData("https://user:pass@example.com/")]
    [InlineData("nie adres")]
    [InlineData("")]
    public async Task Create_with_a_badly_formed_source_is_400(string source)
    {
        var ania = await LoginAsync("ania");
        var draft = Draft();
        draft["sourceUrl"] = source;
        var response = await ania.PostJsonAsync("/api/v1/recipes", draft);
        var body = await ContractAssert.IsProblemAsync(response, HttpStatusCode.BadRequest, ErrorCodes.ValidationFailed);
        body.GetProperty("errors").TryGetProperty("sourceUrl", out _).ShouldBeTrue();
    }

    [Theory]
    [InlineData("public")]
    [InlineData("fridges")]
    public async Task Changing_visibility_while_locked_is_409(string visibility)
    {
        var (ania, recipe) = await ImportedAsync();

        var response = await SetVisibilityAsync(ania, IdOf(recipe), visibility);

        await ContractAssert.IsProblemAsync(response, HttpStatusCode.Conflict, ErrorCodes.RecipeImportLocked);
        (await ReadAsync(ania, IdOf(recipe))).GetProperty("visibility").GetString().ShouldBe("private");
    }

    [Fact]
    public async Task Setting_private_while_locked_is_harmless()
    {
        var (ania, recipe) = await ImportedAsync();
        await ContractAssert.IsJsonAsync(await SetVisibilityAsync(ania, IdOf(recipe), "private"), HttpStatusCode.OK, "RecipeDetail");
    }

    [Fact]
    public async Task A_no_op_put_stays_locked()
    {
        var (ania, recipe) = await ImportedAsync();

        var saved = await PutAsync(ania, recipe);

        saved.GetProperty("importLocked").GetBoolean().ShouldBeTrue();
        await ContractAssert.IsProblemAsync(await SetVisibilityAsync(ania, IdOf(recipe), "public"), HttpStatusCode.Conflict, ErrorCodes.RecipeImportLocked);
    }

    [Fact]
    public async Task A_no_op_put_with_rows_sent_again_without_ids_stays_locked()
    {
        var (ania, recipe) = await ImportedAsync();

        var saved = await PutAsync(ania, recipe, body =>
        {
            body["ingredients"] = new[] { Ingredient(Flour, 200, "g") };
            body["instructionSteps"] = new[] { Step("Smaż.") };
        });

        saved.GetProperty("importLocked").GetBoolean().ShouldBeTrue();
    }

    [Fact]
    public async Task Put_cannot_change_visibility_or_the_source_by_another_path()
    {
        var (ania, recipe) = await ImportedAsync();

        var saved = await PutAsync(ania, recipe, body =>
        {
            body["visibility"] = "public";
            body["sourceUrl"] = "https://other.example/";
        });

        saved.GetProperty("visibility").GetString().ShouldBe("private");
        saved.GetProperty("importLocked").GetBoolean().ShouldBeTrue();
        saved.GetProperty("sourceUrl").GetString().ShouldBe(Source);
    }

    public static TheoryData<string> RealChanges => new()
    {
        "title", "description", "prepMinutes", "cookMinutes", "servings", "tags", "utensils",
        "ingredientAdded", "ingredientProduct", "ingredientQuantity", "ingredientNote", "ingredientOptional", "ingredientOrder",
        "stepText", "stepAdded", "prepStep",
    };

    private void ApplyChange(string change, Dictionary<string, object?> body, JsonElement detail)
    {
        var first = detail.GetProperty("ingredients")[0];
        object Row(Guid product, object? quantity, string? note = null, bool optional = false) =>
            new { id = first.GetProperty("id"), productId = product, quantity, note, optional };
        var quantity = first.GetProperty("quantity");

        switch (change)
        {
            case "title": body["title"] = "Inny tytuł"; break;
            case "description": body["description"] = "Nowy opis"; break;
            case "prepMinutes": body["prepMinutes"] = 5; break;
            case "cookMinutes": body["cookMinutes"] = 50; break;
            case "servings": body["servings"] = 3; break;
            case "tags": body["tagIds"] = new[] { Dinner }; break;
            case "utensils": body["utensilIds"] = new[] { Pan }; break;
            case "ingredientAdded": body["ingredients"] = new[] { Row(Flour, quantity), Ingredient(Sugar, 10, "g") }; break;
            case "ingredientProduct": body["ingredients"] = new[] { Row(Sugar, quantity) }; break;
            case "ingredientQuantity": body["ingredients"] = new[] { Row(Flour, new { value = 201, unit = "g" }) }; break;
            case "ingredientNote": body["ingredients"] = new[] { Row(Flour, quantity, note: "przesiana") }; break;
            case "ingredientOptional": body["ingredients"] = new[] { Row(Flour, quantity, optional: true) }; break;
            case "stepText": body["instructionSteps"] = new[] { Step("Upiecz.") }; break;
            case "stepAdded": body["instructionSteps"] = new[] { Step("Smaż."), Step("Podaj.") }; break;
            case "prepStep": body["prepSteps"] = new[] { Step("Przygotuj.") }; break;
            default: throw new ArgumentOutOfRangeException(nameof(change), change, null);
        }
    }

    [Theory]
    [MemberData(nameof(RealChanges))]
    public async Task A_real_put_unlocks_then_visibility_works_and_the_source_stays(string change)
    {
        var ania = await LoginAsync("ania");
        var draft = ImportedDraft();
        if (change == "ingredientOrder")
        {
            draft["ingredients"] = new[] { Ingredient(Flour, 200, "g"), Ingredient(Sugar, 10, "g") };
        }

        var recipe = await CreateAsync(ania, draft);
        var saved = await PutAsync(ania, recipe, body =>
        {
            if (change == "ingredientOrder")
            {
                body["ingredients"] = ((object[])body["ingredients"]!).Reverse().ToArray();
            }
            else
            {
                ApplyChange(change, body, recipe);
            }
        });

        saved.GetProperty("importLocked").GetBoolean().ShouldBeFalse();
        saved.GetProperty("sourceUrl").GetString().ShouldBe(Source);

        var visible = await ContractAssert.IsJsonAsync(await SetVisibilityAsync(ania, IdOf(recipe), "public"), HttpStatusCode.OK, "RecipeDetail");
        visible.GetProperty("visibility").GetString().ShouldBe("public");
        visible.GetProperty("sourceUrl").GetString().ShouldBe(Source);
    }

    [Fact]
    public async Task A_cover_change_unlocks()
    {
        var ania = await LoginAsync("ania");
        var upload = new MultipartFormDataContent();
        var file = new ByteArrayContent(RecipesList.IntegrationTests.Images.ImageFixtures.Png(10, 10));
        file.Headers.ContentType = new("image/png");
        upload.Add(file, "file", "a.png");
        var uploaded = await ApiClient.ReadJsonAsync(await ania.Http.PostAsync("/api/v1/images", upload, Ct));
        var recipe = await CreateAsync(ania, ImportedDraft());

        var saved = await PutAsync(ania, recipe, body => body["coverImageId"] = uploaded.GetProperty("id").GetGuid());

        saved.GetProperty("importLocked").GetBoolean().ShouldBeFalse();
    }

    [Fact]
    public async Task System_tags_do_not_count_as_a_change()
    {
        var ania = await LoginAsync("ania");
        var draft = ImportedDraft();
        draft["prepMinutes"] = 10;
        var recipe = await CreateAsync(ania, draft);
        TagNames(recipe).ShouldContain("szybkie");

        // UpdateBody leaves the system tag out; a client sending it back changes nothing either.
        var saved = await PutAsync(ania, recipe, body => body["tagIds"] = new[] { QuickTagId });

        saved.GetProperty("importLocked").GetBoolean().ShouldBeTrue();
    }

    [Fact]
    public async Task A_variant_does_not_unlock()
    {
        var (ania, recipe) = await ImportedAsync();
        var created = await ania.PostJsonAsync($"/api/v1/recipes/{IdOf(recipe)}/variants", new
        {
            name = "Mój wariant",
            description = (string?)null,
            visibility = "private",
            recipe = new
            {
                utensilIds = Array.Empty<Guid>(),
                prepMinutes = 5,
                ingredients = recipe.GetProperty("ingredients").EnumerateArray().Select(i => new
                {
                    id = i.GetProperty("id"),
                    productId = i.GetProperty("product").GetProperty("id"),
                    quantity = i.GetProperty("quantity"),
                    note = i.GetProperty("note"),
                    optional = i.GetProperty("optional"),
                }).ToArray(),
                prepSteps = Array.Empty<object>(),
                instructionSteps = recipe.GetProperty("instructionSteps").EnumerateArray().Select(s => new { id = s.GetProperty("id"), blocks = s.GetProperty("blocks") }).ToArray(),
            },
        });
        created.StatusCode.ShouldBe(HttpStatusCode.Created, await created.Content.ReadAsStringAsync(Ct));

        (await ReadAsync(ania, IdOf(recipe))).GetProperty("importLocked").GetBoolean().ShouldBeTrue();
        await ContractAssert.IsProblemAsync(await SetVisibilityAsync(ania, IdOf(recipe), "public"), HttpStatusCode.Conflict, ErrorCodes.RecipeImportLocked);
    }

    [Fact]
    public async Task A_no_op_put_that_deletes_variants_stays_locked()
    {
        var (ania, recipe) = await ImportedAsync();
        await AddVariantAsync(IdOf(recipe), ania.UserId, "Wariant");
        var fresh = await ReadAsync(ania, IdOf(recipe));

        var body = UpdateBody(fresh, deleteVariants: true);
        var saved = await ContractAssert.IsJsonAsync(await ania.PutJsonAsync($"/api/v1/recipes/{IdOf(recipe)}", body), HttpStatusCode.OK, "RecipeDetail");

        saved.GetProperty("totalVariantCount").GetInt32().ShouldBe(0);
        saved.GetProperty("importLocked").GetBoolean().ShouldBeTrue();
    }

    [Fact]
    public async Task A_real_put_that_deletes_variants_unlocks()
    {
        var (ania, recipe) = await ImportedAsync();
        await AddVariantAsync(IdOf(recipe), ania.UserId, "Wariant");
        var fresh = await ReadAsync(ania, IdOf(recipe));

        var body = UpdateBody(fresh, deleteVariants: true);
        body["title"] = "Poprawiony";
        var saved = await ContractAssert.IsJsonAsync(await ania.PutJsonAsync($"/api/v1/recipes/{IdOf(recipe)}", body), HttpStatusCode.OK, "RecipeDetail");

        saved.GetProperty("importLocked").GetBoolean().ShouldBeFalse();
    }

    [Fact]
    public async Task A_stranger_gets_404()
    {
        var (_, recipe) = await ImportedAsync();
        var bartek = await LoginAsync("bartek");

        (await GetRecipeAsync(bartek, IdOf(recipe))).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await SetVisibilityAsync(bartek, IdOf(recipe), "public")).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await bartek.PutJsonAsync($"/api/v1/recipes/{IdOf(recipe)}", UpdateBody(recipe))).StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Ordinary_recipes_are_unaffected()
    {
        var ania = await LoginAsync("ania");
        var recipe = await CreateAsync(ania, Draft());
        recipe.GetProperty("importLocked").GetBoolean().ShouldBeFalse();
        recipe.GetProperty("sourceUrl").ValueKind.ShouldBe(JsonValueKind.Null);

        var pub = Draft("Publiczny");
        pub["visibility"] = "public";
        (await CreateAsync(ania, pub)).GetProperty("visibility").GetString().ShouldBe("public");

        await ContractAssert.IsJsonAsync(await SetVisibilityAsync(ania, IdOf(recipe), "public"), HttpStatusCode.OK, "RecipeDetail");
    }

    // ---- Export and import ----

    private static async Task<JsonNode> ExportAsync(ApiClient client, Guid id)
    {
        var response = await client.GetAsync($"/api/v1/recipes/{id}/export");
        var body = await ContractAssert.IsJsonAsync(response, HttpStatusCode.OK, "RecipeExport");
        return JsonNode.Parse(body.GetRawText())!;
    }

    [Fact]
    public async Task Export_then_import_stays_locked_with_its_source()
    {
        var (ania, recipe) = await ImportedAsync();

        var file = await ExportAsync(ania, IdOf(recipe));
        file["recipe"]!["sourceUrl"]!.GetValue<string>().ShouldBe(Source);
        file["recipe"]!["importLocked"]!.GetValue<bool>().ShouldBeTrue();

        var response = await ania.PostJsonAsync("/api/v1/recipes/import", file);
        var imported = await ContractAssert.IsJsonAsync(response, HttpStatusCode.Created, "RecipeDetail");

        imported.GetProperty("sourceUrl").GetString().ShouldBe(Source);
        imported.GetProperty("importLocked").GetBoolean().ShouldBeTrue();
        await ContractAssert.IsProblemAsync(await SetVisibilityAsync(ania, IdOf(imported), "public"), HttpStatusCode.Conflict, ErrorCodes.RecipeImportLocked);
    }

    [Fact]
    public async Task An_unlocked_recipe_keeps_the_source_through_export_and_import_unlocked()
    {
        var (ania, recipe) = await ImportedAsync();
        await PutAsync(ania, recipe, body => body["title"] = "Poprawiony");

        var file = await ExportAsync(ania, IdOf(recipe));
        file["recipe"]!["sourceUrl"]!.GetValue<string>().ShouldBe(Source);
        file["recipe"]!.AsObject().ContainsKey("importLocked").ShouldBeFalse();

        var imported = await ContractAssert.IsJsonAsync(await ania.PostJsonAsync("/api/v1/recipes/import", file), HttpStatusCode.Created, "RecipeDetail");
        imported.GetProperty("sourceUrl").GetString().ShouldBe(Source);
        imported.GetProperty("importLocked").GetBoolean().ShouldBeFalse();
    }

    [Fact]
    public async Task An_ordinary_export_has_neither_field()
    {
        var ania = await LoginAsync("ania");
        var recipe = await CreateAsync(ania, Draft());

        var file = await ExportAsync(ania, IdOf(recipe));

        file["recipe"]!.AsObject().ContainsKey("sourceUrl").ShouldBeFalse();
        file["recipe"]!.AsObject().ContainsKey("importLocked").ShouldBeFalse();
    }

    [Fact]
    public async Task A_file_with_a_badly_formed_source_is_refused()
    {
        var (ania, recipe) = await ImportedAsync();
        var file = await ExportAsync(ania, IdOf(recipe));
        file["recipe"]!["sourceUrl"] = "javascript:alert(1)";

        var response = await ania.PostJsonAsync("/api/v1/recipes/import", file);

        await ContractAssert.IsProblemAsync(response, HttpStatusCode.BadRequest, ErrorCodes.ImportInvalidFormat);
    }

    [Fact]
    public async Task A_locked_file_as_variants_is_400_and_creates_nothing()
    {
        var (ania, recipe) = await ImportedAsync();
        var file = await ExportAsync(ania, IdOf(recipe));
        var target = await CreateAsync(ania, Draft("Cel"));

        var response = await ania.PostJsonAsync($"/api/v1/recipes/{IdOf(target)}/variants/import", file);

        await ContractAssert.IsProblemAsync(response, HttpStatusCode.BadRequest, ErrorCodes.ImportLockedSource);
        await using var db = Factory.CreateDbContext();
        (await db.Variants.CountAsync(Ct)).ShouldBe(0);
    }

    [Fact]
    public async Task An_unlocked_file_as_variants_is_fine()
    {
        var (ania, recipe) = await ImportedAsync();
        await PutAsync(ania, recipe, body => body["ingredients"] = new[] { Ingredient(Sugar, 10, "g") });
        var file = await ExportAsync(ania, IdOf(recipe));
        var target = await CreateAsync(ania, Draft("Cel"));

        var response = await ania.PostJsonAsync($"/api/v1/recipes/{IdOf(target)}/variants/import", file);

        await ContractAssert.IsJsonAsync(response, HttpStatusCode.Created, "VariantImportResult");
    }
}
