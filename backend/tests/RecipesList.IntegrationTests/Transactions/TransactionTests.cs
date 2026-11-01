using System.Net;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using RecipesList.Core.Fridges;
using RecipesList.Core.Users;
using RecipesList.Infrastructure.Persistence;
using RecipesList.IntegrationTests.Infrastructure;
using RecipesList.IntegrationTests.Recipes;

namespace RecipesList.IntegrationTests.Transactions;

/// <summary>Audit B7 and B8: every multi-step write is one read-committed transaction.</summary>
public sealed class TransactionTests(ApiFactory factory) : RecipeTestBase(factory)
{
    /// <summary>Fails a save once armed, when its predicate matches the pending changes.</summary>
    private sealed class FailingSave(Func<DbContext, bool> when) : SaveChangesInterceptor
    {
        public volatile bool Armed;

        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            if (Armed && eventData.Context is { } context && when(context))
            {
                throw new InvalidOperationException("injected failure");
            }

            return base.SavingChangesAsync(eventData, result, cancellationToken);
        }
    }

    private WebApplicationFactory<Program> HostWith(FailingSave failing) =>
        Factory.WithWebHostBuilder(b => b.ConfigureTestServices(s => s.ConfigureDbContext<AppDbContext>(o => o.AddInterceptors(failing))));

    [Fact]
    public async Task DeleteFridge_FailsAfterTheDefaultWasReset_LeavesTheDefaultAlone()
    {
        var failing = new FailingSave(c => c.ChangeTracker.Entries<Fridge>().Any(e => e.State == EntityState.Deleted));
        using var host = HostWith(failing);
        using var anna = ApiClients.Create(host);
        await anna.LoginAsync("anna");
        var first = anna.Me.GetProperty("settings").GetProperty("defaultFridgeId").GetGuid();
        await CreateFridgeAsync(anna);
        failing.Armed = true;

        var response = await anna.Http.DeleteAsync($"/api/v1/fridges/{first}", TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.InternalServerError);
        await using var db = Factory.CreateDbContext();
        (await db.Fridges.AnyAsync(f => f.Id == first, TestContext.Current.CancellationToken)).ShouldBeTrue();
        (await db.Users.SingleAsync(TestContext.Current.CancellationToken)).DefaultFridgeId.ShouldBe(first);
    }

    [Fact]
    public async Task RemoveMember_FailsWhileResettingTheirDefault_KeepsTheMember()
    {
        var failing = new FailingSave(c => c.ChangeTracker.Entries<User>().Any(e => e.State == EntityState.Modified));
        using var host = HostWith(failing);
        using var anna = ApiClients.Create(host);
        await anna.LoginAsync("anna");
        using var bartek = Factory.CreateApiClient();
        await bartek.LoginAsync("bartek");
        var fridgeId = anna.Me.GetProperty("settings").GetProperty("defaultFridgeId").GetGuid();
        await using (var db = Factory.CreateDbContext())
        {
            db.FridgeMembers.Add(new FridgeMember { FridgeId = fridgeId, UserId = bartek.UserId, Role = FridgeRole.Member, JoinedAt = DateTimeOffset.UtcNow });
            await db.Users.Where(u => u.Id == bartek.UserId).ExecuteUpdateAsync(
                s => s.SetProperty(u => u.DefaultFridgeId, fridgeId), TestContext.Current.CancellationToken);
            await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        failing.Armed = true;
        var response = await anna.Http.DeleteAsync($"/api/v1/fridges/{fridgeId}/members/{bartek.UserId}", TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.InternalServerError);
        await using var check = Factory.CreateDbContext();
        (await check.FridgeMembers.AnyAsync(m => m.FridgeId == fridgeId && m.UserId == bartek.UserId, TestContext.Current.CancellationToken)).ShouldBeTrue();
    }

    [Fact]
    public async Task Update_SimultaneousSavesDeletingVariants_NeverAnswer500()
    {
        using var ola = await LoginAsync("ola");
        var created = await CreateAsync(ola, Draft("Zupa", Ingredient(Flour, 100, "g")));
        var id = created.GetProperty("id").GetGuid();
        for (var i = 0; i < 3; i++)
        {
            await AddVariantAsync(id, ola.UserId, $"Moja {i}");
        }

        var responses = await Task.WhenAll(Enumerable.Range(0, 6).Select(_ =>
            ola.PutJsonAsync($"/api/v1/recipes/{id}", UpdateBody(created, deleteVariants: true))));

        responses.ShouldNotContain(r => (int)r.StatusCode >= 500);
        responses.ShouldContain(r => r.StatusCode == HttpStatusCode.OK);
    }

    [Fact]
    public async Task FirstLogin_ManySimultaneousRequests_AreAllSignedIn()
    {
        var clients = Enumerable.Range(0, 10).Select(_ => Factory.CreateApiClient()).ToList();
        try
        {
            var outcomes = await Task.WhenAll(clients.Select(async c =>
            {
                try
                {
                    await c.LoginAsync("nowy");
                    return true;
                }
                catch (HttpRequestException)
                {
                    return false;
                }
            }));

            outcomes.ShouldAllBe(ok => ok);
            await using var db = Factory.CreateDbContext();
            (await db.Users.CountAsync(TestContext.Current.CancellationToken)).ShouldBe(1);
            (await db.Fridges.CountAsync(TestContext.Current.CancellationToken)).ShouldBe(1);
        }
        finally
        {
            clients.ForEach(c => c.Dispose());
        }
    }

    private static async Task<Guid> CreateFridgeAsync(ApiClient client)
    {
        var response = await client.PostJsonAsync("/api/v1/fridges", new { name = "Druga" });
        var body = await ApiClient.ReadJsonAsync(response);
        response.StatusCode.ShouldBe(HttpStatusCode.Created, body.ToString());
        return body.GetProperty("id").GetGuid();
    }
}
