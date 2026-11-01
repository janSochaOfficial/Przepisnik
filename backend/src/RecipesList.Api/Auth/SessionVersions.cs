using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using RecipesList.Core.Common;

namespace RecipesList.Api.Auth;

/// <summary>
/// Each user's current session version, cached briefly so that a request costs no query. There is one API instance
/// (TECHNICAL §9), so evicting here is enough to end a session at once.
/// </summary>
internal sealed class SessionVersionCache(IMemoryCache cache)
{
    public static readonly TimeSpan Lifetime = TimeSpan.FromSeconds(30);

    private readonly Lock _gate = new();
    private long _evictions;

    /// <summary>Taken before reading the database, and handed back to <see cref="Store"/>.</summary>
    public long Evictions
    {
        get
        {
            lock (_gate)
            {
                return _evictions;
            }
        }
    }

    public bool TryGet(Guid userId, out int version) => cache.TryGetValue(Key(userId), out version);

    /// <summary>
    /// Caches a version read from the database, unless an eviction happened since the read: that value may predate a
    /// logout, and caching it would revive the ended sessions.
    /// </summary>
    public void Store(Guid userId, int version, long evictionsBeforeRead)
    {
        lock (_gate)
        {
            if (_evictions == evictionsBeforeRead)
            {
                cache.Set(Key(userId), version, Lifetime);
            }
        }
    }

    public void Evict(Guid userId)
    {
        lock (_gate)
        {
            _evictions++;
            cache.Remove(Key(userId));
        }
    }

    private static (string, Guid) Key(Guid userId) => ("session-version", userId);
}

/// <summary>Checks a session cookie against <c>users.session_version</c>, and ends all of a user's sessions (PROJECT D-53).</summary>
internal sealed class SessionVersions(IAppDbContext db, SessionVersionCache cache)
{
    /// <summary>False for a cookie without the claims, of a user who no longer exists, or issued before the last logout.</summary>
    public async Task<bool> IsCurrentAsync(ClaimsPrincipal principal, CancellationToken ct)
    {
        if (!Guid.TryParse(principal.FindFirst(AppClaims.UserId)?.Value, out var userId)
            || !int.TryParse(principal.FindFirst(AppClaims.SessionVersion)?.Value, out var version))
        {
            return false;
        }

        // A cookie newer than the cached value means the cache is behind, so only the database can answer.
        if (cache.TryGet(userId, out var cached) && version <= cached)
        {
            return version == cached;
        }

        var evictions = cache.Evictions;
        var current = await db.Users
            .Where(u => u.Id == userId)
            .Select(u => (int?)u.SessionVersion)
            .FirstOrDefaultAsync(ct);
        if (current is null)
        {
            return false;
        }

        cache.Store(userId, current.Value, evictions);
        return version == current;
    }

    /// <summary>Every cookie issued to this user so far stops working.</summary>
    public async Task RevokeAllAsync(Guid userId, CancellationToken ct)
    {
        try
        {
            await db.Users
                .Where(u => u.Id == userId)
                .ExecuteUpdateAsync(set => set.SetProperty(u => u.SessionVersion, u => u.SessionVersion + 1), ct);
        }
        finally
        {
            // Also on failure or cancellation: the update may have been committed, and a dropped entry is only a re-read.
            cache.Evict(userId);
        }
    }
}
