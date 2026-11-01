using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using RecipesList.Api.Features.Images;
using RecipesList.Api.Features.Recipes;
using RecipesList.Api.Features.Units;
using RecipesList.Api.Hosting;
using RecipesList.Api.Middleware;
using RecipesList.Core.Common;
using RecipesList.Core.WebImport;
using RecipesList.Infrastructure.WebImport;

namespace RecipesList.Api.Features.WebImport;

/// <summary>Body of <c>POST /recipes/import-url</c>.</summary>
internal sealed record ImportUrlRequest(string? Url);

/// <summary>An ingredient line of a page. <c>ProductName</c> is the name parsed from the line, which prefills the editor's product field when no product matched.</summary>
internal sealed record RecipeImportIngredientDto(string RawText, string? ProductName, RecipeProductRefDto? Product, QuantityDto? Quantity, string? Note);

/// <summary>A step of a page.</summary>
internal sealed record RecipeImportStepDto(string Text);

/// <summary>A recipe read from a page, for review in the editor (API.md §4 <c>RecipeImportDraft</c>). Nothing has been saved but the cover.</summary>
internal sealed record RecipeImportDraftDto(
    string SourceUrl,
    string Title,
    string? Description,
    ImageInfoDto? CoverImage,
    int? PrepMinutes,
    int? CookMinutes,
    int? Servings,
    IReadOnlyList<string> Tags,
    IReadOnlyList<RecipeImportIngredientDto> Ingredients,
    IReadOnlyList<RecipeImportStepDto> PrepSteps,
    IReadOnlyList<RecipeImportStepDto> InstructionSteps);

/// <summary>Import from another website (PROJECT §4.8, D-50). Wired in from <see cref="RecipesFeature"/>: Program.cs is a hotspot.</summary>
internal static class WebImportFeature
{
    public static IServiceCollection AddWebImport(this IServiceCollection services)
    {
        services.AddSingleton(new WebFetchOptions());
        services.AddSingleton<IWebPageFetcher, SafeWebPageFetcher>();
        services.AddScoped<WebImportService>();
        return services;
    }

    public static IEndpointRouteBuilder MapWebImport(this IEndpointRouteBuilder api)
    {
        api.MapPost("/recipes/import-url", ImportUrlAsync)
            .WithName("ImportRecipeFromUrl")
            .WithSummary("Read a recipe page into a draft for the editor; saves no recipe")
            .RequireRateLimiting(RateLimitPolicies.Import)
            .Produces<RecipeImportDraftDto>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status413PayloadTooLarge)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity);
        return api;
    }

    private static async Task<Results<Ok<RecipeImportDraftDto>, ProblemHttpResult>> ImportUrlAsync(
        ImportUrlRequest request,
        WebImportService service,
        CancellationToken ct)
    {
        try
        {
            return TypedResults.Ok(await service.BuildDraftAsync(request.Url, ct));
        }
        catch (WebImportException e)
        {
            return Problem(e.Code);
        }
    }

    // The code is all the client learns: never an internal address, a response body or an exception text.
    private static ProblemHttpResult Problem(string code)
    {
        var status = code switch
        {
            ErrorCodes.ImportUrlInvalid => StatusCodes.Status400BadRequest,
            ErrorCodes.ImportUrlTooLarge => StatusCodes.Status413PayloadTooLarge,
            _ => StatusCodes.Status422UnprocessableEntity,
        };
        var problem = new ProblemDetails { Status = status, Title = "The page cannot be imported" };
        problem.Extensions[ProblemCodes.CodeExtension] = code;
        return TypedResults.Problem(problem);
    }
}
