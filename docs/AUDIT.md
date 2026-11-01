# Code audit and fix plan (2026-11-01, main at f582b43)

**Status legend.** *Confirmed*: reproduced against a running API on a throwaway database. *Read*: found by reading the code, not reproduced.

**Coverage.** Read closely: startup, middleware, auth, admin, fridges, deductions, shopping list, images, web import, file import endpoints, deployment. Skimmed or not read: `VariantEngine`, `VariantService`, `lib/domain/matching.ts`, and most Svelte components. A clean result here says nothing about those.

**Tools.** `npm audit`: 0 in production dependencies, 23 in dev-only (8 low, 15 moderate). `dotnet list package --vulnerable`: none. `jscpd` was blocked (it downloads outside code), so duplication comes from a local script (exact 10-line windows: 1.2 % of 18 958 lines) plus reading. That script misses near-duplicates.

## 1. Findings

### Bugs

| # | Severity | Problem | Where | Status |
|---|---|---|---|---|
| B1 | 🔴 Critical | **Any fridge member can permanently break a shared fridge's item list.** A `packageAmount` of `1e27` passes validation and is saved, then `RemainingAmount` overflows `decimal`. The POST returns 500 with the row already committed, and every later `GET /fridges/{id}/items` returns 500. `1e26` still works. The UI can't remove the row because the list never loads. | `Core/Fridges/FridgeItemService.cs:144`, `FridgeModels.cs:27`, `DeductionAllocator.cs:69` | Confirmed |
| B2 | 🟠 Major | **Large amounts give a 500 elsewhere.** Two huge shopping amounts overflow on merge, and a huge `kg` quantity on a recipe fails on create. Values like `1e24` kg are accepted into public recipes. | `ShoppingListService.cs:456`, `Quantity.cs:40` | Confirmed |
| B3 | 🟠 Major | **Large `page` values give a 500.** `(page - 1) * pageSize` wraps negative, and PostgreSQL rejects the offset (`2201X`). `page=30000000` is enough. | `RecipeQueries.cs:64`, `AdminService.cs:26,66`, `FavoriteService.cs:111`, `VariantService.cs:79` | Confirmed on recipes, favourites, admin users; Read on the rest |
| B4 | 🟠 Major | **A NUL character gives a 500** (`22021`), in JSON text and in query strings. Tried on fridge name, recipe search and tag search; nothing filters control characters outside web import. | Every text input | Confirmed on those three |
| B5 | 🟠 Major | **Product merge leaves duplicate ingredients.** A recipe with both products ends up listing `woda` twice. `DeductionService.cs:224` rejects duplicate products in one deduction, so cooking such a recipe may fail unless the UI combines the rows (not checked). | `Api/Features/Catalog/ProductAdmin.cs:78` | Duplicate confirmed; effect not checked |
| B6 | 🟠 Major | **A measure-kind change can corrupt variants.** The "is it in use" check ignores variant ingredient operations and custom units. Merge compares only `MeasureKind`, not sizes or piece data. | `ProductAdmin.cs:95`, `:71` | Read |
| B7 | 🟡 Minor | **Default `TransactionScope` means Serializable.** This is the same bug class that made `Cooked_SimultaneousRequests` fail in C1: concurrent writers can get a 500 from a serialization failure. In `UserAccounts`, such a failure is taken for "another login won", and the follow-up throws "user vanished". | `RecipeImporter.cs:59`, `RecipeService.cs:125`, `UserAccounts.cs:70` | Read |
| B8 | 🟡 Minor | **Multi-step writes with no transaction.** A failure part-way through leaves a reset default fridge on a fridge that still exists, or a member removed with a stale default. | `FridgeService.cs:120`, `:234` | Read |
| B9 | 🟡 Minor | **Deducting counts a cook on an archived recipe**, while `CookAsync` refuses it with 409. PROJECT §4 calls archived recipes read-only. | `DeductionService.cs:105` | Read |

### Security

| # | Severity | Problem | Where | Status |
|---|---|---|---|---|
| S1 | 🟠 Major | **Private photos are readable by any signed-in user who has the id**, while the recipe itself returns 404. Ids are hard to guess, so the exposure is a leaked or remembered link: access never ends, even after a recipe goes private or someone leaves a fridge. `Cache-Control: public` for a year also lets a shared cache serve them without a login. | `ImagesFeature.cs:40`, `:138` | Confirmed (anonymous without a cache gets 401) |
| S2 | 🟠 Major | **Logout doesn't end the session.** The old cookie still returned 200 on `/me` after logout, and sessions slide for 30 days. A stolen cookie can't be revoked. | `Hosting/AuthSetup.cs:29` | Confirmed |
| S3 | 🟠 Major | **Image memory exhaustion.** The limit of 100 million pixels means about 400 MB per decode, and more when EXIF rotation copies the bitmap. A 10 MB PNG can reach it, nothing limits concurrent decodes, and uploads allow 30 per minute per user. | `Core/Images/ImageLimits.cs:21`, `ImagePipeline.cs` | Read |
| S4 | 🟡 Minor | **No general rate limit or quota.** Only auth, images and import are limited. A user can add unlimited products and tags to the shared catalog, and unlimited image storage. | `Hosting/RateLimiting.cs` | Read |
| S5 | 🟡 Minor | **`/auth/config`, login and logout share one 10-per-minute limit per IP**, so a household or office behind one address can lock itself out of the login page. | `AuthFeature.cs` | Read |
| S6 | 🟡 Minor | **Production has a default database password** (`recipes`). The database port isn't published, which limits the damage. | `deploy/compose.yaml:13` | Read |
| S7 | 🔵 Low | **Floating image tags** (`postgres:18`, `caddy:2-alpine`, `node:24-alpine`), and the Caddy container runs as root. | `deploy/` | Read |
| S8 | 🔵 Low | **The session cookie is `Secure` in production**, so sign-in can't work over plain `http://` on a LAN address, though `SITE_ADDRESS=:8080` suggests it can. Needs a note in `deploy/README.md`. | `AuthSetup.cs`, `deploy/` | Read |

**Checked, nothing found:** CSRF header, SSRF guard in web import (and live blocked-address tests), SQL parameterization, `{@html}` (none), open redirect through `next`, image file paths, invite tokens (256 random bits), Google token validation, admin checks, fridge membership and "stranger gets 404", dev-login being off in production.

### Repeated code

| # | What | Copies | Fix |
|---|---|---|---|
| D1 | Paging validation | `RecipesFeature`, `AdminFeature`, `FavoritesFeature`, `VariantsFeature` | One `Paging.Validate`, which also fixes B3 |
| D2 | Saving an `Image` row after storage, with cleanup on failure | `ImagesFeature`, `WebImportService`, `RecipeImporter` | One `ImageRecords.StoreAsync` |
| D3 | Capped stream read | `LocalDiskImageStorage`, `TransferFeature`, `SafeWebPageFetcher` | One `CappedRead` helper |
| D4 | `EscapeLike` | `RecipeQueries`, `NameSearch` | Keep `NameSearch` |
| D5 | Hand-built `Dictionary<string, string[]>` errors (31 uses) | Across the API | Use the existing `ValidationErrors` |
| D6 | Building a `FridgeItem` | `FridgeItemService.CreateAsync`, `CreateManyAsync` | One private factory; `CreateAsync` can call `CreateManyAsync` |
| D7 | Shopping list sort order | `ShoppingListService.ListAsync`, `CompleteAsync` | One ordering helper |
| D8 | The "shares a fridge" rule, in the file that says it is the single place | `VisibilityRules` (twice) | One expression helper; needs care to stay translatable to SQL |
| D9 | Product form | `ProductEditDialog`, `NewProductDialog` | Shared `ProductFields.svelte` |
| D10 | DTO shapes | `VariantDtos.cs:131` and `:210`; `CatalogDtos` and `FridgeDtos` | Shared records where the contract matches |

## 2. Fix plan

Follows `docs/COORDINATOR.md`: at most 2 agents at once, each in a worktree, bug fixes start with a failing test, migrations only by the coordinator. Task files don't exist yet.

| Order | Task | Fixes | Model / effort | Migration | Notes |
|---|---|---|---|---|---|
| 1 | **X1 Input limits** | B1, B2, B3, B4, D1 | sonnet / medium | No | Shared maximum for amounts, applied on write and on file import; reject control characters in one place; safe paging. Reading an existing oversized row must not crash. Contract: new validation errors in API.md + openapi. |
| 1 | **X2 Image access** | S1 | opus / high | No | An image is readable by its owner, or when a recipe or variant the caller can see references it. Switch to `private` caching. Needs a query per image, so check list pages and the PDF and export paths. Stranger gets 404. |
| 2 | **X3 Revocable sessions** | S2 | opus / medium | Yes | Session version on the user, in the cookie, checked per request with a short cache. Logout bumps it, which ends all of a user's devices. |
| 2 | **X4 Resource limits** | S3, S4, S5 | sonnet / medium | No | Lower the pixel limit (proposal: 40 million), one semaphore around decoding, a per-user limit on writes, a separate limit for `/auth/config`. Storage quota is a follow-up. |
| 3 | **X5 Transactions** | B7, B8, B9 | sonnet / medium | No | Read committed for all scopes via one helper; wrap the fridge writes; a failing concurrency test first. B9: refuse the count, keep the deduction. |
| 3 | **X6 Product merge** | B5, B6 | opus / medium | Maybe | Combine duplicates when amounts convert; otherwise keep the rows and make deductions accept them. New decision log entry. Include variant ops and custom units in the in-use check. |
| 4 | **X7 Remove duplication** | D2–D10 | haiku / low | No | After X1, X2 and X4, which touch the same files. No behaviour change. D8 gets the visibility test matrix re-run. |
| 4 | **X8 Deployment** | S6, S7, S8 | haiku / low | No | Require `POSTGRES_PASSWORD` when `SITE_ADDRESS` is a real domain, or everywhere (X8 picks and documents); pin versions; non-root Caddy; README note. |
| 5 | **X9 Second audit** | Unread areas | sonnet / medium | No | Variant engine, matching, the recipe editor and the remaining Svelte components. |

**After X1 is merged:** check real databases for rows above the new limit before relying on it. Nothing here touches non-local data without approval.

**Decisions taken while planning** (per the decision priority; change any by editing this file):
- X3 ends all of a user's sessions on logout. It is the simplest rule, and per-device sessions need a new table.
- X2 keeps images behind login and checks access. It costs a query and browser-only caching, but it matches PROJECT §4.4.
- `npm audit` findings are dev-only, so they are left for normal dependency updates.
