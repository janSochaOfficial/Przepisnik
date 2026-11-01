using System.Net;
using RecipesList.IntegrationTests.Infrastructure;
using RecipesList.IntegrationTests.Units;

namespace RecipesList.IntegrationTests.Limits;

/// <summary>D-51 / audit B3, D1: every paged list refuses a page that would overflow the offset.</summary>
public sealed class PagingLimitTests(ApiFactory factory) : UnitTestBase(factory)
{
    [Theory]
    [InlineData("/api/v1/recipes")]
    [InlineData("/api/v1/favorites")]
    [InlineData("/api/v1/variants?author=me")]
    [InlineData("/api/v1/admin/users")]
    [InlineData("/api/v1/admin/units")]
    public async Task HugePage_Returns400_AndTheLastAllowedPageIsEmpty(string path)
    {
        using var admin = await LoginAdminAsync();
        var separator = path.Contains('?', StringComparison.Ordinal) ? "&" : "?";

        foreach (var page in new[] { 30_000_000, 1_000_001, int.MaxValue })
        {
            var problem = await ContractAssert.IsProblemAsync(
                await admin.GetAsync($"{path}{separator}page={page}"), HttpStatusCode.BadRequest, "validation.failed");
            problem.GetProperty("errors").GetProperty("page")[0].GetString().ShouldBe("out_of_range");
        }

        var last = await admin.GetAsync($"{path}{separator}page=1000000&pageSize=100");
        last.StatusCode.ShouldBe(HttpStatusCode.OK, await last.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        (await ApiClient.ReadJsonAsync(last)).GetProperty("items").GetArrayLength().ShouldBe(0);
    }

    [Theory]
    [InlineData("/api/v1/recipes")]
    [InlineData("/api/v1/favorites")]
    [InlineData("/api/v1/variants?author=me")]
    [InlineData("/api/v1/admin/users")]
    [InlineData("/api/v1/admin/units")]
    public async Task PageSizeOutsideTheRange_Returns400(string path)
    {
        using var admin = await LoginAdminAsync();
        var separator = path.Contains('?', StringComparison.Ordinal) ? "&" : "?";

        foreach (var size in new[] { 0, 101, -1 })
        {
            var problem = await ContractAssert.IsProblemAsync(
                await admin.GetAsync($"{path}{separator}pageSize={size}"), HttpStatusCode.BadRequest, "validation.failed");
            problem.GetProperty("errors").GetProperty("pageSize")[0].GetString().ShouldBe("out_of_range");
        }

        var zero = await ContractAssert.IsProblemAsync(
            await admin.GetAsync($"{path}{separator}page=0"), HttpStatusCode.BadRequest, "validation.failed");
        zero.GetProperty("errors").GetProperty("page")[0].GetString().ShouldBe("out_of_range");
    }
}
