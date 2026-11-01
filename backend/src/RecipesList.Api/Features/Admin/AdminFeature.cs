using Microsoft.AspNetCore.Http.HttpResults;
using RecipesList.Api.Features.Recipes;
using RecipesList.Core.Common;
using RecipesList.Core.Users;

namespace RecipesList.Api.Features.Admin;

/// <summary>Endpoints only the admin panel uses (API.md §1, §2.1). Mapped from the users feature (plan §4.2: Program.cs stays as it is).</summary>
internal static class AdminFeature
{
    private const int DefaultPageSize = 20;
    private const int MaxPageSize = 100;

    public static IEndpointRouteBuilder MapAdmin(this IEndpointRouteBuilder api)
    {
        var admin = api.MapGroup("/admin").AddEndpointFilter(async (context, next) =>
        {
            var http = context.HttpContext;
            await http.RequestServices.GetRequiredService<IAdminAccess>().RequireAdminAsync(http.RequestAborted);
            return await next(context);
        });

        admin.MapGet("/users", ListUsersAsync)
            .WithName("AdminListUsers")
            .WithSummary("List registered users (admin)")
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden);

        admin.MapPut("/users/{id:guid}/admin", GrantAdminAsync)
            .WithName("AdminGrantAdmin")
            .WithSummary("Make a user an admin (admin)")
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound);

        admin.MapGet("/units", ListUnitsAsync)
            .WithName("AdminListUnits")
            .WithSummary("List every custom unit (admin)")
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden);

        return api;
    }

    private static async Task<Ok<PagedDto<AdminUserDto>>> ListUsersAsync(string? q, int? page, int? pageSize, AdminService admin, CancellationToken ct)
    {
        var (number, size) = CheckPaging(page, pageSize);
        return TypedResults.Ok(await admin.ListUsersAsync(q, number, size, ct));
    }

    private static async Task<Ok<AdminUserDto>> GrantAdminAsync(Guid id, AdminService admin, CancellationToken ct) =>
        TypedResults.Ok(await admin.GrantAdminAsync(id, ct));

    private static async Task<Ok<PagedDto<AdminUnitDto>>> ListUnitsAsync(string? q, int? page, int? pageSize, AdminService admin, CancellationToken ct)
    {
        var (number, size) = CheckPaging(page, pageSize);
        return TypedResults.Ok(await admin.ListUnitsAsync(q, number, size, ct));
    }

    private static (int Page, int PageSize) CheckPaging(int? page, int? pageSize)
    {
        var errors = new Dictionary<string, string[]>(StringComparer.Ordinal);
        if (page is < 1)
        {
            errors["page"] = ["out_of_range"];
        }

        if (pageSize is < 1 or > MaxPageSize)
        {
            errors["pageSize"] = ["out_of_range"];
        }

        return errors.Count > 0
            ? throw new DomainValidationException(ErrorCodes.ValidationFailed, errors)
            : (page ?? 1, pageSize ?? DefaultPageSize);
    }
}
