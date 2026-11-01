using RecipesList.Core.Recipes;

namespace RecipesList.Core.Common;

/// <summary>
/// The one check of <c>page</c> and <c>pageSize</c> for every paged list (API.md §0, PROJECT D-51). A page above
/// <see cref="MaxPage"/> is refused, so <c>(page - 1) * pageSize</c> always fits an <see cref="int"/>.
/// </summary>
public static class Paging
{
    /// <summary>The highest accepted <c>page</c>.</summary>
    public const int MaxPage = 1_000_000;

    /// <summary>The page size when the request gives none.</summary>
    public const int DefaultPageSize = 20;

    /// <summary>The highest <c>pageSize</c> unless an endpoint's contract says less.</summary>
    public const int MaxPageSize = 100;

    /// <summary>
    /// Returns the effective page and size, or throws a 400 <c>validation.failed</c> with <c>out_of_range</c> on
    /// <c>page</c> and/or <c>pageSize</c>.
    /// </summary>
    public static (int Page, int PageSize) Validate(int? page, int? pageSize, int maxPageSize = MaxPageSize)
    {
        var errors = new ValidationErrors();
        if (page is < 1 or > MaxPage)
        {
            errors.Add("page", "out_of_range");
        }

        if (pageSize is < 1 || pageSize > maxPageSize)
        {
            errors.Add("pageSize", "out_of_range");
        }

        errors.ThrowIfAny();
        return (page ?? 1, pageSize ?? Math.Min(DefaultPageSize, maxPageSize));
    }

    /// <summary>The number of rows to skip for a validated <paramref name="page"/>.</summary>
    public static int Offset(int page, int pageSize) => checked((page - 1) * pageSize);
}
