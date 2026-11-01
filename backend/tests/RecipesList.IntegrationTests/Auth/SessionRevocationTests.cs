using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using RecipesList.IntegrationTests.Infrastructure;

namespace RecipesList.IntegrationTests.Auth;

/// <summary>Logout ends all of a user's sessions (PROJECT D-53, TECHNICAL §3.5).</summary>
public sealed class SessionRevocationTests(ApiFactory factory) : IClassFixture<ApiFactory>, IAsyncLifetime
{
    private const string Me = "/api/v1/me";
    private const string Logout = "/api/v1/auth/logout";

    public async ValueTask InitializeAsync() => await factory.ResetDatabaseAsync();

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    [Fact]
    public async Task Logout_CookieSavedBefore_Returns401()
    {
        var cookie = await LoginAsync("ania");
        (await GetAsync(Me, cookie)).StatusCode.ShouldBe(HttpStatusCode.OK);

        (await LogoutAsync(cookie)).StatusCode.ShouldBe(HttpStatusCode.NoContent);

        await ContractAssert.IsProblemAsync(await GetAsync(Me, cookie), HttpStatusCode.Unauthorized, "auth.required");
    }

    /// <summary>Signs in on a new "device" and returns its cookie as <c>name=value</c>.</summary>
    private async Task<string> LoginAsync(string nickname)
    {
        using var http = RawClient();
        var response = await http.PostAsJsonAsync(
            "/api/v1/auth/dev-login",
            new { email = $"{nickname}@test.local", nickname },
            TestContext.Current.CancellationToken);
        response.EnsureSuccessStatusCode();
        return CookieOf(response);
    }

    private async Task<HttpResponseMessage> LogoutAsync(string cookie)
    {
        using var http = RawClient(cookie);
        return await http.PostAsync(Logout, content: null, TestContext.Current.CancellationToken);
    }

    private async Task<HttpResponseMessage> GetAsync(string path, string cookie)
    {
        using var http = RawClient(cookie);
        return await http.GetAsync(path, TestContext.Current.CancellationToken);
    }

    /// <summary>The <c>name=value</c> part of the response's session cookie.</summary>
    private static string CookieOf(HttpResponseMessage response) =>
        response.Headers.GetValues("Set-Cookie").Single().Split(';')[0];

    /// <summary>A client without a cookie jar: a test decides which saved cookie each request carries.</summary>
    private HttpClient RawClient(string? cookie = null)
    {
        var http = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"),
            HandleCookies = false,
            AllowAutoRedirect = false,
        });
        http.DefaultRequestHeaders.Add(ApiClient.CsrfHeader, ApiClient.CsrfValue);
        if (cookie is not null)
        {
            http.DefaultRequestHeaders.Add("Cookie", cookie);
        }

        return http;
    }
}
