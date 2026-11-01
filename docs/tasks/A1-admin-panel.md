# A1: Admin panel, promoting users (full stack)

**Wave v1.4 · no dependencies · model `opus`, effort `medium` (authorization and a model change; the UI is ordinary)**

## Goal
PROJECT §2, §2.1, §7.3, §5.6 (D-46). A panel at `/admin` for admins: Użytkownicy (promote), Produkty (edit, merge), Jednostki (edit). On Profil, the title **Administrator** under the picture and a **"Panel administratora"** button.

## Read first
PROJECT §2, §2.1, §5.6, §7, §11 · API §1, §2, §2.1, §9 · `Core/Users/UserAccounts.cs`, `User.cs`, `Api/Auth/AppClaims.cs`, `HttpCurrentUser.cs`, `Api/Features/Auth/AuthFeature.cs`, `Api/Features/Users/**`, `Features/Catalog/ProductAdmin.cs`, `ProductCatalog.cs`, `Features/Units/UnitAdmin.cs` · frontend `routes/profil/+page.svelte`, `components/catalog/NewProductDialog.svelte`, `ProductPicker.svelte`, `components/units/NewUnitDialog.svelte`, `lib/state/session.svelte.ts`, `components/shell/nav.ts`.

## Skills
`dotnet-webapi`, `optimizing-ef-core-queries`, `svelte-core-bestpractices`, `svelte-code-writer` (autofixer on every changed `.svelte` / `.svelte.ts`).

## Two existing behaviours that would break this feature (fix both, with failing tests first)
1. **`UserAccounts.RefreshAsync` does `user.IsAdmin = login.IsAdmin`**, so the next login wipes a grant. Store the grant separately (below): effective admin = in the configured list **or** granted. Removing someone from `Admin__Emails` must still revoke at next login when they have no grant.
2. **`HttpCurrentUser.IsAdmin` reads a claim fixed at login**, and sessions slide for 30 days, so a promoted user would see "admin" from `/me` yet get 403 until logging in again. A grant must work on the target's **existing session**. Choose the mechanism (e.g. a database check in an admin guard, or refreshing the claim in cookie validation) and justify it in the Report. Don't add a query to every ordinary request if a guard does the job. All admin checks, including "admin creates a verified product" in `ProductCatalog`, must agree with `/me`.

## Model changes (report them; no migration, plan §4.2)
`users.admin_granted boolean not null default false` (or an equivalent you justify). The coordinator generates the migration.

## Contract (API.md + openapi.yaml together, then `npm run gen:api`)
| Method | Path | Body / query | Response | Errors |
|---|---|---|---|---|
| GET | `/admin/users` | `q?` (nickname), `page`, `pageSize` | `200 Paged<AdminUser>`, onboarded users only, by nickname | 403 `admin.required` |
| PUT | `/admin/users/{id}/admin` | — | `200 AdminUser`, idempotent | 403 `admin.required`, 404 `user.not_found` (unknown or not onboarded) |
| GET | `/admin/units` | `q?`, `page`, `pageSize` | `200 Paged<AdminUnit>`: every custom unit, whatever its scope (`GET /units` can't list single-product ones), with its product name and enough to prefill `CustomUnitWrite` | 403 `admin.required` |

```ts
type AdminUser = { id: Uuid; nickname: string; avatarUrl?: string; isAdmin: boolean; createdAt: DateTime };  // never an email
```
Add `user.not_found` to API §9 if missing. Existing `PUT /admin/products/{id}`, `POST /admin/products/{id}/merge` and `PUT /admin/units/{id}` stay as they are.

## Owns
`Core/Users/**`, `Api/Auth/**`, `Api/Features/Users/**`, a new `Api/Features/Admin/**`, the admin check in `ProductAdmin.cs`, `ProductCatalog.cs`, `UnitAdmin.cs`, API §1, §2 and §2.1 additions, `backend/http/`; frontend `routes/admin/**`, `components/admin/**`, new `i18n/pl/admin.ts` (registered in `index.ts`), `routes/profil/+page.svelte`, `i18n/pl/profile.ts`, admin mocks and specs.

## Deliverables
- **Route guard:** `/admin` for a non-admin shows the app's not-found error page and fetches nothing from `/admin/*`.
- **Użytkownicy:** debounced search, paging, Administrator mark, promote with a `ConfirmDialog` naming the user; the row updates in place. No revoke control, no email.
- **Produkty:** search with `GET /products`, edit in a form with every `ProductWrite` field (reuse `NewProductDialog` if it extends cleanly), show verified or user-added; merge with `ProductPicker` and a confirmation naming both products. Map `product.duplicate`, `product.invalid_combination`, `product.merge_incompatible` to Polish messages. Exclude the source from the merge target.
- **Jednostki:** search, paging, edit name, forms and amount; scope shown read-only; `unit.in_use` and `validation.failed` shown clearly.
- **Profil:** "Administrator" directly under the avatar (the layout may need a small column change), and the button before the log-out section. Neither appears for others.
- The tabs follow `?tab=`, like the catalog's URL state, and work at 360 px.

## Acceptance
- Failing-first: a granted admin signs in again and stays admin; the promoted user's existing session succeeds on `PUT /admin/products/{id}` without a new login, and `POST /products` by them creates a verified product.
- Integration: every new endpoint → 403 for non-admins and 401 anonymous; a configured admin removed from config without a grant loses admin at next login, with a grant keeps it; not-onboarded users absent from the list and 404 on grant; idempotent grant; **no `email` anywhere in `AdminUser`** (assert the raw JSON); `/admin/units` includes single-product units; responses validate against the contract; `MigrationsAreInSync` is skipped as usual.
- Playwright: admin sees the title and button on Profil, non-admin sees neither and `/admin` is not-found; promote flow; edit and merge a product; edit a unit, with `unit.in_use` shown; axe light + dark on each tab, mobile and desktop.
- `scripts/verify.sh --agent` is green.

## Report

### Summary
Admin panel at `/admin` (Użytkownicy, Produkty, Jednostki; `?tab=`), the Administrator title and "Panel administratora" button on Profil, and three new endpoints: `GET /admin/users`, `PUT /admin/users/{id}/admin`, `GET /admin/units`.

- **Logins no longer wipe a grant.** `users.admin_granted` is stored apart from the configured list; `IsAdmin` stays the effective flag, and a login sets it to `configured || granted`.
- **Existing sessions (mechanism).** A new `IAdminAccess` (`Core/Users/AdminAccess.cs`) reads `users.is_admin` from the database. `ProductAdmin`, `UnitAdmin`, `ProductCatalog.CreateAsync` and the `/admin` group filter all use it, so they always agree with `/me`, which reads the same column. Refreshing the claim in cookie validation was rejected because it adds a query to every request; with the guard, only admin paths and `POST /products` pay for one. The `rl:admin` claim and `ICurrentUser.IsAdmin` are gone, so a stale check can't be written by accident.
- **Consequence.** A user removed from the configuration loses admin on all their sessions at their next login, not only the session that logged in.

### Deviations
- **`Core/Common/ICurrentUser.cs` and `ErrorCodes.cs` are outside the Owns list.** I removed `ICurrentUser.IsAdmin` (no remaining users) and added `UserNotFound`. The task requires all admin checks to agree, and leaving the claim-backed property would have invited a stale check.
- **Merge target uses `Combobox`, not `ProductPicker`.** The task names `ProductPicker`, but it can't exclude the source and has a "Dodaj produkt" footer, and it isn't owned by this task. `MergeProductDialog` uses `Combobox` directly and filters out the source.
- **Product edit is a new `ProductEditDialog`, not an extended `NewProductDialog`.** The latter has no `pieceForms`, omits rather than clears optional fields, and isn't owned by this task.
- **`GET /admin/units` `q` matches the unit name or its product's name.** The task left the field's scope open.
- **`AdminUnit.equals` is `{ value, unit }`: the stored amount in its base unit (g, ml or piece).** The original entry (e.g. "1 szklanka") isn't stored. Integration tests confirm it round-trips without changing the amount. The edit form offers only units of the unit's own measure kind, so the UI can't change a global unit's kind.
- **Known race, accepted.** A login that overlaps a grant, for a user just removed from the configuration, can leave `is_admin = false` with `admin_granted = true` until their next login. It requires both events at once and corrects itself.

### Model changes
`User.AdminGranted` → `users.admin_granted boolean not null default false`. No migration added; the coordinator generates it. Existing rows need no data fix, since every current admin came from the configuration.

### Contract changes
API §1 (`/admin/users`, `/admin/users/{id}/admin`, `AdminUser`, admin rule), §2 (admin check note), §2.1 (`/admin/units`, `AdminUnit`), §9 (`user.not_found`), with `openapi.yaml` and `schema.d.ts` regenerated. `errors.ts` gained `user.not_found` (additive).

### Dependencies added
None.

### Requests for other tasks
None.

### Follow-ups
- `activeRoute` in `shell/nav.ts` returns null for `/admin`, so no nav item is highlighted there. Mapping it to `/profil` would need an edit to a file this task doesn't own.
- Record the deviations above in `docs/AGENT_DECISIONS.md` (not owned by this task).
- The Playwright tests run against a mocked API; I did not try the panel against a running backend.
- `verify.sh --agent` needed six full runs under machine load (load average 10-22, other agents running). Run 1 also caught a real defect of this task (a Polish word in a comment), fixed in `fix(admin)`; its other 25 failures, and all failures in runs 2, 3 and 5, were in files this task did not touch: 5 s Vitest timeouts (run 1), 30 s axe scan timeouts in the `cook-counts`, `servings`, `ui-showcase` and `recipe-view` specs (runs 2 and 3), and a 5 s `expect` wait in T2's `tag-filter` spec on mobile (run 5). The run 2 and run 5 failures passed when rerun alone. Runs 4 and 6 were green; run 6 is on the final base, with 2 Playwright tests skipped (project-specific). The tag-filter wait is not covered by main's new 60 s test timeout, so it may flake again under load.
