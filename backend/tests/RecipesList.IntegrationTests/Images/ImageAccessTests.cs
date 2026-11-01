using System.Net;
using System.Net.Http.Headers;
using Microsoft.AspNetCore.Mvc.Testing;
using RecipesList.Core.Common;
using RecipesList.Core.Recipes;
using RecipesList.Core.Visibility;
using RecipesList.IntegrationTests.Infrastructure;

namespace RecipesList.IntegrationTests.Images;

/// <summary>Who may read a photo (PROJECT D-52, API.md §3).</summary>
public sealed class ImageAccessTests : IClassFixture<ApiFactory>, IAsyncLifetime, IDisposable
{
    private readonly ApiFactory _factory;
    private readonly WebApplicationFactory<Program> _web;
    private readonly string _imagesPath = Path.Combine(Path.GetTempPath(), "recipes-list-tests", Guid.NewGuid().ToString("N"));
    private readonly ApiClient _uploader;
    private readonly ApiClient _stranger;

    public ImageAccessTests(ApiFactory factory)
    {
        _factory = factory;
        _web = factory.WithWebHostBuilder(b => b.UseSetting("Storage:ImagesPath", _imagesPath));
        _uploader = ApiClients.Create(_web);
        _stranger = ApiClients.Create(_web);
    }

    public async ValueTask InitializeAsync()
    {
        await _factory.ResetDatabaseAsync();
        await _uploader.LoginAsync("ola");
        await _stranger.LoginAsync("obcy");
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    public void Dispose()
    {
        _uploader.Dispose();
        _stranger.Dispose();
        _web.Dispose();
        if (Directory.Exists(_imagesPath))
        {
            Directory.Delete(_imagesPath, recursive: true);
        }
    }

    [Fact]
    public async Task Stranger_CannotReadThePhotoOfAPrivateRecipe()
    {
        var image = await UploadAsync(_uploader);
        await using (var db = _factory.CreateDbContext())
        {
            db.Recipes.Add(new Recipe
            {
                AuthorId = _uploader.UserId,
                Title = "Prywatny",
                NormalizedTitle = NameNormalizer.Normalize("Prywatny"),
                Visibility = VisibilityLevel.Private,
                CoverImageId = image,
                CreatedAt = TestData.Now,
                UpdatedAt = TestData.Now,
            });
            await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        var response = await _stranger.GetAsync($"/api/v1/images/{image}");

        await ContractAssert.IsProblemAsync(response, HttpStatusCode.NotFound, "image.not_found");
    }

    private static async Task<Guid> UploadAsync(ApiClient client)
    {
        var file = new ByteArrayContent(ImageFixtures.Png(40, 40));
        file.Headers.ContentType = MediaTypeHeaderValue.Parse("image/png");
        using var content = new MultipartFormDataContent { { file, "file", "photo.png" } };
        var response = await client.Http.PostAsync("/api/v1/images", content, TestContext.Current.CancellationToken);
        var info = await ContractAssert.IsJsonAsync(response, HttpStatusCode.Created, "ImageInfo");
        return info.GetProperty("id").GetGuid();
    }
}
