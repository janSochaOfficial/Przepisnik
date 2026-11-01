using System.Net;
using Microsoft.AspNetCore.Mvc.Testing;
using RecipesList.IntegrationTests.Infrastructure;

namespace RecipesList.IntegrationTests.Limits;

/// <summary>Audit S4/S5: the per-user write limit, the shared-catalog creation limit and the split auth policies.</summary>
public sealed class WriteRateLimitTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private const string SomeId = "00000000-0000-0000-0000-000000000001";

    private WebApplicationFactory<Program> Limited(params (string Key, string Value)[] settings) =>
        factory.WithWebHostBuilder(b =>
        {
            foreach (var (key, value) in settings)
            {
                b.UseSetting($"RateLimiting:{key}", value);
            }
        });

    [Fact]
    public async Task Writes_PastTheLimit_Return429_AndReadsAreNotCounted()
    {
        using var web = Limited(("WritesPerMinute", "3"));
        using var client = ApiClients.Create(web);
        await client.LoginAsync("pisarz");

        for (var i = 0; i < 10; i++)
        {
            (await client.GetAsync("/api/v1/me")).StatusCode.ShouldBe(HttpStatusCode.OK);
        }

        foreach (var method in new[] { "POST", "PUT", "PATCH" })
        {
            (await Send(client, method)).StatusCode.ShouldNotBe(HttpStatusCode.TooManyRequests);
        }

        await ContractAssert.IsProblemAsync(await Send(client, "DELETE"), HttpStatusCode.TooManyRequests, "rate_limited");
        (await client.GetAsync("/api/v1/me")).StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Writes_AreCountedPerUser()
    {
        using var web = Limited(("WritesPerMinute", "2"));
        using var first = ApiClients.Create(web);
        using var second = ApiClients.Create(web);
        await first.LoginAsync("pierwszy");
        await second.LoginAsync("drugi");

        (await Send(first, "POST")).StatusCode.ShouldNotBe(HttpStatusCode.TooManyRequests);
        (await Send(first, "POST")).StatusCode.ShouldNotBe(HttpStatusCode.TooManyRequests);
        await ContractAssert.IsProblemAsync(await Send(first, "POST"), HttpStatusCode.TooManyRequests, "rate_limited");

        (await Send(second, "POST")).StatusCode.ShouldNotBe(HttpStatusCode.TooManyRequests);
    }

    [Theory]
    [InlineData("/api/v1/products")]
    [InlineData("/api/v1/tags")]
    [InlineData("/api/v1/utensils")]
    public async Task CatalogCreation_PastItsOwnLimit_Returns429(string path)
    {
        using var web = Limited(("CatalogCreatePerMinute", "2"));
        using var client = ApiClients.Create(web);
        using var other = ApiClients.Create(web);
        await client.LoginAsync("katalog");
        await other.LoginAsync("inny");

        (await client.PostJsonAsync(path, new { })).StatusCode.ShouldNotBe(HttpStatusCode.TooManyRequests);
        (await client.PostJsonAsync(path, new { })).StatusCode.ShouldNotBe(HttpStatusCode.TooManyRequests);
        await ContractAssert.IsProblemAsync(await client.PostJsonAsync(path, new { }), HttpStatusCode.TooManyRequests, "rate_limited");

        (await other.PostJsonAsync(path, new { })).StatusCode.ShouldNotBe(HttpStatusCode.TooManyRequests);
    }

    [Fact]
    public async Task AuthConfig_HasItsOwnLimit_AndDoesNotUseUpLogins()
    {
        using var web = Limited(("AuthPerMinute", "2"), ("AuthConfigPerMinute", "3"));
        using var client = ApiClients.Create(web);
        client.EnableCsrfHeader();

        for (var i = 0; i < 3; i++)
        {
            (await client.GetAsync("/api/v1/auth/config")).StatusCode.ShouldBe(HttpStatusCode.OK);
        }

        await ContractAssert.IsProblemAsync(await client.GetAsync("/api/v1/auth/config"), HttpStatusCode.TooManyRequests, "rate_limited");

        // The login budget is untouched: two attempts still pass the limiter (the token is bad, so 401).
        (await client.PostJsonAsync("/api/v1/auth/google", new { idToken = "bad" })).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        (await client.PostJsonAsync("/api/v1/auth/google", new { idToken = "bad" })).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        (await client.PostJsonAsync("/api/v1/auth/google", new { idToken = "bad" })).StatusCode.ShouldBe(HttpStatusCode.TooManyRequests);
    }

    [Fact]
    public async Task Logout_StillWorks_WhenTheLoginLimitIsUsedUp()
    {
        using var web = Limited(("AuthPerMinute", "1"));
        using var client = ApiClients.Create(web);
        await client.LoginAsync("wylogowany");

        // dev-login used the only login permit; a second login attempt is refused.
        (await client.PostJsonAsync("/api/v1/auth/dev-login", new { email = "x@test.local", nickname = "x" }))
            .StatusCode.ShouldBe(HttpStatusCode.TooManyRequests);

        (await client.PostJsonAsync("/api/v1/auth/logout", null)).IsSuccessStatusCode.ShouldBeTrue();
    }

    // Bodies the endpoints reject, so nothing is written, but the limiter still counts the request.
    private static Task<HttpResponseMessage> Send(ApiClient client, string method) => method switch
    {
        "POST" => client.PostJsonAsync("/api/v1/recipes", new { }),
        "PUT" => client.PutJsonAsync("/api/v1/me/settings", new { }),
        "PATCH" => client.PatchJsonAsync($"/api/v1/recipes/{SomeId}", new { }),
        _ => client.Http.DeleteAsync($"/api/v1/recipes/{SomeId}", TestContext.Current.CancellationToken),
    };
}
