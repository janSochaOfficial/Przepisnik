using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using RecipesList.Api.Auth;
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

    [Fact]
    public async Task Logout_TwoDevices_EndsBoth()
    {
        var phone = await LoginAsync("bartek");
        var laptop = await LoginAsync("bartek");
        (await GetAsync(Me, phone)).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await GetAsync(Me, laptop)).StatusCode.ShouldBe(HttpStatusCode.OK);

        (await LogoutAsync(phone)).StatusCode.ShouldBe(HttpStatusCode.NoContent);

        (await GetAsync(Me, phone)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        (await GetAsync(Me, laptop)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Logout_OtherUser_KeepsTheirSession()
    {
        var mine = await LoginAsync("celina");
        var theirs = await LoginAsync("dawid");

        (await LogoutAsync(mine)).StatusCode.ShouldBe(HttpStatusCode.NoContent);

        (await GetAsync(Me, theirs)).StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Login_AfterLogout_Works_AndTheOldCookieStaysEnded()
    {
        var old = await LoginAsync("ewa");
        (await GetAsync(Me, old)).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await LogoutAsync(old)).StatusCode.ShouldBe(HttpStatusCode.NoContent);

        var fresh = await LoginAsync("ewa");

        (await GetAsync(Me, fresh)).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await GetAsync(Me, old)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Logout_Anonymous_Returns401()
    {
        using var http = RawClient();

        var response = await http.PostAsync(Logout, content: null, TestContext.Current.CancellationToken);

        await ContractAssert.IsProblemAsync(response, HttpStatusCode.Unauthorized, "auth.required");
    }

    [Fact]
    public async Task EndedCookie_IsClearedInTheResponse()
    {
        var cookie = await LoginAsync("filip");
        (await LogoutAsync(cookie)).StatusCode.ShouldBe(HttpStatusCode.NoContent);

        var response = await GetAsync(Me, cookie);

        response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        var cleared = response.Headers.GetValues("Set-Cookie").Single();
        cleared.ShouldStartWith(cookie.Split('=')[0] + "=;");
        cleared.ShouldContain("expires=Thu, 01 Jan 1970", Case.Insensitive);
    }

    [Fact]
    public async Task EndedCookie_OnAPublicEndpoint_IsAnonymousNotAnError()
    {
        var cookie = await LoginAsync("gosia");
        (await LogoutAsync(cookie)).StatusCode.ShouldBe(HttpStatusCode.NoContent);

        (await GetAsync("/api/v1/auth/config", cookie)).StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task CookieWithoutTheVersionClaim_Returns401()
    {
        var userId = await UserIdAsync(await LoginAsync("henryk"));

        var legacy = ForgeCookie(new Claim(AppClaims.UserId, userId.ToString()), new Claim(AppClaims.Onboarded, "true"));

        await ContractAssert.IsProblemAsync(await GetAsync(Me, legacy), HttpStatusCode.Unauthorized, "auth.required");
    }

    [Fact]
    public async Task ForgedCookieWithTheCurrentVersion_IsAccepted_SoTheOtherForgedCookieTestsMeanSomething()
    {
        var userId = await UserIdAsync(await LoginAsync("iga"));

        var cookie = ForgeCookie(new Claim(AppClaims.UserId, userId.ToString()), new Claim(AppClaims.SessionVersion, "0"));

        (await GetAsync(Me, cookie)).StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task DeletedUser_Returns401()
    {
        var cookie = await LoginAsync("janek");
        var userId = await UserIdAsync(cookie);

        await DeleteUserAsync(userId);
        EvictCache(userId); // What the 30-second lifetime does on its own.

        await ContractAssert.IsProblemAsync(await GetAsync(Me, cookie), HttpStatusCode.Unauthorized, "auth.required");
    }

    [Fact]
    public async Task SlidingRenewal_KeepsTheSession_AndLogoutEndsTheRenewedCookie()
    {
        var clock = factory.UseFakeClock();
        var original = await LoginAsync("kasia");

        clock.Advance(TimeSpan.FromDays(16)); // Past half of the 30 days: the next request renews.
        var renewing = await GetAsync(Me, original);
        renewing.StatusCode.ShouldBe(HttpStatusCode.OK);
        var renewed = CookieOf(renewing);
        renewed.ShouldNotBe(original);

        clock.Advance(TimeSpan.FromDays(20)); // 36 days after the login, 20 after the renewal.
        (await GetAsync(Me, original)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        (await GetAsync(Me, renewed)).StatusCode.ShouldBe(HttpStatusCode.OK);

        (await LogoutAsync(renewed)).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        (await GetAsync(Me, renewed)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task CachedVersion_AnswersWithoutTheDatabase_UntilTheEntryIsGone()
    {
        var cookie = await LoginAsync("leon");
        var userId = await UserIdAsync(cookie); // This request fills the cache.

        // Changed behind the API's back. Had a request read the database, it would see the mismatch at once.
        await using (var db = factory.CreateDbContext())
        {
            await db.Users
                .Where(u => u.Id == userId)
                .ExecuteUpdateAsync(set => set.SetProperty(u => u.SessionVersion, 7), TestContext.Current.CancellationToken);
        }

        (await GetAsync(Me, cookie)).StatusCode.ShouldBe(HttpStatusCode.OK);

        EvictCache(userId);
        (await GetAsync(Me, cookie)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task CookieNewerThanTheCache_IsCheckedAgainstTheDatabase()
    {
        var old = await LoginAsync("marta");
        var userId = await UserIdAsync(old); // The cache now holds version 0.
        await using (var db = factory.CreateDbContext())
        {
            await db.Users
                .Where(u => u.Id == userId)
                .ExecuteUpdateAsync(set => set.SetProperty(u => u.SessionVersion, 1), TestContext.Current.CancellationToken);
        }

        var fresh = await LoginAsync("marta"); // Carries version 1, while the cached entry still says 0.

        (await GetAsync(Me, fresh)).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await GetAsync(Me, old)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public void Store_AfterAnEviction_DoesNotCacheTheValueReadBeforeIt()
    {
        var cache = factory.Services.GetRequiredService<SessionVersionCache>();
        var userId = Guid.CreateVersion7();
        var before = cache.Evictions;

        cache.Evict(userId); // A logout finishes while another request is reading the old version.
        cache.Store(userId, 0, before);

        cache.TryGet(userId, out _).ShouldBeFalse();
    }

    private async Task<Guid> UserIdAsync(string cookie)
    {
        var me = await ApiClient.ReadJsonAsync(await GetAsync(Me, cookie));
        return me.GetProperty("id").GetGuid();
    }

    private void EvictCache(Guid userId) => factory.Services.GetRequiredService<SessionVersionCache>().Evict(userId);

    private async Task DeleteUserAsync(Guid userId)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var db = factory.CreateDbContext();
        await db.Users.Where(u => u.Id == userId).ExecuteUpdateAsync(set => set.SetProperty(u => u.DefaultFridgeId, (Guid?)null), ct);
        await db.Fridges.Where(f => f.OwnerId == userId).ExecuteDeleteAsync(ct);
        await db.Users.Where(u => u.Id == userId).ExecuteDeleteAsync(ct);
    }

    /// <summary>A validly signed cookie with exactly these claims, as an older version of the API could have issued.</summary>
    private string ForgeCookie(params Claim[] claims)
    {
        const string scheme = CookieAuthenticationDefaults.AuthenticationScheme;
        var options = factory.Services.GetRequiredService<IOptionsMonitor<CookieAuthenticationOptions>>().Get(scheme);
        var principal = new ClaimsPrincipal(new ClaimsIdentity(claims, scheme));
        var ticket = new AuthenticationTicket(principal, new AuthenticationProperties { IsPersistent = true }, scheme);
        return $"{options.Cookie.Name}={options.TicketDataFormat.Protect(ticket)}";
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
