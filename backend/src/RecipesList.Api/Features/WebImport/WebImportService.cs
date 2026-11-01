using Microsoft.EntityFrameworkCore;
using RecipesList.Api.Features.Images;
using RecipesList.Api.Features.Recipes;
using RecipesList.Api.Features.Units;
using RecipesList.Core.Catalog;
using RecipesList.Core.Common;
using RecipesList.Core.Images;
using RecipesList.Core.Quantities;
using RecipesList.Core.Units;
using RecipesList.Core.WebImport;

namespace RecipesList.Api.Features.WebImport;

/// <summary>
/// Turns a recipe page into a draft for the editor (PROJECT §4.8). It saves no recipe and never adds to the catalog;
/// only the cover goes through the normal image pipeline, and if nothing references it the cleanup job removes it.
/// </summary>
internal sealed class WebImportService(
    IAppDbContext db,
    ICurrentUser currentUser,
    IWebPageFetcher fetcher,
    IImageStorage storage,
    IQuantityConverter converter,
    TimeProvider time)
{
    public async Task<RecipeImportDraftDto> BuildDraftAsync(string? url, CancellationToken ct)
    {
        if (!WebAddress.TryParse(url, out var address))
        {
            throw new WebImportException(ErrorCodes.ImportUrlInvalid);
        }

        var page = await fetcher.FetchPageAsync(address, ct);
        var recipe = JsonLdRecipeReader.Read(page.Html)
            ?? throw new WebImportException(ErrorCodes.ImportUrlNoRecipe);

        var ingredients = await BuildIngredientsAsync(recipe.IngredientLines, ct);
        var cover = await TryStoreCoverAsync(recipe.ImageUrl, page.Url, ct);
        return new RecipeImportDraftDto(
            page.Url.AbsoluteUri,
            recipe.Title,
            recipe.Description,
            cover,
            recipe.PrepMinutes,
            recipe.CookMinutes,
            recipe.Servings,
            recipe.Tags,
            ingredients,
            [],
            [.. recipe.InstructionSteps.Select(text => new RecipeImportStepDto(text))]);
    }

    // The names of the whole catalog in one read (a small table, and this endpoint is rate limited), then the matched products.
    private async Task<List<RecipeImportIngredientDto>> BuildIngredientsAsync(IReadOnlyList<string> lines, CancellationToken ct)
    {
        var parsed = lines.Select(IngredientLineParser.Parse).ToList();
        var catalog = await db.Products.AsNoTracking()
            .Select(p => new CatalogName(p.Id, p.Name, p.NormalizedName))
            .ToListAsync(ct);

        var matches = parsed.Select(line => line.Name is { } name ? ProductMatcher.Match(name, catalog) : null).ToList();
        var ids = matches.OfType<CatalogName>().Select(m => m.Id).Distinct().ToList();
        var products = await db.Products.AsNoTracking().Where(p => ids.Contains(p.Id)).ToDictionaryAsync(p => p.Id, ct);

        return [.. parsed.Select((line, i) =>
        {
            var product = matches[i] is { } match ? products[match.Id] : null;
            var quantity = QuantityFor(line, product);
            return new RecipeImportIngredientDto(
                line.RawText,
                line.Name,
                product is null ? null : RecipeProductRefDto.From(product),
                QuantityDto.From(quantity, (CustomUnit?)null),
                line.Note);
        })];
    }

    // A bare count ("2 jajka") means pieces only once the whole rest of the line matched a product, so "2 puszki pomidorów"
    // isn't taken for two tomatoes. A quantity the product can't convert to is dropped; rawText keeps the amount.
    private Quantity? QuantityFor(ParsedIngredient line, Product? product)
    {
        if (line.Value is not { } value || AmountLimits.IsTooLarge(value))
        {
            return null;
        }

        if (product is null)
        {
            return line.Unit is { } unit ? new Quantity(value, unit) : null;
        }

        var quantity = new Quantity(value, line.Unit ?? Unit.Piece);
        return converter.ToBaseAmount(quantity, product) is null ? null : quantity;
    }

    // Any failure leaves the draft without a cover (PROJECT §4.8).
    private async Task<ImageInfoDto?> TryStoreCoverAsync(string? imageUrl, Uri pageUrl, CancellationToken ct)
    {
        if (imageUrl is null || !Uri.TryCreate(pageUrl, imageUrl, out var address) || !WebAddress.IsAllowed(address, WebAddress.DefaultPorts))
        {
            return null;
        }

        StoredImage stored;
        try
        {
            var bytes = await fetcher.FetchImageAsync(address, ct);
            await using var stream = new MemoryStream(bytes, writable: false);
            stored = await storage.SaveAsync(stream, ct);
        }
        catch (DomainException)
        {
            // Blocked, unreachable, too large, or not an image the pipeline accepts.
            return null;
        }

        try
        {
            db.Images.Add(new Image
            {
                Id = stored.Id,
                OwnerId = currentUser.Id,
                Width = stored.Width,
                Height = stored.Height,
                SizeBytes = stored.SizeBytes,
                CreatedAt = time.GetUtcNow(),
            });
            await db.SaveChangesAsync(ct);
        }
        catch
        {
            await storage.DeleteAsync(stored.Id, CancellationToken.None);
            throw;
        }

        return ImageInfoDto.From(stored.Id, stored.Width, stored.Height);
    }
}
