using System.Data.Common;
using System.Net;
using System.Net.Http.Headers;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using RecipesList.Core.Recipes;
using RecipesList.Core.Variants;
using RecipesList.Core.Visibility;
using RecipesList.IntegrationTests.Infrastructure;
using RecipesList.IntegrationTests.Variants;

namespace RecipesList.IntegrationTests.Images;

/// <summary>
/// Who may read a photo and what a write may reference (PROJECT D-52, API.md §3). The people: <c>ola</c> uploads and
/// writes; <c>mate</c> shares ola's fridge; <c>former</c> did and left; <c>stranger</c> never did.
/// </summary>
public sealed class ImageAccessTests : IClassFixture<ApiFactory>, IAsyncLifetime, IDisposable
{
    private readonly ApiFactory _factory;
    private readonly WebApplicationFactory<Program> _web;
    private readonly string _imagesPath = Path.Combine(Path.GetTempPath(), "recipes-list-tests", Guid.NewGuid().ToString("N"));
    private readonly VariantScenario _s = new();
    private readonly ApiClient _ola;
    private readonly ApiClient _mate;
    private readonly ApiClient _former;
    private readonly ApiClient _stranger;
    private Guid _fridgeId;

    public ImageAccessTests(ApiFactory factory)
    {
        _factory = factory;
        _web = factory.WithWebHostBuilder(b => b.UseSetting("Storage:ImagesPath", _imagesPath));
        _ola = ApiClients.Create(_web);
        _mate = ApiClients.Create(_web);
        _former = ApiClients.Create(_web);
        _stranger = ApiClients.Create(_web);
    }

    public enum PhotoUse
    {
        Cover,
        RecipeStep,
        VariantStep,
    }

    public enum Viewer
    {
        Uploader,
        FridgeMember,
        FormerFridgeMember,
        Stranger,
    }

    public static TheoryData<PhotoUse, VisibilityLevel, Viewer> Matrix()
    {
        var data = new TheoryData<PhotoUse, VisibilityLevel, Viewer>();
        foreach (var use in Enum.GetValues<PhotoUse>())
        {
            foreach (var visibility in Enum.GetValues<VisibilityLevel>())
            {
                foreach (var viewer in Enum.GetValues<Viewer>())
                {
                    data.Add(use, visibility, viewer);
                }
            }
        }

        return data;
    }

    public async ValueTask InitializeAsync()
    {
        await _factory.ResetDatabaseAsync();
        await _ola.LoginAsync("ola");
        await _mate.LoginAsync("mate");
        await _former.LoginAsync("former");
        await _stranger.LoginAsync("obcy");

        await using var db = _factory.CreateDbContext();
        await _s.SeedCatalogAsync(db);
        _fridgeId = await VariantScenario.ShareFridgeAsync(db, _ola.UserId, _mate.UserId, _former.UserId);
        (await _ola.DeleteAsync($"/api/v1/fridges/{_fridgeId}/members/{_former.UserId}")).StatusCode.ShouldBe(HttpStatusCode.NoContent);
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    public void Dispose()
    {
        _ola.Dispose();
        _mate.Dispose();
        _former.Dispose();
        _stranger.Dispose();
        _web.Dispose();
        if (Directory.Exists(_imagesPath))
        {
            Directory.Delete(_imagesPath, recursive: true);
        }
    }

    [Theory]
    [MemberData(nameof(Matrix))]
    public async Task ReferencedPhoto_IsReadableByWhoeverSeesTheRecipeOrVariant(PhotoUse use, VisibilityLevel visibility, Viewer viewer)
    {
        var image = await UploadAsync(_ola);
        await AddUseAsync(use, visibility, image);

        var expected = viewer == Viewer.Uploader
            || visibility == VisibilityLevel.Public
            || (visibility == VisibilityLevel.Fridges && viewer == Viewer.FridgeMember);

        await AssertAccessAsync(ClientOf(viewer), image, expected);
    }

    [Theory]
    [InlineData(Viewer.Uploader, true)]
    [InlineData(Viewer.FridgeMember, false)]
    [InlineData(Viewer.FormerFridgeMember, false)]
    [InlineData(Viewer.Stranger, false)]
    public async Task UnreferencedUpload_IsReadableOnlyByItsUploader(Viewer viewer, bool expected)
    {
        var image = await UploadAsync(_ola);

        await AssertAccessAsync(ClientOf(viewer), image, expected);
    }

    [Fact]
    public async Task Stranger_CannotReadThePhotoOfAPrivateRecipe()
    {
        var image = await UploadAsync(_ola);
        await AddUseAsync(PhotoUse.Cover, VisibilityLevel.Private, image);

        var response = await _stranger.GetAsync($"/api/v1/images/{image}");

        await ContractAssert.IsProblemAsync(response, HttpStatusCode.NotFound, "image.not_found");
    }

    [Fact]
    public async Task UnreadablePhoto_AnswersExactlyLikeAnIdThatDoesNotExist()
    {
        var image = await UploadAsync(_ola);

        var unreadable = await ProblemFieldsAsync(await _stranger.GetAsync($"/api/v1/images/{image}"));
        var unknown = await ProblemFieldsAsync(await _stranger.GetAsync($"/api/v1/images/{Guid.NewGuid()}"));

        unreadable.ShouldBe(unknown);
    }

    [Fact]
    public async Task Anonymous_Gets401EvenForAPublicPhoto()
    {
        var image = await UploadAsync(_ola);
        await AddUseAsync(PhotoUse.Cover, VisibilityLevel.Public, image);
        using var anonymous = ApiClients.Create(_web);

        (await anonymous.GetAsync($"/api/v1/images/{image}")).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task JoiningAndLeavingAFridge_ChangesAccessImmediately()
    {
        var image = await UploadAsync(_ola);
        await AddUseAsync(PhotoUse.RecipeStep, VisibilityLevel.Fridges, image);
        await AssertAccessAsync(_stranger, image, false);

        await using (var db = _factory.CreateDbContext())
        {
            await VariantScenario.ShareFridgeAsync(db, _ola.UserId, _stranger.UserId);
        }

        await AssertAccessAsync(_stranger, image, true);

        (await _ola.DeleteAsync($"/api/v1/fridges/{_fridgeId}/members/{_stranger.UserId}")).StatusCode.ShouldBe(HttpStatusCode.NoContent);

        await AssertAccessAsync(_stranger, image, false);
    }

    [Fact]
    public async Task RecipeThatWentPrivate_TakesItsPhotoAwayFromFormerViewers()
    {
        var image = await UploadAsync(_ola);
        var recipe = await AddUseAsync(PhotoUse.Cover, VisibilityLevel.Public, image);
        await AssertAccessAsync(_stranger, image, true);

        await using (var db = _factory.CreateDbContext())
        {
            await db.Recipes.Where(r => r.Id == recipe.Id).ExecuteUpdateAsync(
                s => s.SetProperty(r => r.Visibility, VisibilityLevel.Private),
                TestContext.Current.CancellationToken);
        }

        await AssertAccessAsync(_stranger, image, false);
        await AssertAccessAsync(_ola, image, true);
    }

    [Fact]
    public async Task PublicVariantOfAHiddenRecipe_DoesNotExposeItsPhoto()
    {
        var image = await UploadAsync(_ola);
        await using (var db = _factory.CreateDbContext())
        {
            var recipe = await _s.AddRecipeAsync(db, _ola.UserId, VisibilityLevel.Private);
            db.Variants.Add(VariantWithPhoto(recipe, _ola.UserId, VisibilityLevel.Public, image));
            await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        await AssertAccessAsync(_stranger, image, false);
        await AssertAccessAsync(_mate, image, false);
    }

    [Fact]
    public async Task PrivateVariant_HidesItsPhotoFromTheRecipesAuthor()
    {
        var image = await UploadAsync(_stranger);
        await using (var db = _factory.CreateDbContext())
        {
            var recipe = await _s.AddRecipeAsync(db, _ola.UserId, VisibilityLevel.Public);
            db.Variants.Add(VariantWithPhoto(recipe, _stranger.UserId, VisibilityLevel.Private, image));
            await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        await AssertAccessAsync(_ola, image, false);
        await AssertAccessAsync(_stranger, image, true);
    }

    [Fact]
    public async Task ReplaceStepOp_CountsAsAUseLikeAnAddedStep()
    {
        var image = await UploadAsync(_ola);
        await using (var db = _factory.CreateDbContext())
        {
            var recipe = await _s.AddRecipeAsync(db, _ola.UserId, VisibilityLevel.Public);
            var target = recipe.Steps.First();
            var variant = VariantWithPhoto(recipe, _ola.UserId, VisibilityLevel.Public, image);
            variant.StepOps = [new ReplaceStepOp(target.Section, target.Id, [new ImageBlock(image, null)])];
            db.Variants.Add(variant);
            await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        await AssertAccessAsync(_stranger, image, true);
    }

    [Fact]
    public async Task ArchivedRecipe_ShowsItsPhotoOnlyToItsAuthorAndVariantAuthors()
    {
        var image = await UploadAsync(_ola);
        await using (var db = _factory.CreateDbContext())
        {
            var recipe = await _s.AddRecipeAsync(db, _ola.UserId, VisibilityLevel.Public);
            recipe.CoverImageId = image;
            recipe.IsArchived = true;
            db.Variants.Add(new Variant
            {
                RecipeId = recipe.Id,
                AuthorId = _mate.UserId,
                Name = "Mój",
                Visibility = VisibilityLevel.Public,
                CreatedAt = TestData.Now,
                UpdatedAt = TestData.Now,
            });
            await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        await AssertAccessAsync(_ola, image, true);
        await AssertAccessAsync(_mate, image, true);
        await AssertAccessAsync(_stranger, image, false);
    }

    [Fact]
    public async Task VariantAuthorWhoLostTheBase_KeepsTheirVariantsPhotoButNotTheBasesCover()
    {
        // A base photo of someone else stays out of reach: the resolved view answers 404 for them as well.
        var cover = await UploadAsync(_ola);
        var own = await UploadAsync(_mate);
        await using (var db = _factory.CreateDbContext())
        {
            var recipe = await _s.AddRecipeAsync(db, _ola.UserId, VisibilityLevel.Fridges);
            recipe.CoverImageId = cover;
            db.Variants.Add(VariantWithPhoto(recipe, _mate.UserId, VisibilityLevel.Private, own));
            await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        await AssertAccessAsync(_mate, cover, true);

        (await _mate.DeleteAsync($"/api/v1/fridges/{_fridgeId}/members/{_mate.UserId}")).StatusCode.ShouldBe(HttpStatusCode.NoContent);

        await AssertAccessAsync(_mate, cover, false);
        await AssertAccessAsync(_mate, own, true);
    }

    [Fact]
    public async Task LockedWebImport_FollowsTheSameRules()
    {
        var image = await UploadAsync(_ola);
        var body = RecipeBody(cover: image);
        body["sourceUrl"] = "https://example.com/przepis";

        var created = await ContractAssert.IsJsonAsync(await _ola.PostJsonAsync("/api/v1/recipes", body), HttpStatusCode.Created, "RecipeDetail");

        created.GetProperty("importLocked").GetBoolean().ShouldBeTrue();
        await AssertAccessAsync(_ola, image, true);
        await AssertAccessAsync(_stranger, image, false);
    }

    [Fact]
    public async Task Bypass_RecipeCreateWithAnUnreadablePhoto_Returns400AndThePhotoStaysUnreadable()
    {
        var hers = await UploadAsync(_ola);

        var body = RecipeBody(cover: hers, stepPhoto: hers);
        body["visibility"] = "public";
        var problem = await ContractAssert.IsProblemAsync(await _stranger.PostJsonAsync("/api/v1/recipes", body), HttpStatusCode.BadRequest, "image.not_owned");

        problem.GetProperty("errors").TryGetProperty("coverImageId", out _).ShouldBeTrue();
        problem.GetProperty("errors").TryGetProperty("instructionSteps[0].blocks[0].imageId", out _).ShouldBeTrue();
        await AssertAccessAsync(_stranger, hers, false);
    }

    [Fact]
    public async Task Bypass_WebImportSaveWithAnUnreadablePhoto_Returns400()
    {
        var hers = await UploadAsync(_ola);
        var body = RecipeBody(cover: hers);
        body["sourceUrl"] = "https://example.com/przepis";

        await ContractAssert.IsProblemAsync(await _stranger.PostJsonAsync("/api/v1/recipes", body), HttpStatusCode.BadRequest, "image.not_owned");

        await AssertAccessAsync(_stranger, hers, false);
    }

    [Fact]
    public async Task Bypass_RecipeUpdateWithAnUnreadablePhoto_Returns400AndThePhotoStaysUnreadable()
    {
        var hers = await UploadAsync(_ola);
        var created = await ContractAssert.IsJsonAsync(await _stranger.PostJsonAsync("/api/v1/recipes", RecipeBody()), HttpStatusCode.Created, "RecipeDetail");
        var id = created.GetProperty("id").GetGuid();

        var body = RecipeBody(cover: hers);
        body["version"] = created.GetProperty("version").GetUInt32();
        body["deleteVariants"] = false;
        await ContractAssert.IsProblemAsync(await _stranger.PutJsonAsync($"/api/v1/recipes/{id}", body), HttpStatusCode.BadRequest, "image.not_owned");

        await AssertAccessAsync(_stranger, hers, false);
    }

    [Fact]
    public async Task Bypass_VariantCreateAndUpdateWithAnUnreadablePhoto_Return400AndThePhotoStaysUnreadable()
    {
        var hers = await UploadAsync(_ola);
        var recipe = await AddRecipeAsync(VisibilityLevel.Public);

        var bad = VariantScenario.CopyOf(recipe);
        bad.InstructionSteps[0]["blocks"] = PhotoBlocks(hers);
        await ContractAssert.IsProblemAsync(
            await _stranger.PostJsonAsync($"/api/v1/recipes/{recipe.Id}/variants", VariantScenario.Write("Cudze", bad)),
            HttpStatusCode.BadRequest,
            "image.not_owned");

        var good = VariantScenario.CopyOf(recipe);
        good.CookMinutes = 5;
        var created = await ContractAssert.IsJsonAsync(
            await _stranger.PostJsonAsync($"/api/v1/recipes/{recipe.Id}/variants", VariantScenario.Write("Moje", good)),
            HttpStatusCode.Created,
            "VariantDetail");

        await ContractAssert.IsProblemAsync(
            await _stranger.PutJsonAsync(
                $"/api/v1/variants/{created.GetProperty("id").GetGuid()}",
                VariantScenario.Write("Moje", bad, version: created.GetProperty("version").GetUInt32())),
            HttpStatusCode.BadRequest,
            "image.not_owned");

        await AssertAccessAsync(_stranger, hers, false);
    }

    [Fact]
    public async Task Write_WithAnUnknownPhotoId_AnswersLikeAnUnreadableOne()
    {
        var recipe = await AddRecipeAsync(VisibilityLevel.Public);
        var copy = VariantScenario.CopyOf(recipe);
        copy.InstructionSteps[0]["blocks"] = PhotoBlocks(Guid.NewGuid());

        await ContractAssert.IsProblemAsync(
            await _stranger.PostJsonAsync($"/api/v1/recipes/{recipe.Id}/variants", VariantScenario.Write("Nieznane", copy)),
            HttpStatusCode.BadRequest,
            "image.not_owned");
        await ContractAssert.IsProblemAsync(
            await _stranger.PostJsonAsync("/api/v1/recipes", RecipeBody(cover: Guid.NewGuid())),
            HttpStatusCode.BadRequest,
            "image.not_owned");
    }

    [Fact]
    public async Task Write_WithAPhotoTheAuthorCanRead_IsAllowed()
    {
        var image = await UploadAsync(_ola);
        await AddUseAsync(PhotoUse.Cover, VisibilityLevel.Public, image);

        var response = await _stranger.PostJsonAsync("/api/v1/recipes", RecipeBody(cover: image));

        await ContractAssert.IsJsonAsync(response, HttpStatusCode.Created, "RecipeDetail");
    }

    [Fact]
    public async Task Variant_KeepsWorkingWithTheBasesPhotos_OnCreateAndUpdate()
    {
        var stepPhoto = await UploadAsync(_ola);
        var cover = await UploadAsync(_ola);
        var recipe = await AddRecipeAsync(VisibilityLevel.Public, r =>
        {
            r.CoverImageId = cover;
            r.Steps.First().Blocks = [new ImageBlock(stepPhoto, null)];
        });

        // The inherited step photo is sent back unchanged, and the base's cover is reused in a new step.
        var copy = VariantScenario.CopyOf(recipe);
        var newStep = EditedCopy.NewStep("Podaj.");
        newStep["blocks"] = PhotoBlocks(cover);
        copy.InstructionSteps.Add(newStep);
        var created = await ContractAssert.IsJsonAsync(
            await _stranger.PostJsonAsync($"/api/v1/recipes/{recipe.Id}/variants", VariantScenario.Write("Z okładką", copy)),
            HttpStatusCode.Created,
            "VariantDetail");

        var updated = await _stranger.PutJsonAsync(
            $"/api/v1/variants/{created.GetProperty("id").GetGuid()}",
            VariantScenario.Write("Z okładką", copy, version: created.GetProperty("version").GetUInt32()));

        await ContractAssert.IsJsonAsync(updated, HttpStatusCode.OK, "VariantDetail");
        await AssertAccessAsync(_stranger, stepPhoto, true);
        await AssertAccessAsync(_stranger, cover, true);
    }

    [Fact]
    public async Task OwnRecipe_KeepsAPhotoItAlreadyUses_AfterItsAuthorLeftTheFridge()
    {
        // Mate used a photo they could read, then left the fridge. The recipe still saves, and still shows it.
        var photo = await UploadAsync(_ola);
        await AddUseAsync(PhotoUse.Cover, VisibilityLevel.Fridges, photo);
        var created = await ContractAssert.IsJsonAsync(
            await _mate.PostJsonAsync("/api/v1/recipes", RecipeBody(cover: photo)),
            HttpStatusCode.Created,
            "RecipeDetail");
        (await _mate.DeleteAsync($"/api/v1/fridges/{_fridgeId}/members/{_mate.UserId}")).StatusCode.ShouldBe(HttpStatusCode.NoContent);

        var body = RecipeBody(cover: photo);
        body["version"] = created.GetProperty("version").GetUInt32();
        body["deleteVariants"] = false;
        var response = await _mate.PutJsonAsync($"/api/v1/recipes/{created.GetProperty("id").GetGuid()}", body);

        await ContractAssert.IsJsonAsync(response, HttpStatusCode.OK, "RecipeDetail");
        await AssertAccessAsync(_mate, photo, true);
    }

    [Fact]
    public async Task Export_OmitsThePhotoOfAVariantTheRequesterCannotSee()
    {
        var photo = await UploadAsync(_ola);
        Guid recipeId;
        await using (var db = _factory.CreateDbContext())
        {
            var recipe = await _s.AddRecipeAsync(db, _ola.UserId, VisibilityLevel.Public);
            recipeId = recipe.Id;
            db.Variants.Add(VariantWithPhoto(recipe, _ola.UserId, VisibilityLevel.Private, photo));
            await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        (await ExportedImageCountAsync(_stranger, recipeId)).ShouldBe(0);
        (await ExportedImageCountAsync(_ola, recipeId)).ShouldBe(1);
    }

    [Fact]
    public async Task FileImport_StoresItsOwnCopy_AndGrantsNothingOnTheOriginal()
    {
        var original = await UploadAsync(_ola);
        var recipe = await AddUseAsync(PhotoUse.Cover, VisibilityLevel.Public, original);
        var exported = await ContractAssert.IsJsonAsync(await _stranger.GetAsync($"/api/v1/recipes/{recipe.Id}/export"), HttpStatusCode.OK, "RecipeExport");

        var imported = await ContractAssert.IsJsonAsync(await _stranger.PostJsonAsync("/api/v1/recipes/import", exported), HttpStatusCode.Created, "RecipeDetail");

        var copy = imported.GetProperty("coverImage").GetProperty("id").GetGuid();
        copy.ShouldNotBe(original);
        await using (var db = _factory.CreateDbContext())
        {
            await db.Recipes.Where(r => r.Id == recipe.Id).ExecuteUpdateAsync(
                s => s.SetProperty(r => r.Visibility, VisibilityLevel.Private),
                TestContext.Current.CancellationToken);
        }

        await AssertAccessAsync(_stranger, original, false);
        await AssertAccessAsync(_stranger, copy, true);
        await AssertAccessAsync(_ola, copy, false);
    }

    [Fact]
    public async Task ImportAsVariants_ReusingAPhotoOfTheTarget_KeepsItReadable()
    {
        // Import as variants reuses a photo the target already shows, which the importer can read by definition.
        var photo = await UploadAsync(_ola);
        var recipe = await AddRecipeAsync(VisibilityLevel.Public, r => r.Steps.First().Blocks = [new ImageBlock(photo, null)]);
        var file = await _stranger.GetAsync($"/api/v1/recipes/{recipe.Id}/export");
        var exported = (await ContractAssert.IsJsonAsync(file, HttpStatusCode.OK, "RecipeExport")).GetRawText();
        var changed = System.Text.Json.Nodes.JsonNode.Parse(exported)!;
        changed["recipe"]!["cookMinutes"] = 99;

        var response = await _stranger.PostJsonAsync($"/api/v1/recipes/{recipe.Id}/variants/import", changed);

        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        await AssertAccessAsync(_stranger, photo, true);
    }

    [Fact]
    public async Task CanRead_IsOneParameterizedCommand_OnEveryPath()
    {
        var image = await UploadAsync(_ola);
        await using (var arrange = _factory.CreateDbContext())
        {
            var recipe = await _s.AddRecipeAsync(arrange, _ola.UserId, VisibilityLevel.Public);
            recipe.Steps.First().Blocks = [new ImageBlock(image, null)];
            await arrange.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        var counter = new CommandRecorder();
        await using var db = _factory.CreateDbContext(counter);

        var canRead = await new VisibilityRules(db).CanReadImageAsync(_stranger.UserId, image, TestContext.Current.CancellationToken);

        canRead.ShouldBeTrue();
        var command = counter.Commands.ShouldHaveSingleItem();
        command.ShouldNotContain(image.ToString());
        command.ShouldContain("@>");
    }

    private static object[] PhotoBlocks(Guid image) => [new { type = "image", imageId = image, caption = (string?)null }];

    private static Variant VariantWithPhoto(Recipe recipe, Guid authorId, VisibilityLevel visibility, Guid image) => new()
    {
        RecipeId = recipe.Id,
        AuthorId = authorId,
        Name = "Ze zdjęciem",
        Visibility = visibility,
        StepOps = [new AddStepOp(StepSection.Instructions, Guid.NewGuid(), null, [new TextBlock("Podaj."), new ImageBlock(image, "Gotowe")])],
        CreatedAt = TestData.Now,
        UpdatedAt = TestData.Now,
    };

    private static async Task<(HttpStatusCode Status, string? Code, string? Title, string? Detail)> ProblemFieldsAsync(HttpResponseMessage response)
    {
        var body = await ApiClient.ReadJsonAsync(response);
        return (
            response.StatusCode,
            body.GetProperty("code").GetString(),
            body.TryGetProperty("title", out var title) ? title.GetString() : null,
            body.TryGetProperty("detail", out var detail) ? detail.GetString() : null);
    }

    private static async Task<int> ExportedImageCountAsync(ApiClient client, Guid recipeId)
    {
        var file = await ContractAssert.IsJsonAsync(await client.GetAsync($"/api/v1/recipes/{recipeId}/export"), HttpStatusCode.OK, "RecipeExport");
        return file.GetProperty("images").EnumerateObject().Count();
    }

    private static async Task<Guid> UploadAsync(ApiClient client)
    {
        var file = new ByteArrayContent(ImageFixtures.Png(600, 600));
        file.Headers.ContentType = MediaTypeHeaderValue.Parse("image/png");
        using var content = new MultipartFormDataContent { { file, "file", "photo.png" } };
        var response = await client.Http.PostAsync("/api/v1/images", content, TestContext.Current.CancellationToken);
        var info = await ContractAssert.IsJsonAsync(response, HttpStatusCode.Created, "ImageInfo");
        return info.GetProperty("id").GetGuid();
    }

    /// <summary>Full and thumb behave the same: 200 with the private cache header, or the same 404 as an unknown id.</summary>
    private static async Task AssertAccessAsync(ApiClient client, Guid image, bool canRead)
    {
        foreach (var query in new[] { "", "?size=full", "?size=thumb" })
        {
            var response = await client.GetAsync($"/api/v1/images/{image}{query}");
            if (canRead)
            {
                response.StatusCode.ShouldBe(HttpStatusCode.OK);
                response.Content.Headers.ContentType?.MediaType.ShouldBe("image/webp");
                ImageFixtures.AssertPrivateDayCache(response);
            }
            else
            {
                await ContractAssert.IsProblemAsync(response, HttpStatusCode.NotFound, "image.not_found");
                response.Headers.CacheControl?.Public.ShouldNotBe(true);
            }
        }
    }

    private ApiClient ClientOf(Viewer viewer) => viewer switch
    {
        Viewer.Uploader => _ola,
        Viewer.FridgeMember => _mate,
        Viewer.FormerFridgeMember => _former,
        _ => _stranger,
    };

    private async Task<Recipe> AddRecipeAsync(VisibilityLevel visibility, Action<Recipe>? change = null)
    {
        await using var db = _factory.CreateDbContext();
        var recipe = await _s.AddRecipeAsync(db, _ola.UserId, visibility);
        if (change is not null)
        {
            change(recipe);
            await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        return recipe;
    }

    // For a variant, the base is public and the variant's own visibility is the one under test.
    private async Task<Recipe> AddUseAsync(PhotoUse use, VisibilityLevel visibility, Guid image)
    {
        await using var db = _factory.CreateDbContext();
        var recipe = await _s.AddRecipeAsync(db, _ola.UserId, use == PhotoUse.VariantStep ? VisibilityLevel.Public : visibility);
        switch (use)
        {
            case PhotoUse.Cover:
                recipe.CoverImageId = image;
                break;
            case PhotoUse.RecipeStep:
                recipe.Steps.First().Blocks = [new TextBlock("Pokrój."), new ImageBlock(image, "Tak")];
                break;
            default:
                db.Variants.Add(VariantWithPhoto(recipe, _ola.UserId, visibility, image));
                break;
        }

        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        return recipe;
    }

    // A private recipe body in the shape of RecipeWrite.
    private Dictionary<string, object?> RecipeBody(Guid? cover = null, Guid? stepPhoto = null) => new()
    {
        ["title"] = "Naleśniki",
        ["description"] = null,
        ["coverImageId"] = cover,
        ["prepMinutes"] = null,
        ["cookMinutes"] = null,
        ["tagIds"] = Array.Empty<Guid>(),
        ["utensilIds"] = Array.Empty<Guid>(),
        ["ingredients"] = new object[] { new { id = (Guid?)null, productId = _s.Chicken.Id, quantity = new { value = 200m, unit = "g" }, note = (string?)null, optional = false } },
        ["prepSteps"] = Array.Empty<object>(),
        ["instructionSteps"] = new object[]
        {
            new
            {
                id = (Guid?)null,
                blocks = stepPhoto is { } photo ? PhotoBlocks(photo) : new object[] { new { type = "text", text = "Smaż." } },
            },
        },
        ["visibility"] = "private",
    };

    private sealed class CommandRecorder : DbCommandInterceptor
    {
        public List<string> Commands { get; } = [];

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default)
        {
            Commands.Add(command.CommandText);
            return base.ReaderExecutingAsync(command, eventData, result, cancellationToken);
        }
    }
}
