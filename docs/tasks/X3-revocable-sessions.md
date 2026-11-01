# X3: Revocable sessions (backend, auth)

**Wave v1.5 · no dependencies · model `opus`, effort `medium` (auth, model change, small surface) · migration by the coordinator**

## Goal
Fix audit finding S2 ([AUDIT.md](../AUDIT.md)). PROJECT D-53: "Wyloguj" ends all of the user's sessions.

## Read first
`docs/AUDIT.md` (S2) · PROJECT §2, D-53 · TECHNICAL §3.5 · API.md auth section · `Api/Hosting/AuthSetup.cs`, `Api/Features/Auth/AuthFeature.cs`, `Api/Auth/**`, `Core/Users/**`.

## Skills
`dotnet-webapi`, `optimizing-ef-core-queries`.

## Deliverables
- **Failing test first**: a cookie saved before logout still gets 200 on `/me` afterwards.
- `users.session_version` (int, default 0). **Model change: don't add a migration**; report it. The cookie carries the version as a claim.
- `CookieAuthenticationEvents.OnValidatePrincipal` compares it with the database, through a small cache (`IMemoryCache`, about 30 s, keyed by user). A mismatch, a user who no longer exists, or a cookie without the claim → reject the principal and clear the cookie, so the API answers 401. Older cookies without the claim therefore end once; that is accepted.
- Logout increments the version atomically (`ExecuteUpdate`) and evicts the cache entry, so the same instance rejects the old cookie at once. Other instances aren't a concern: there is one API instance (TECHNICAL §9). An anonymous logout stays as it is today.
- Sliding renewal keeps the claim.
- Keep the check cheap: a request that hits the cache makes no query. A test proves it, or the Report says how you checked.
- The frontend's existing 401 → `/logowanie` handling covers other devices. Check it; change nothing unless it is wrong.
- TECHNICAL §3.5 and API.md describe the behaviour; `openapi.yaml` if a response changes.

## Owns
`Api/Hosting/AuthSetup.cs`, `Api/Auth/**`, `Api/Features/Auth/**`, the `User` entity and its configuration (additive).

## Acceptance
- Integration: logout, then the old cookie → 401. Two "devices" (two logins) → logging out on one ends both. A new login after logout works. A cookie without the claim → 401. A deleted user → 401. Sliding renewal doesn't lose the session.
- `scripts/verify.sh --agent` is green.

## Report

### Summary
- Logout now ends all of a user's sessions (S2, PROJECT D-53). The cookie carries `users.session_version` as the claim `rl:sv`, and `OnValidatePrincipal` compares it with the database through a 30-second `IMemoryCache` entry per user (`Api/Auth/SessionVersions.cs`). A mismatch, a missing user, or a missing or unparsable claim rejects the principal and clears the cookie.
- Logout bumps the version with `ExecuteUpdate`, then evicts the cache entry. Anonymous logout still answers 401.
- Two cache races are closed. A version read before a logout is not cached if an eviction happened during the read, so it can't revive ended sessions. A cookie newer than the cached value is checked against the database, so a fresh login isn't rejected by a stale entry.
- Tests: `Auth/SessionRevocationTests.cs` (14 tests) covers every acceptance case. The sliding renewal test uses the fake clock: the renewed cookie outlives the original's 30 days, and logout ends it.
- Cheap check, how it was verified: there is no query-counting test. `CachedVersion_AnswersWithoutTheDatabase_UntilTheEntryIsGone` changes the version in the database behind the API; the old cookie still gets 200 until the entry is evicted, which a request that read the database could not do. This shows the session check doesn't read the database on a hit; it doesn't count queries.

### Deviations
- **Frontend changed, outside Owns.** The task says to change nothing unless the 401 handling is wrong. It was wrong in one place: `session.logout()` disables the redirect, so "Wyloguj się" on a device already logged out elsewhere showed an error toast and stayed on the profile page. A 401 from logout now counts as logged out (`session.svelte.ts`, with a failing Playwright test first). Other 401s already redirect to `/logowanie`.
- `/auth/logout`'s summary and description changed, though no response did, because "End the session" was no longer true. `schema.d.ts` is regenerated for that.
- The 30-second lifetime itself has no test: `IMemoryCache` runs on the real clock, and tests evict the entry instead. The value is set in `SessionVersionCache.Lifetime`.

### Model changes
**The coordinator must add a migration:** `users.session_version`, `int`, not null, default 0 (`User.SessionVersion`, `HasDefaultValue(0)` in `UserConfiguration`). No migration is included, so `MigrationsAreInSync` fails until it exists. Deploy effect: cookies issued before this release have no claim, so every user is signed out once (accepted by the task).

### Contract changes
`docs/API.md`: logout row (all sessions, 401) and a new "Ended sessions" paragraph in §1. `docs/api/openapi.yaml`: logout summary and description only. No status code or schema changed. `TECHNICAL.md` §3.5 describes the behaviour.

### Dependencies added
None. `IMemoryCache` comes with the ASP.NET Core shared framework.

### Requests for other tasks
None.

### Follow-ups
- A deleted user's cookie can keep working for up to 30 seconds if the entry is cached. Any future account deletion should call `SessionVersions.RevokeAllAsync` or `SessionVersionCache.Evict`.
- A second API instance would notice a logout only after up to 30 seconds (TECHNICAL §9 has one instance).
- Decisions for `docs/AGENT_DECISIONS.md`: the logout 401 counts as logged out; a database failure during the session check surfaces as an error rather than anonymous access.
