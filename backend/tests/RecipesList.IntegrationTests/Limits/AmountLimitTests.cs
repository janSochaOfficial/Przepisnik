using System.Net;
using RecipesList.Core.Fridges;
using RecipesList.Core.ShoppingLists;
using RecipesList.IntegrationTests.Fridges;
using RecipesList.IntegrationTests.Infrastructure;

namespace RecipesList.IntegrationTests.Limits;

/// <summary>D-51: one limit for entered amounts (1 000 000), and old oversized rows stay readable (audit B1, B2).</summary>
public sealed class AmountLimitTests(ApiFactory factory) : FridgeTestBase(factory)
{
    private const decimal Limit = 1_000_000m;

    private static string ShoppingPath(Guid fridgeId) => $"/api/v1/fridges/{fridgeId}/shopping-list/items";

    private static object Amount(Guid productId, decimal amount) =>
        new { items = new[] { new { productId = (Guid?)productId, text = (string?)null, amount = (decimal?)amount } } };

    private static object Kilograms(Guid productId, decimal value) =>
        new { items = new[] { new { productId = (Guid?)productId, quantity = new { value, unit = "kg" } } } };

    [Fact]
    public async Task FridgeItem_PackageAmountAboveTheLimit_Returns400AndStoresNothing()
    {
        using var anna = await LoginAsync("anna");
        var fridgeId = await DefaultFridgeAsync(anna);

        var problem = await ContractAssert.IsProblemAsync(
            await anna.PostJsonAsync($"/api/v1/fridges/{fridgeId}/items", new { productId = Flour, packageAmount = 1e27m, remainingPercent = 100, note = (string?)null }),
            HttpStatusCode.BadRequest,
            "validation.failed");

        problem.GetProperty("errors").GetProperty("packageAmount")[0].GetString().ShouldBe("too_large");
        (await ItemsAsync(anna, fridgeId)).GetArrayLength().ShouldBe(0);
    }

    [Fact]
    public async Task FridgeItem_TheLimitItselfIsAccepted_OneMoreIsNot()
    {
        using var anna = await LoginAsync("anna");
        var fridgeId = await DefaultFridgeAsync(anna);

        var item = await AddItemAsync(anna, fridgeId, Flour, Limit);
        item.GetProperty("remainingAmount").GetDecimal().ShouldBe(Limit);

        await ContractAssert.IsProblemAsync(
            await anna.PostJsonAsync($"/api/v1/fridges/{fridgeId}/items", new { productId = Flour, packageAmount = Limit + 0.01m, remainingPercent = 100, note = (string?)null }),
            HttpStatusCode.BadRequest,
            "validation.failed");
    }

    [Fact]
    public async Task FridgeItem_BulkAndUpdateAboveTheLimit_Return400()
    {
        using var anna = await LoginAsync("anna");
        var fridgeId = await DefaultFridgeAsync(anna);
        var item = await AddItemAsync(anna, fridgeId, Flour, 500m);

        var bulk = await ContractAssert.IsProblemAsync(
            await anna.PostJsonAsync($"/api/v1/fridges/{fridgeId}/items/bulk", new { item = new { productId = Flour, packageAmount = 1e27m, remainingPercent = 100 }, count = 2 }),
            HttpStatusCode.BadRequest,
            "validation.failed");
        bulk.GetProperty("errors").GetProperty("packageAmount")[0].GetString().ShouldBe("too_large");

        var put = await anna.PutJsonAsync(
            $"/api/v1/fridges/{fridgeId}/items/{item.GetProperty("id").GetGuid()}",
            new { productId = Flour, packageAmount = 1e27m, remainingPercent = 100, note = (string?)null, version = item.GetProperty("version").GetUInt32() });
        await ContractAssert.IsProblemAsync(put, HttpStatusCode.BadRequest, "validation.failed");
        (await ItemsAsync(anna, fridgeId)).GetArrayLength().ShouldBe(1);
    }

    [Fact]
    public async Task OversizedFridgeRowFromOldData_DoesNotBreakTheListOrADeduction_AndCanBeDeleted()
    {
        using var anna = await LoginAsync("anna");
        var fridgeId = await DefaultFridgeAsync(anna);
        await AddItemAsync(anna, fridgeId, Milk, 1000m);
        Guid hugeId;
        await using (var db = Factory.CreateDbContext())
        {
            var huge = new FridgeItem
            {
                FridgeId = fridgeId,
                ProductId = Flour,
                PackageAmount = 7e28m,
                RemainingPercent = 100m,
                AddedById = anna.UserId,
                CreatedAt = TestData.Now,
                UpdatedAt = TestData.Now,
            };
            db.FridgeItems.Add(huge);
            await db.SaveChangesAsync(TestContext.Current.CancellationToken);
            hugeId = huge.Id;
        }

        var items = await ItemsAsync(anna, fridgeId);
        items.GetArrayLength().ShouldBe(2);
        var row = items.EnumerateArray().Single(i => i.GetProperty("id").GetGuid() == hugeId);
        row.GetProperty("remainingAmount").GetDecimal().ShouldBe(7e28m);

        var deduction = await anna.PostJsonAsync(
            $"/api/v1/fridges/{fridgeId}/deductions",
            new { recipeId = (Guid?)null, variantId = (Guid?)null, lines = new[] { new { productId = Flour, amount = 100m } } });
        deduction.StatusCode.ShouldBe(HttpStatusCode.Created, await deduction.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));

        (await anna.DeleteAsync($"/api/v1/fridges/{fridgeId}/items/{hugeId}")).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        (await ItemsAsync(anna, fridgeId)).GetArrayLength().ShouldBe(1);
    }

    [Fact]
    public async Task OversizedShoppingRowFromOldData_DoesNotBreakTheListOrAMerge()
    {
        using var anna = await LoginAsync("anna");
        var fridgeId = await DefaultFridgeAsync(anna);
        await using (var db = Factory.CreateDbContext())
        {
            db.ShoppingListItems.Add(new ShoppingListItem
            {
                FridgeId = fridgeId,
                ProductId = Flour,
                Amount = 7e28m,
                AddedById = anna.UserId,
                CreatedAt = TestData.Now,
            });
            await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        var added = await anna.PostJsonAsync(ShoppingPath(fridgeId), Amount(Flour, 500m));
        added.StatusCode.ShouldBe(HttpStatusCode.OK, await added.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        var list = await ApiClient.ReadJsonAsync(await anna.GetAsync($"/api/v1/fridges/{fridgeId}/shopping-list"));
        list.GetArrayLength().ShouldBe(2);
    }

    [Fact]
    public async Task Shopping_AmountOrQuantityAboveTheLimit_Returns400()
    {
        using var anna = await LoginAsync("anna");
        var fridgeId = await DefaultFridgeAsync(anna);
        var path = ShoppingPath(fridgeId);

        var amount = await ContractAssert.IsProblemAsync(
            await anna.PostJsonAsync(path, Amount(Flour, Limit + 1)), HttpStatusCode.BadRequest, "validation.failed");
        amount.GetProperty("errors").GetProperty("items[0].amount")[0].GetString().ShouldBe("too_large");

        var quantity = await ContractAssert.IsProblemAsync(
            await anna.PostJsonAsync(path, Kilograms(Flour, 1e24m)), HttpStatusCode.BadRequest, "validation.failed");
        quantity.GetProperty("errors").GetProperty("items[0].quantity.value")[0].GetString().ShouldBe("too_large");

        var list = await ApiClient.ReadJsonAsync(await anna.GetAsync($"/api/v1/fridges/{fridgeId}/shopping-list"));
        list.GetArrayLength().ShouldBe(0);

        var ok = await anna.PostJsonAsync(path, Amount(Flour, Limit));
        ok.StatusCode.ShouldBe(HttpStatusCode.OK, await ok.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Shopping_PatchAboveTheLimit_Returns400()
    {
        using var anna = await LoginAsync("anna");
        var fridgeId = await DefaultFridgeAsync(anna);
        var path = ShoppingPath(fridgeId);
        var created = await ApiClient.ReadJsonAsync(await anna.PostJsonAsync(path, Amount(Flour, 5m)));
        var entry = created[0];

        var problem = await ContractAssert.IsProblemAsync(
            await anna.PatchJsonAsync($"{path}/{entry.GetProperty("id").GetGuid()}", new { version = entry.GetProperty("version").GetUInt32(), amount = 1e27m }),
            HttpStatusCode.BadRequest,
            "validation.failed");
        problem.GetProperty("errors").GetProperty("amount")[0].GetString().ShouldBe("too_large");
    }

    [Fact]
    public async Task Shopping_MergePastTheLimit_KeepsASeparateRow()
    {
        using var anna = await LoginAsync("anna");
        var fridgeId = await DefaultFridgeAsync(anna);
        var path = ShoppingPath(fridgeId);

        for (var i = 0; i < 2; i++)
        {
            var response = await anna.PostJsonAsync(path, Amount(Flour, Limit));
            response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        }

        var list = await ApiClient.ReadJsonAsync(await anna.GetAsync($"/api/v1/fridges/{fridgeId}/shopping-list"));
        list.GetArrayLength().ShouldBe(2);
        list.EnumerateArray().ShouldAllBe(e => e.GetProperty("amount").GetDecimal() == Limit);
    }

    [Fact]
    public async Task Shopping_MergeOfKilogramsPastTheLimit_KeepsASeparateRow()
    {
        using var anna = await LoginAsync("anna");
        var fridgeId = await DefaultFridgeAsync(anna);
        var path = ShoppingPath(fridgeId);

        for (var i = 0; i < 2; i++)
        {
            var response = await anna.PostJsonAsync(path, Kilograms(Flour, Limit));
            response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        }

        var list = await ApiClient.ReadJsonAsync(await anna.GetAsync($"/api/v1/fridges/{fridgeId}/shopping-list"));
        list.GetArrayLength().ShouldBe(2);
    }

    [Fact]
    public async Task Recipe_QuantityAboveTheLimit_Returns400_AndTheLimitItselfIsAccepted()
    {
        using var anna = await LoginAsync("anna");

        Dictionary<string, object?> Body(decimal value) => new()
        {
            ["title"] = "Chleb",
            ["description"] = null,
            ["coverImageId"] = null,
            ["prepMinutes"] = null,
            ["cookMinutes"] = null,
            ["tagIds"] = Array.Empty<Guid>(),
            ["utensilIds"] = Array.Empty<Guid>(),
            ["ingredients"] = new object[] { new { id = (Guid?)null, productId = Flour, quantity = new { value, unit = "kg" }, note = (string?)null, optional = false } },
            ["prepSteps"] = Array.Empty<object>(),
            ["instructionSteps"] = new object[] { new { id = (Guid?)null, blocks = new object[] { new { type = "text", text = "Piec." } } } },
            ["visibility"] = "public",
        };

        var problem = await ContractAssert.IsProblemAsync(
            await anna.PostJsonAsync("/api/v1/recipes", Body(1e24m)), HttpStatusCode.BadRequest, "validation.failed");
        problem.GetProperty("errors").GetProperty("ingredients[0].quantity.value")[0].GetString().ShouldBe("too_large");

        var ok = await anna.PostJsonAsync("/api/v1/recipes", Body(Limit));
        ok.StatusCode.ShouldBe(HttpStatusCode.Created, await ok.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
    }
}
