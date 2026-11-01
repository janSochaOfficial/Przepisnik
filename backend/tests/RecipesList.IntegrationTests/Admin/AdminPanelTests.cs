using System.Net;
using System.Text.Json;
using RecipesList.Core.Catalog;
using RecipesList.IntegrationTests.Infrastructure;
using RecipesList.IntegrationTests.Units;

namespace RecipesList.IntegrationTests.Admin;

/// <summary>Granting admin and the admin lists (PROJECT §2.1, D-46; API.md §1, §2.1).</summary>
public sealed class AdminPanelTests(ApiFactory factory) : UnitTestBase(factory)
{
    private static string GrantPath(Guid id) => $"/api/v1/admin/users/{id}/admin";

    private static async Task GrantAsync(ApiClient admin, Guid id) =>
        await ContractAssert.IsJsonAsync(await admin.PutJsonAsync(GrantPath(id), null), HttpStatusCode.OK, "AdminUser");

    private static async Task<bool> IsAdminAsync(ApiClient client)
    {
        var me = await ContractAssert.IsJsonAsync(await client.GetAsync("/api/v1/me"), HttpStatusCode.OK, "Me");
        return me.GetProperty("isAdmin").GetBoolean();
    }

    private static string[] Nicknames(JsonElement page) =>
        [.. page.GetProperty("items").EnumerateArray().Select(e => e.GetProperty("nickname").GetString()!)];

    [Fact]
    public async Task Grant_WorksOnTheTargetsExistingSession_WithoutANewLogin()
    {
        using var admin = await LoginAdminAsync();
        using var ania = await LoginAsync("ania");
        var product = await AddProductAsync("Lubczyk");

        // Before the grant, the session is an ordinary one.
        await ContractAssert.IsProblemAsync(
            await ania.PutJsonAsync($"/api/v1/admin/products/{product}", ProductBody("Lubczyk")), HttpStatusCode.Forbidden, "admin.required");

        await GrantAsync(admin, ania.UserId);

        (await IsAdminAsync(ania)).ShouldBeTrue();
        await ContractAssert.IsJsonAsync(
            await ania.PutJsonAsync($"/api/v1/admin/products/{product}", ProductBody("Lubczyk ogrodowy")), HttpStatusCode.OK, "ProductRef");
        var created = await ContractAssert.IsJsonAsync(
            await ania.PostJsonAsync("/api/v1/products", ProductBody("Kozieradka")), HttpStatusCode.Created, "ProductRef");
        created.GetProperty("isVerified").GetBoolean().ShouldBeTrue();
        await ContractAssert.IsJsonAsync(await ania.GetAsync("/api/v1/admin/users"), HttpStatusCode.OK, "PagedAdminUser");
    }

    [Fact]
    public async Task Grant_SurvivesLaterLogins()
    {
        using var admin = await LoginAdminAsync();
        using var ania = await LoginAsync("ania");
        await GrantAsync(admin, ania.UserId);

        using var again = await LoginAsync("ania");

        again.Me.GetProperty("isAdmin").GetBoolean().ShouldBeTrue();
        (await IsAdminAsync(again)).ShouldBeTrue();
        (await IsAdminAsync(ania)).ShouldBeTrue();
    }

    [Fact]
    public async Task ConfiguredAdmin_RemovedFromConfigWithoutAGrant_LosesAdminAtNextLogin()
    {
        using var boss = await LoginAdminAsync();

        // The factory without Admin:Emails is the same database after the email was removed from the configuration.
        using var after = await LoginAsync(AdminNickname);

        after.Me.GetProperty("isAdmin").GetBoolean().ShouldBeFalse();
        await ContractAssert.IsProblemAsync(await after.GetAsync("/api/v1/admin/users"), HttpStatusCode.Forbidden, "admin.required");

        // Every session of the user agrees with /me from then on.
        (await IsAdminAsync(boss)).ShouldBeFalse();
        await ContractAssert.IsProblemAsync(await boss.GetAsync("/api/v1/admin/users"), HttpStatusCode.Forbidden, "admin.required");
    }

    [Fact]
    public async Task ConfiguredAdmin_RemovedFromConfigWithAGrant_KeepsAdmin()
    {
        using var boss = await LoginAdminAsync();
        await GrantAsync(boss, boss.UserId);

        using var after = await LoginAsync(AdminNickname);

        after.Me.GetProperty("isAdmin").GetBoolean().ShouldBeTrue();
    }

    [Fact]
    public async Task Grant_IsIdempotent_AndNeverCarriesAnEmail()
    {
        using var admin = await LoginAdminAsync();
        using var ania = await LoginAsync("ania");

        var first = await admin.PutJsonAsync(GrantPath(ania.UserId), null);
        var body = await ContractAssert.IsJsonAsync(first, HttpStatusCode.OK, "AdminUser");
        var second = await ContractAssert.IsJsonAsync(await admin.PutJsonAsync(GrantPath(ania.UserId), null), HttpStatusCode.OK, "AdminUser");

        body.GetProperty("isAdmin").GetBoolean().ShouldBeTrue();
        second.GetProperty("id").GetGuid().ShouldBe(ania.UserId);
        second.GetProperty("nickname").GetString().ShouldBe("ania");
        (await first.Content.ReadAsStringAsync(TestContext.Current.CancellationToken)).ShouldNotContain("email", Case.Insensitive);
    }

    [Fact]
    public async Task Grant_UnknownOrNotOnboardedUser_Is404()
    {
        using var admin = await LoginAdminAsync();
        using var pending = Factory.CreateApiClient();
        await pending.LoginAsync("niedokonczony", onboarded: false);

        await ContractAssert.IsProblemAsync(await admin.PutJsonAsync(GrantPath(Guid.NewGuid()), null), HttpStatusCode.NotFound, "user.not_found");
        await ContractAssert.IsProblemAsync(await admin.PutJsonAsync(GrantPath(pending.UserId), null), HttpStatusCode.NotFound, "user.not_found");
    }

    [Fact]
    public async Task Users_ListOnboardedOnly_ByNickname_WithSearchAndPaging()
    {
        using var admin = await LoginAdminAsync();
        using var zosia = await LoginAsync("zosia");
        using var ania = await LoginAsync("ania");
        using var anita = await LoginAsync("Anita");
        using var pending = Factory.CreateApiClient();
        await pending.LoginAsync("niedokonczony", onboarded: false);

        var response = await admin.GetAsync("/api/v1/admin/users");
        var all = await ContractAssert.IsJsonAsync(response, HttpStatusCode.OK, "PagedAdminUser");
        Nicknames(all).ShouldBe(["ania", "Anita", AdminNickname, "zosia"]);
        all.GetProperty("totalCount").GetInt32().ShouldBe(4);
        all.GetProperty("items")[2].GetProperty("isAdmin").GetBoolean().ShouldBeTrue();
        all.GetProperty("items")[0].GetProperty("isAdmin").GetBoolean().ShouldBeFalse();
        (await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken)).ShouldNotContain("email", Case.Insensitive);

        var found = await ContractAssert.IsJsonAsync(await admin.GetAsync("/api/v1/admin/users?q=AN"), HttpStatusCode.OK, "PagedAdminUser");
        Nicknames(found).ShouldBe(["ania", "Anita"]);

        var page = await ContractAssert.IsJsonAsync(await admin.GetAsync("/api/v1/admin/users?page=2&pageSize=3"), HttpStatusCode.OK, "PagedAdminUser");
        Nicknames(page).ShouldBe(["zosia"]);
        page.GetProperty("page").GetInt32().ShouldBe(2);
        page.GetProperty("pageSize").GetInt32().ShouldBe(3);
        page.GetProperty("totalCount").GetInt32().ShouldBe(4);

        await ContractAssert.IsProblemAsync(await admin.GetAsync("/api/v1/admin/users?page=0"), HttpStatusCode.BadRequest, "validation.failed");
        await ContractAssert.IsProblemAsync(await admin.GetAsync("/api/v1/admin/units?pageSize=101"), HttpStatusCode.BadRequest, "validation.failed");
    }

    [Fact]
    public async Task Units_ListEveryScope_WithTheProductName()
    {
        var tomatoes = await AddFoodAsync("Pomidory krojone", MeasureKind.Mass);
        using var admin = await LoginAdminAsync();
        await CreateUnitAsync(admin, UnitBody("puszka", CanForms, tomatoes, 400, "g"));
        await CreateUnitAsync(admin, UnitBody("filiżanka", CupForms, null, 150, "ml"));

        var page = await ContractAssert.IsJsonAsync(await admin.GetAsync("/api/v1/admin/units"), HttpStatusCode.OK, "PagedAdminUnit");

        page.GetProperty("totalCount").GetInt32().ShouldBe(2);
        var cup = page.GetProperty("items")[0];
        cup.GetProperty("name").GetString().ShouldBe("filiżanka");
        cup.GetProperty("productId").ValueKind.ShouldBe(JsonValueKind.Null);
        cup.GetProperty("productName").ValueKind.ShouldBe(JsonValueKind.Null);
        var can = page.GetProperty("items")[1];
        can.GetProperty("productId").GetGuid().ShouldBe(tomatoes);
        can.GetProperty("productName").GetString().ShouldBe("Pomidory krojone");
        can.GetProperty("equals").GetProperty("value").GetDecimal().ShouldBe(400m);
        can.GetProperty("equals").GetProperty("unit").GetString().ShouldBe("g");

        var byName = await ContractAssert.IsJsonAsync(await admin.GetAsync("/api/v1/admin/units?q=PUSZ"), HttpStatusCode.OK, "PagedAdminUnit");
        byName.GetProperty("totalCount").GetInt32().ShouldBe(1);
        var byProduct = await ContractAssert.IsJsonAsync(await admin.GetAsync("/api/v1/admin/units?q=pomidory"), HttpStatusCode.OK, "PagedAdminUnit");
        byProduct.GetProperty("items")[0].GetProperty("name").GetString().ShouldBe("puszka");
    }

    /// <summary>The prefilled definition must not count as an amount change, or a renamed unit in use would be refused.</summary>
    [Theory]
    [InlineData(MeasureKind.Mass, "glass", 1)]
    [InlineData(MeasureKind.Volume, "l", 0.33)]
    [InlineData(MeasureKind.Count, "piece", 3)]
    public async Task Units_PrefilledEquals_RoundTripsWithoutChangingTheAmount(MeasureKind kind, string unit, double value)
    {
        var product = await AddFoodAsync("Produkt", kind, gramsPerMl: kind == MeasureKind.Mass ? 0.9m : null);
        using var admin = await LoginAdminAsync();
        var created = await CreateUnitAsync(admin, UnitBody("kubek", CanForms, product, (decimal)value, unit));

        var row = (await ContractAssert.IsJsonAsync(await admin.GetAsync("/api/v1/admin/units"), HttpStatusCode.OK, "PagedAdminUnit"))
            .GetProperty("items")[0];
        var equals = row.GetProperty("equals");
        var body = UnitBody("kubeczek", CanForms, product, equals.GetProperty("value").GetDecimal(), equals.GetProperty("unit").GetString()!);

        var saved = await ContractAssert.IsJsonAsync(
            await admin.PutJsonAsync($"/api/v1/admin/units/{row.GetProperty("id").GetGuid()}", body), HttpStatusCode.OK, "CustomUnitRef");

        saved.GetProperty("name").GetString().ShouldBe("kubeczek");
        saved.GetProperty("amount").GetDecimal().ShouldBe(created.GetProperty("amount").GetDecimal());
    }

    [Theory]
    [InlineData("GET", "/api/v1/admin/users")]
    [InlineData("PUT", "/api/v1/admin/users/00000000-0000-7000-8000-000000000001/admin")]
    [InlineData("GET", "/api/v1/admin/units")]
    public async Task NewEndpoints_Are403ForUsers_And401Anonymous(string method, string path)
    {
        using var ania = await LoginAsync("ania");
        using var anonymous = Factory.CreateApiClient();
        anonymous.EnableCsrfHeader();

        var asUser = method == "GET" ? await ania.GetAsync(path) : await ania.PutJsonAsync(path, null);
        var asNobody = method == "GET" ? await anonymous.GetAsync(path) : await anonymous.PutJsonAsync(path, null);

        await ContractAssert.IsProblemAsync(asUser, HttpStatusCode.Forbidden, "admin.required");
        await ContractAssert.IsProblemAsync(asNobody, HttpStatusCode.Unauthorized, "auth.required");
    }
}
