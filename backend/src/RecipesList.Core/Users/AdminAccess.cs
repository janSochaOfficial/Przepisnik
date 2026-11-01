using Microsoft.EntityFrameworkCore;
using RecipesList.Core.Common;

namespace RecipesList.Core.Users;

/// <summary>
/// The one admin check. It reads the database, not the session cookie: a session slides for 30 days, and a grant must
/// work on it at once (PROJECT §2.1) and agree with <c>/me</c>. Only the code paths that care pay for the query.
/// </summary>
public interface IAdminAccess
{
    /// <summary>Whether the caller is an admin right now.</summary>
    Task<bool> IsAdminAsync(CancellationToken ct);

    /// <summary>Throws 403 <c>admin.required</c> unless the caller is an admin right now.</summary>
    Task RequireAdminAsync(CancellationToken ct);
}

/// <inheritdoc />
public sealed class AdminAccess(IAppDbContext db, ICurrentUser currentUser) : IAdminAccess
{
    /// <inheritdoc />
    public Task<bool> IsAdminAsync(CancellationToken ct) =>
        db.Users.AsNoTracking().AnyAsync(u => u.Id == currentUser.Id && u.IsAdmin, ct);

    /// <inheritdoc />
    public async Task RequireAdminAsync(CancellationToken ct)
    {
        if (!await IsAdminAsync(ct))
        {
            throw new ForbiddenException(ErrorCodes.AdminRequired);
        }
    }
}
