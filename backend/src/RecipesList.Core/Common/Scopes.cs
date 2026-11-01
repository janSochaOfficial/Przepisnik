using System.Data.Common;
using System.Transactions;
using Microsoft.EntityFrameworkCore;

namespace RecipesList.Core.Common;

/// <summary>
/// The only place a <see cref="TransactionScope"/> is created. A default scope is serializable, and under it
/// concurrent writers fail with a serialization error (a 500) instead of re-checking against the committed row; every
/// transaction here runs at read committed instead (audit B7). A check-then-write inside one needs a unique constraint,
/// a row lock or an atomic statement to stay correct.
/// </summary>
public static class Scopes
{
    private static readonly TransactionOptions ReadCommittedOptions = new() { IsolationLevel = IsolationLevel.ReadCommitted };

    /// <summary>A read-committed scope that flows across <c>await</c>; joins an outer scope, which must be one of these too.</summary>
    public static TransactionScope ReadCommitted() =>
        new(TransactionScopeOption.Required, ReadCommittedOptions, TransactionScopeAsyncFlowOption.Enabled);

    /// <summary>
    /// Whether the save failed on a unique or primary-key violation (SQLSTATE 23505), as opposed to a serialization
    /// failure, a deadlock or a lost connection. Core has no database provider package, so the code is read from
    /// <see cref="DbException.SqlState"/>.
    /// </summary>
    public static bool IsUniqueViolation(DbUpdateException exception)
    {
        ArgumentNullException.ThrowIfNull(exception);
        return exception.InnerException is DbException { SqlState: "23505" };
    }
}
