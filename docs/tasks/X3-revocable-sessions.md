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
