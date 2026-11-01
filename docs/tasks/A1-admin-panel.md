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
