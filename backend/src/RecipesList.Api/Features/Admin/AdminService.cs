using Microsoft.EntityFrameworkCore;
using RecipesList.Api.Features.Catalog;
using RecipesList.Api.Features.Recipes;
using RecipesList.Core.Common;
using RecipesList.Core.Users;

namespace RecipesList.Api.Features.Admin;

/// <summary>The admin panel's own data: registered users, grants and the full unit list (PROJECT §2.1).</summary>
/// <remarks>The caller is checked by the guard on the <c>/admin</c> group of <see cref="AdminFeature"/>.</remarks>
internal sealed class AdminService(IAppDbContext db)
{
    public async Task<PagedDto<AdminUserDto>> ListUsersAsync(string? q, int page, int pageSize, CancellationToken ct)
    {
        var users = db.Users.AsNoTracking().Where(u => u.Nickname != null);
        var term = NicknameRules.Normalize(q ?? "");
        if (term.Length > 0)
        {
            var pattern = "%" + NameSearch.EscapeLike(term) + "%";
            users = users.Where(u => EF.Functions.Like(u.NormalizedNickname!, pattern, NameSearch.LikeEscape));
        }

        var total = await users.CountAsync(ct);
        var items = await users
            .OrderBy(u => u.NormalizedNickname)
            .Skip(Paging.Offset(page, pageSize))
            .Take(pageSize)
            .ToListAsync(ct);
        return new PagedDto<AdminUserDto>([.. items.Select(AdminUserDto.From)], page, pageSize, total);
    }

    /// <summary>
    /// Makes an onboarded user an admin. The grant is stored apart from the configured list, also for someone who is
    /// an admin through it already, so they stay one when they are removed from the configuration.
    /// </summary>
    public async Task<AdminUserDto> GrantAdminAsync(Guid id, CancellationToken ct)
    {
        var user = await db.Users.FirstOrDefaultAsync(u => u.Id == id && u.Nickname != null, ct)
            ?? throw new NotFoundException(ErrorCodes.UserNotFound);

        if (!user.AdminGranted || !user.IsAdmin)
        {
            user.AdminGranted = true;
            user.IsAdmin = true;
            await db.SaveChangesAsync(ct);
        }

        return AdminUserDto.From(user);
    }

    public async Task<PagedDto<AdminUnitDto>> ListUnitsAsync(string? q, int page, int pageSize, CancellationToken ct)
    {
        var units = db.CustomUnits.AsNoTracking();
        var term = NameNormalizer.Normalize(q ?? "");
        if (term.Length > 0)
        {
            var pattern = "%" + NameSearch.EscapeLike(term) + "%";
            units = units.Where(u => EF.Functions.Like(u.NormalizedName, pattern, NameSearch.LikeEscape)
                || db.Products.Any(p => p.Id == u.ProductId && EF.Functions.Like(p.NormalizedName, pattern, NameSearch.LikeEscape)));
        }

        var total = await units.CountAsync(ct);
        var rows = await units
            .OrderBy(u => u.NormalizedName)
            .ThenBy(u => u.Id)
            .Skip(Paging.Offset(page, pageSize))
            .Take(pageSize)
            .Select(u => new { Unit = u, ProductName = db.Products.Where(p => p.Id == u.ProductId).Select(p => p.Name).FirstOrDefault() })
            .ToListAsync(ct);
        return new PagedDto<AdminUnitDto>([.. rows.Select(r => AdminUnitDto.From(r.Unit, r.ProductName))], page, pageSize, total);
    }
}
