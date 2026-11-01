# API contract v1

This is the human-readable source of truth. Task T00 transcribes it into `docs/api/openapi.yaml` (OpenAPI 3.1). From then on both files change together.
Conventions are in [TECHNICAL.md §3.3, §5](../TECHNICAL.md). Behaviour is in [PROJECT.md](../PROJECT.md).

- Base path: `/api/v1`. Every endpoint requires an authenticated session except those marked **public**.
- Every mutating request must send the header `X-Requested-With: fetch`.
- Types below use TypeScript notation. `Uuid` and `DateTime` (ISO 8601 UTC) are strings. `?` means the property may be `null` (properties are always present in responses).
- `Version` is a `number` (uint32 from Postgres `xmin`).

## 0. Common types

```ts
type Paged<T> = { items: T[]; page: number; pageSize: number; totalCount: number };

type MeasureKind = 'mass' | 'volume' | 'count';
type DisplayClass = 'weight' | 'liquid' | 'spice' | 'piece';
type ProductCategory = 'vegetables' | 'fruits' | 'meat' | 'fish' | 'dairy' | 'bakery' | 'dryGoods'
  | 'spices' | 'oilsVinegars' | 'sauces' | 'canned' | 'frozen' | 'drinks' | 'sweets' | 'other';
type BuiltInUnit = 'g' | 'kg' | 'ml' | 'l' | 'glass' | 'tbsp' | 'tsp' | 'drop' | 'pinch' | 'piece';
type Unit = BuiltInUnit | 'custom';   // 'custom' = a unit of the custom-unit catalog (§2.1, PROJECT §5.6)
type PieceSize = 'small' | 'medium' | 'large';
type LiquidUnits = 'kitchen' | 'metric';
type StepSection = 'prep' | 'instructions';
type FridgeRole = 'owner' | 'member';
type Visibility = 'private' | 'fridges' | 'public';   // PROJECT §4.4; resources the caller can't see answer 404

type PluralForms = { one: string; few: string; many: string; fraction: string };

type ProductRef = {               // embedded wherever a product is referenced
  id: Uuid; name: string; category: ProductCategory;
  measureKind: MeasureKind; displayClass: DisplayClass;
  hasSizes: boolean; allowHalf: boolean;
  gramsPerMl?: number; gramsPerPiece?: number;
  defaultPackageAmount?: number;  // base units
  pieceForms?: PluralForms;
  isVerified: boolean;            // read-only: seeded or admin-curated; user-added products are false (D-32)
};

type Quantity = {                 // as entered by the author
  value: number; unit: Unit;
  size?: PieceSize;               // only for unit 'piece' + hasSizes; not allowed with 'custom'
  customUnitId?: Uuid;            // required iff unit = 'custom'
  customUnit?: CustomUnitRef;     // read-only: embedded in every response that carries a custom quantity; ignored on write
};
type CustomUnitRef = {            // a custom unit (§2.1): "1 <name> = amount base units of measureKind"
  id: Uuid; name: string; forms: PluralForms;
  productId?: Uuid;               // null = a unit for every product
  measureKind: MeasureKind;
  amount: number;                 // base units of measureKind in one unit (g, ml or medium pieces)
};

type ContentBlock =
  | { type: 'text'; text: string }                         // plain text, \n preserved, ≤ 5000 chars
  | { type: 'image'; imageId: Uuid; caption?: string };    // caption ≤ 300 chars

type UserRef = { id: Uuid; nickname: string };
type TagRef = { id: Uuid; name: string; isSystem: boolean };
type UtensilRef = { id: Uuid; name: string };
```

**Input limits (PROJECT D-51).** They apply to every write path (fridge items single, bulk and update; shopping items; recipe and variant ingredients; custom units; product `gramsPerMl`, `gramsPerPiece`, `defaultPackageAmount`; file import; web import) and are checked before anything is saved:

- An entered amount is at most **1 000 000** in the unit it was entered in: `Quantity.value`, `packageAmount`, a shopping `amount`. The limit itself is accepted. Above it: 400 `validation.failed` with the field error `too_large` (on `…quantity.value` for a quantity, on the field itself otherwise). Base amounts computed from a quantity are not entered, so they may be larger (1 000 000 kg is 1 000 000 000 g). A deduction line (base units) is at most 10^15; a custom unit's `amount` (base units) is at most 10^15.
- A shopping-list add whose merged total would pass the limit does not fail and does not clamp: the new amount stays a separate entry.
- `page` is 1 to 1 000 000 and `pageSize` is 1 to 100 (every paged endpoint in this document), otherwise 400 `validation.failed` with `out_of_range` on that field. A page with no rows is a normal empty page.
- Control characters (U+0000 to U+001F and U+007F) are refused in any JSON property name or string, in any query-string key or value and in the path: 400 `request.invalid`. Tab, LF and CR are allowed inside JSON strings only. This includes recipe export files sent to the import endpoints.
- Rows stored before the limits existed may be larger. They are still listed (`remainingAmount` is the exact product) and can be edited down or deleted.

## 1. Auth and current user

| Method | Path | Body | Response | Errors |
|---|---|---|---|---|
| POST | `/auth/google` **public** | `{ idToken: string }` | `200 Me` + session cookie | 401 `auth.invalid_token` |
| POST | `/auth/dev-login` **public, Development/Testing only** | `{ email: string; nickname?: string }` | `200 Me` + cookie (sets the nickname if the user has none) | 404 outside dev/test, 400 `nickname.invalid`, 409 `nickname.taken` |
| POST | `/auth/logout` | — | `204`; ends **all** of the user's sessions, on every device (PROJECT D-53) | 401 |
| GET | `/me` | — | `200 Me` | 401 |
| PUT | `/me/nickname` | `{ nickname: string }` | `200 Me` | 409 `nickname.taken`, 400 `nickname.invalid` |
| GET | `/users/nickname-available?nickname=` | — | `200 { available: boolean }` | |
| PUT | `/me/settings` | `MeSettings` | `200 Me` | 404 `fridge.not_found` (defaultFridgeId must be one of my fridges) |
| GET | `/me/product-preferences` | — | `200 ProductPreference[]` | |
| GET | `/auth/config` **public** | — | `200 { googleClientId?: string; devLoginEnabled: boolean }` | |
| GET | `/admin/users` | `q?` (nickname), `page`, `pageSize` | `200 Paged<AdminUser>`: onboarded users only, by nickname | 403 `admin.required` |
| PUT | `/admin/users/{id}/admin` | — | `200 AdminUser`, idempotent | 403 `admin.required`, 404 `user.not_found` (unknown or not onboarded) |

```ts
type MeSettings = { liquidUnits: LiquidUnits; defaultFridgeId?: Uuid };
type Me = {
  id: Uuid; email: string; nickname?: string;   // nickname null ⇒ onboarding required
  avatarUrl?: string; isAdmin: boolean; settings: MeSettings;
};
type ProductPreference = { fromProductId: Uuid; toProductId: Uuid; weight: number };
type AdminUser = { id: Uuid; nickname: string; avatarUrl?: string; isAdmin: boolean; createdAt: DateTime };  // never an email
```
**Ended sessions.** After a logout on any device, a cookie issued earlier makes the request anonymous: a protected endpoint answers 401 `auth.required`, a public one works normally, and the response clears the cookie. The same goes for a cookie whose user no longer exists, or one issued before session versions existed.

**Admin (PROJECT §2.1).** `isAdmin` is true when the user's verified email is in `Admin__Emails` at their latest login, or another admin granted it with `PUT /admin/users/{id}/admin`. A grant takes effect on the target's existing sessions and survives later logins; there is no revoke. Every admin check reads the database, so it always agrees with `/me`.
When a user is created, a fridge named "Moja lodówka" is created too and set as `defaultFridgeId`.
Every endpoint other than `/auth/*`, `/me*` and `/users/nickname-available` returns `403 user.onboarding_required` while `nickname` is null.

## 2. Catalog (products, tags, utensils)

| Method | Path | Body / query | Response | Errors |
|---|---|---|---|---|
| GET | `/products` | `q?` (trigram + prefix on normalized name), `category?`, `limit` (≤ 50, default 20) | `200 ProductRef[]` | |

`POST /products` and every `/admin/*` endpoint treat the caller as admin exactly when `GET /me` says so (§1).

Ordering of `GET /products` with `q`: an exact normalized match first; then prefix, word-prefix and trigram-similar matches, in that order; **within each of those, verified products before user-added ones**; then similarity and name. Without `q`: verified first, then name. `POST /products` by an admin creates a verified product, by anyone else an unverified one; `PUT /admin/products/{id}` verifies the product.
| GET | `/products/{id}` | — | `200 ProductRef` | 404 `product.not_found` |
| POST | `/products` | `ProductWrite` | `201 ProductRef` | 409 `product.duplicate` + extension `existingId` |
| PUT | `/admin/products/{id}` | `ProductWrite` | `200 ProductRef` | 403 `admin.required`, 409 `product.duplicate`, 400 `product.invalid_combination` (`errors.measureKind: in_use`) when `measureKind` changes on a product in use |
| POST | `/admin/products/{id}/merge` | `{ targetId: Uuid }` | `204` | 403, 404, 400 `product.merge_incompatible` (measureKind differs) |
| GET | `/tags` | `q?`, `limit` | `200 TagRef[]` | |
| POST | `/tags` | `{ name: string }` (1–60 chars) | `201 TagRef` (or `200` with the existing tag on a normalized match) | 400 `tag.reserved` (`szybkie`) |
| GET | `/utensils` | `q?`, `limit` | `200 UtensilRef[]` | |
| POST | `/utensils` | `{ name: string }` (1–60 chars) | `201` / `200` existing | |

```ts
type ProductWrite = {
  name: string;                    // 2–80 chars
  category: ProductCategory; measureKind: MeasureKind; displayClass: DisplayClass;
  hasSizes: boolean; allowHalf: boolean;
  gramsPerMl?: number; gramsPerPiece?: number; defaultPackageAmount?: number;
  pieceForms?: PluralForms;
};
```
Validation: `displayClass` must fit `measureKind` (`weight`→`mass`; `liquid`/`spice`→`volume`; `piece`→`count`); `hasSizes` and `allowHalf` only for `count` → otherwise 400 `product.invalid_combination`.

### 2.1 Custom units (PROJECT §5.6, D-30)

| Method | Path | Body / query | Response | Errors |
|---|---|---|---|---|
| GET | `/units` | `productId?`, `q?`, `limit` (≤ 50, default 50) | `200 CustomUnitRef[]`: the units for every product, plus the ones for `productId` when given; product units first, then by name | |
| POST | `/units` | `CustomUnitWrite` | `201 CustomUnitRef`, or `200` with the existing unit (same normalized name and same scope) | 404 `product.not_found`, 400 `unit.invalid` (`equals` can't be converted for that product), 400 `validation.failed` |
| GET | `/admin/units` | `q?` (unit or product name), `page`, `pageSize` | `200 Paged<AdminUnit>`: every custom unit, whatever its scope, by name | 403 `admin.required` |
| PUT | `/admin/units/{id}` | `CustomUnitWrite` (the scope, `productId`, can't change) | `200 CustomUnitRef` | 403 `admin.required`, 404 `unit.not_found`, 400 `unit.in_use` (the amount changes and an ingredient, a variant op or a shopping-list item uses the unit), 400 `validation.failed` |

```ts
type CustomUnitWrite = {
  name: string;                   // 1–40 chars, trimmed
  forms: PluralForms;             // each 1–40 chars, trimmed
  productId?: Uuid;               // null = a unit for every product
  equals: { value: number; unit: BuiltInUnit; size?: PieceSize };   // "1 <unit> = equals"; value > 0
};
type AdminUnit = CustomUnitRef & {
  productName?: string;           // null = a unit for every product
  equals: { value: number; unit: BuiltInUnit };   // the stored amount in its base unit (g, ml or piece): sending it back in `CustomUnitWrite` keeps the amount unchanged
};
```
- **Stored amount.** For a product unit: the base amount of `equals` for that product (PROJECT §5.2), so it is in the product's measure kind. For a unit for every product: the native amount of `equals` in its own kind (`g`/`kg` → `mass`, volume units → `volume`, `piece` → `count`; sizes are ignored).
- **Converting** `{ value, unit: 'custom', customUnitId }` for a product: the native amount `value × amount` in the unit's `measureKind`, then the normal density / piece-weight conversion to the product's kind (§5.2). A product unit used with another product, or an impossible conversion → 400 `quantity.unit_incompatible`. An unknown `customUnitId` → 400 `validation.failed` (field code `unit.not_found` on the `…quantity` path).
- `PUT /admin/units/{id}` with `productId` different from the stored scope → 400 `validation.failed` (`productId: immutable`). A name that clashes with another unit of the same scope → 400 `validation.failed` (`name: duplicate`).
- When an admin merges products (§2), units bound to the source move to the target; on a name clash in the target's scope the moved unit is renamed with " (2)", " (3)", ….

## 3. Images

| Method | Path | Body | Response | Errors |
|---|---|---|---|---|
| POST | `/images` | `multipart/form-data` field `file` | `201 ImageInfo` | 400 `image.invalid_type`, 413 `image.too_large` |
| GET | `/images/{id}` | `?size=full\|thumb` (default `full`) | `200 image/webp` with `Cache-Control: private, max-age=86400` | 400 (`validation.failed`, invalid `size`), 404 `image.not_found` (also when the caller may not read it) |

```ts
type ImageInfo = { id: Uuid; url: string; thumbnailUrl: string; width: number; height: number };
// url = "/api/v1/images/{id}", thumbnailUrl = "/api/v1/images/{id}?size=thumb"
```
A photo is readable by its uploader, or by anyone who can see a recipe or variant that uses it as a cover or in a step (PROJECT D-52). Otherwise the answer is the same 404 as for an id that doesn't exist.
A recipe or variant can only reference photos its author can read. Anything else, an unknown id included, is 400 `image.not_owned`, with the offending paths in `errors`.

## 4. Recipes

| Method | Path | Body / query | Response | Errors |
|---|---|---|---|---|
| GET | `/recipes` | `q?`, `tags?` (comma-separated tag ids, AND), `author?` (`me` or user id), `visibility?`, `page`, `pageSize`, `sort` (`newest`\|`title`) | `200 Paged<RecipeSummary>` (only recipes visible to the caller) | |
| GET | `/recipes/{id}` | — | `200 RecipeDetail` | 404 `recipe.not_found` (also when not visible) |
| POST | `/recipes` | `RecipeWrite & { visibility: Visibility; sourceUrl?: string }` | `201 RecipeDetail` | 400 validation (including the form of `sourceUrl`), 400 `quantity.unit_incompatible`, 400 `image.not_owned`, 409 `recipe.import_locked` (`sourceUrl` with a visibility other than `private`) |
| POST | `/recipes/import-url` | `{ url: string }` (≤ 2048) | `200 RecipeImportDraft`; saves no recipe. Rate limit: as `/recipes/import` | 400 `import_url.invalid` (not an allowed address, including blocked targets), 422 `import_url.fetch_failed`, 422 `import_url.no_recipe`, 413 `import_url.too_large` |
| PUT | `/recipes/{id}` | `RecipeWrite & { version: Version; deleteVariants: boolean }` | `200 RecipeDetail` | 403 `recipe.not_author`, 409 `recipe.archived`, 409 `recipe.public_locked`, 409 `recipe.has_variants` (when variants exist and `deleteVariants` is false; extensions `variantCount`, `foreignVariantCount`), 409 `concurrency.conflict` |
| PUT | `/recipes/{id}/visibility` | `{ visibility: Visibility }` | `200 RecipeDetail` | 403 `recipe.not_author`, 409 `recipe.archived`, 409 `recipe.visibility_locked` (narrowing while other users have variants; extension `foreignVariantCount`), 409 `recipe.import_locked` (anything but `private` while `importLocked`) |
| POST | `/recipes/{id}/cooked` | `{ variantId?: Uuid }` ("Ugotowane!", PROJECT §9.1) | `200 CookResult` | 404 `recipe.not_found` (not visible), 404 `variant.not_found` (not of this recipe or not visible), 409 `recipe.archived`, 409 `cook.too_soon` (inside the 12 hours; extension `nextAllowedAt`) |
| PUT | `/recipes/{id}/favorite` | — | `204` (idempotent) | 404 |
| DELETE | `/recipes/{id}/favorite` | — | `204` (idempotent) | |
| DELETE | `/recipes/{id}` | — | `204` (deleted or archived, see PROJECT §4.4) | 403 |
| GET | `/recipes/{id}/export` | — | `200 RecipeExport` (variants limited to those visible to the caller) with `Content-Disposition: attachment; filename="<slug>.json"` | 404 |
| POST | `/recipes/import` | `RecipeExport` (≤ 25 MB) | `201 RecipeDetail` (recipe and variants are `private`) | 400 `import.invalid_format`, 400 `import.unsupported_version` |
| GET | `/recipes/import-matches` | `title` (1–150) | `200 RecipeSummary[]`: visible, non-archived recipes whose normalized title equals the normalized `title`; the caller's own first, then newest; at most 10 | 400 `validation.failed` |
| POST | `/recipes/{id}/variants/import` | `RecipeExport` (same limits and rate limit as `/recipes/import`) | `201 VariantImportResult` when at least one variant was created, otherwise `200` | 404 `recipe.not_found`, 409 `recipe.archived`, 400 `import.locked_source` (the file has `importLocked: true`; nothing is created), 400 / 413 as for import |

Archived recipes are excluded from `GET /recipes`. `GET /recipes/{id}` still returns them, with `isArchived: true` and `canEdit: false`, to the author and to authors of their variants. They are read-only: `PUT /recipes/{id}` and `PUT /recipes/{id}/visibility` return 409 `recipe.archived` (D-27).
**Import as variants (PROJECT §4.7, D-35):** the file's recipe becomes the variant "Wersja @<authorNickname>" of `{id}` and each file variant (resolved against the file's recipe) another one with its own name. Each is aligned with the target in order (ingredients: longest common subsequence on product; steps, per section: on normalized text, with unmatched steps between anchors paired by position as replacements; utensils as a set; a time the file leaves empty keeps the target's) and diffed like the variant editor (D-12, D-20). A candidate with no changes, or whose resolved form equals an existing variant of the target visible to the caller or one created earlier in the same import, is skipped. Created variants are private, owned by the caller, carry the import footer (§8) and get " (2)", " (3)" on a name clash among the caller's variants of the target. Photos byte-identical to the export of a photo the target (or a visible variant of it) already shows are reused; the cover is ignored.

```ts
type VariantImportResult = { recipeId: Uuid; variants: VariantSummary[]; skipped: number };   // variants: the created ones, in file order
```

**Import from a web page (PROJECT §4.8, D-50):** `POST /recipes/import-url` fetches the page and reads its schema.org `Recipe` (JSON-LD). Only `http` / `https` on ports 80 and 443 without credentials are fetched, and every address is checked at connect time (no private, loopback, link-local or otherwise non-public targets; at most 3 redirects, each checked again; 10 s per fetch; 5 MB for a page, 10 MB for the cover). An error carries only its code.

```ts
type RecipeImportDraft = {
  sourceUrl: string;              // the final address after redirects
  title: string; description?: string;
  coverImage?: ImageInfo;         // saved through the normal image pipeline; unreferenced ones are cleaned up as usual. A failed cover fetch leaves it empty
  prepMinutes?: number; cookMinutes?: number; servings?: number;
  tags: string[];                 // names; new ones are created only by the normal save path; `szybkie` never appears
  ingredients: {
    rawText: string;              // the line as the page has it; shows an amount that could not be parsed
    productName?: string;         // the name parsed from the line, still inflected; prefills the product field when `product` is null
    product?: ProductRef;         // an existing catalog entry; the import never creates one
    quantity?: Quantity;          // null when "do smaku", unparseable, or not convertible for the matched product
    note?: string;
  }[];
  prepSteps: { text: string }[]; instructionSteps: { text: string }[];
};
```
Saving sends `POST /recipes` with `sourceUrl` and `visibility: private`, which stores the source and sets the lock. `PUT /recipes/{id}` clears `importLocked` only when the saved content really differs: title, description, cover, times, servings, tags, utensils, ingredients (product, quantity, note, optional, order) or steps. A no-op `PUT` and adding a variant leave it locked, `PUT /recipes/{id}` ignores `visibility` and `sourceUrl`, and `sourceUrl` is never cleared.

**Direct edit rules (PROJECT §4.5):** `PUT /recipes/{id}` on a `public` recipe → 409 `recipe.public_locked`. If variants exist, the client first gets 409 `recipe.has_variants`, shows the confirmation, then retries with `deleteVariants: true`. The server then deletes all variants (and their favourites and remembered picks) in the same transaction as the update.

```ts
type RecipeSummary = {
  id: Uuid; title: string; author: UserRef; coverImage?: ImageInfo;
  visibility: Visibility; isFavorite: boolean;
  tags: TagRef[]; prepMinutes?: number; cookMinutes?: number;
  variantCount: number;           // variants visible to the caller
  createdAt: DateTime; updatedAt: DateTime;
};

type Ingredient = {
  id: Uuid; product: ProductRef;
  quantity?: Quantity;            // null ⇒ "do smaku"
  baseAmount?: number;            // server-computed canonical amount (g | ml | medium pieces); null iff quantity null
  note?: string; optional: boolean;
};
type Step = { id: Uuid; blocks: ContentBlock[] };

type RecipeDetail = {
  id: Uuid; version: Version; isArchived: boolean;
  visibility: Visibility; isFavorite: boolean;
  canEdit: boolean;               // caller is author && visibility !== 'public' && !isArchived
  totalVariantCount: number;      // all variants, including ones hidden from the caller (author only; others get 0)
  foreignVariantCount: number;    // variants by other users (author only; others get 0)
  title: string; description?: string; coverImage?: ImageInfo;
  author: UserRef; prepMinutes?: number; cookMinutes?: number;
  servings?: number;              // 1–100, null when not stated (PROJECT §5.7)
  tags: TagRef[];                 // includes system tag 'szybkie' when applicable
  utensils: UtensilRef[];
  ingredients: Ingredient[]; prepSteps: Step[]; instructionSteps: Step[];
  sourceUrl?: string;             // the page it was imported from (PROJECT §4.8), http(s); kept after edits
  importLocked: boolean;          // imported and not yet edited with a real change: stays private
  cookCount: number;              // the total: base and variants (D-42)
  myLastCountedCookAt?: DateTime | null;   // the caller's last counted cook of this recipe (any variant); the client derives the 12-hour state (D-43)
  variantCount: number;           // visible to the caller
  createdAt: DateTime; updatedAt: DateTime;
};

// POST /recipes/{id}/cooked (no fridge involved). Counts like a deduction: the recipe's total plus the shown variant's
// count, or the base's own count without a variant (D-42). One user's cooks of one recipe (any variant) count at most
// once per 12 hours, decided by one atomic statement so simultaneous requests cannot both count (D-43).
type CookResult = { counted: true; recipeCookCount: number; variantCookCount?: number; nextAllowedAt: DateTime };

type IngredientWrite = {
  id?: Uuid;                      // keep existing id on edit (needed for variant ops!); omit for new rows
  productId: Uuid; quantity?: Quantity; note?: string; optional: boolean;
};
type StepWrite = { id?: Uuid; blocks: ContentBlock[] };   // ≥ 1 block
type RecipeWrite = {
  title: string; description?: string; coverImageId?: Uuid;
  prepMinutes?: number; cookMinutes?: number;             // 0–2880
  servings?: number | null;                                // 1–100 ("Liczba porcji"); outside → 400 validation.failed
  tagIds: Uuid[];                                          // system tags ignored
  utensilIds: Uuid[];
  ingredients: IngredientWrite[];                          // 1–100
  prepSteps: StepWrite[]; instructionSteps: StepWrite[];  // 0–50 each; instructions ≥ 1
};
```
**Id stability:** on `PUT`, rows sent with an `id` that exists in the recipe are updated in place. Rows without an id are created, and missing rows are deleted.

## 5. Variants

| Method | Path | Body / query | Response | Errors |
|---|---|---|---|---|
| GET | `/recipes/{id}/variants` | — | `200 VariantSummary[]` (visible to the caller) | 404 |
| GET | `/variants` | `author=me` (required in v1), `page`, `pageSize` | `200 Paged<VariantSummary>` (includes variants whose base is no longer visible, with `baseAvailable: false`) | |
| GET | `/variants/{id}` | — | `200 VariantDetail` | 404 `variant.not_found` (also when the variant or its recipe isn't visible; the author always gets it) |
| GET | `/variants/{id}/resolved` | — | `200 ResolvedRecipe` | 404 |
| POST | `/recipes/{id}/variants` | `VariantWrite` | `201 VariantDetail` | 404 (recipe not visible), 400 `variant.no_changes`, 400 `quantity.unit_incompatible`, 409 `variant.name_taken` |
| PUT | `/variants/{id}` | `VariantWrite & { version: Version }` | `200 VariantDetail` | 403 `variant.not_author`, 409 |
| PUT | `/variants/{id}/visibility` | `{ visibility: Visibility }` | `200 VariantDetail` (new `version`) | 403 `variant.not_author`, 404 `variant.not_found`. Never locked (PROJECT §6.1) |
| PUT | `/variants/{id}/favorite` | — | `204` (idempotent) | 404 |
| DELETE | `/variants/{id}/favorite` | — | `204` (idempotent) | |
| DELETE | `/variants/{id}` | — | `204` | 403 |
| GET | `/recipes/{id}/variant-matrix` | — | `200 VariantMatrix` | 404 |
| GET | `/recipes/{id}/my-selection` | — | `200 Selection` or `204` if none | |
| PUT | `/recipes/{id}/my-selection` | `SelectionWrite` | `200 Selection` | 400 `selection.unknown_slot` (unknown keys are dropped with a warning instead of failing if they reference deleted variants) |

**Writing variants (D-12):** the client sends the *full edited recipe*, and the server diffs it against the current base.

```ts
type VariantWrite = {
  name: string;                 // 1–80 chars, unique per recipe per author
  description?: string;
  visibility: Visibility;       // effective audience = recipe audience ∩ variant audience (PROJECT §6.1)
  recipe: Omit<RecipeWrite, 'title' | 'description' | 'coverImageId' | 'tagIds'>;  // edited copy; ids of base rows must be kept
};
// recipe.servings: the diff stores a servings override only when it differs from the base's; null (cleared) inherits.

type IngredientOp =
  | { op: 'modify'; targetId: Uuid; productId: Uuid; quantity?: Quantity; note?: string; optional: boolean }
  | { op: 'remove'; targetId: Uuid }
  | { op: 'add'; id: Uuid; afterId?: Uuid; productId: Uuid; quantity?: Quantity; note?: string; optional: boolean };
type StepOp =
  | { op: 'replace'; section: StepSection; targetId: Uuid; blocks: ContentBlock[] }
  | { op: 'remove'; section: StepSection; targetId: Uuid }
  | { op: 'add'; section: StepSection; id: Uuid; afterId?: Uuid; blocks: ContentBlock[] };
// afterId null ⇒ insert at the start. `afterId` may reference a base row or an earlier 'add' in the same variant.

type VariantSummary = {
  id: Uuid; recipeId: Uuid; recipeTitle: string; name: string; description?: string;
  author: UserRef; visibility: Visibility; isFavorite: boolean; baseAvailable: boolean;
  cookCount: number; changeCount: number;
  createdAt: DateTime; updatedAt: DateTime;
};
type VariantDetail = VariantSummary & {
  version: Version;
  ingredientOps: IngredientOp[]; stepOps: StepOp[];
  utensilIdsAdded: Uuid[]; utensilIdsRemoved: Uuid[];
  prepMinutes?: number; cookMinutes?: number;   // overrides; null = inherit
  servingsOverride?: number | null;             // override of the recipe's servings (1–100); null = inherit
};

type ResolvedRecipe = Omit<RecipeDetail, 'version' | 'variantCount' | 'totalVariantCount' | 'foreignVariantCount' | 'canEdit' | 'myLastCountedCookAt'> & {
  variantId?: Uuid;              // null ⇒ base
  variantName?: string;
};                               // servings = variant.servingsOverride ?? recipe.servings
```
In a resolved recipe, ingredient ids are kept from the base, and added ingredients use their op `id`.

### 5.1 Variant matrix (input to client-side auto-match)

```ts
type VariantMatrix = {
  recipeId: Uuid;
  variants: MatrixVariant[];      // includes the base as { id: 'base', … }; only variants visible to the caller
  slots: Slot[];                  // ordered: base ingredients in base order, then added slots in first-seen order
};
type MatrixVariant = {
  id: Uuid | 'base'; name: string; author: UserRef;
  cookCount: number;              // the variant's own count; for 'base' only the cooks without a variant (D-42)
  createdAt: DateTime;
  isFavorite: boolean;            // caller's ♥ (for 'base': the recipe's ♥)
  productSwaps: { fromProductId: Uuid; toProductId: Uuid }[];   // for preference scoring
};
type Slot = {
  key: string;                    // base: "i:<ingredientId>"  |  added: "p:<productId>"
  label: string;                  // product name of the base row / added product
  afterSlotKey?: string;          // added slots: the base slot key the row follows in the first variant that adds it
                                  // (nearest base row before it), null at the start; null for base slots.
                                  // Optional in openapi.yaml (older fixtures stay valid); the server always sends it.
  options: SlotOption[];
};
type SlotOption = {
  key: string;                    // "none" | "<productId>:<baseAmount rounded to 3 decimals or 'x' if null>"
                                  // amount in invariant format without trailing zeros: "…:27.3", "…:200"
  ingredient?: Ingredient;        // null for "none"
  variantIds: (Uuid | 'base')[];  // every variant whose resolved recipe has this value in this slot
};
```
Equality rule: the same product and base amounts within 1 % produce the same option, keyed by the first-seen amount. Every variant appears in **exactly one** option per slot. A variant that lacks an added slot appears in its `none` option.

### 5.2 Selection memory

```ts
type Pick = { optionKey: string; source: 'user' | 'auto' };
type ScalingState =                                          // the single scaling choice (PROJECT §5.7)
  | { kind?: 'ingredient'; anchorSlotKey: string; anchorBaseAmount: number }   // user's "Mam: …" in base units
  | { kind: 'servings'; servings: number };                                    // 1–100; factor = servings / resolved servings
type SelectionWrite = { picks: Record<string /*slotKey*/, Pick>; scaling?: ScalingState };
type Selection = SelectionWrite & { recipeId: Uuid; updatedAt: DateTime };
```
A missing `kind` means `ingredient`, so stored selections stay valid; responses always carry `kind`. A form with fields of the other form, a servings count outside 1–100 or a non-positive anchor amount → 400 `validation.failed`. A servings choice is kept whatever the slots are (it is about people, not a slot); an ingredient anchor whose slot no longer exists is dropped, as before.
On `PUT`, the server recomputes the user's product preferences from the `source: 'user'` picks whose product differs from the base slot product (weight = the number of recipes in which the swap is pinned).

### 5.3 Favourites list

| Method | Path | Query | Response |
|---|---|---|---|
| GET | `/favorites` | `page`, `pageSize` | `200 Paged<FavoriteItem>`, newest favourite first, only items currently visible to the caller (PROJECT §4.6) |

```ts
type FavoriteItem =
  | { kind: 'recipe'; favoritedAt: DateTime; recipe: RecipeSummary }
  | { kind: 'variant'; favoritedAt: DateTime; variant: VariantSummary; recipe: RecipeSummary };
```

## 6. Fridges

| Method | Path | Body | Response | Errors |
|---|---|---|---|---|
| GET | `/fridges` | — | `200 FridgeSummary[]` | |
| POST | `/fridges` | `{ name: string }` | `201 FridgeSummary` | |
| GET | `/fridges/{id}` | — | `200 FridgeDetail` | 404 `fridge.not_found` (also for non-members) |
| PUT | `/fridges/{id}` | `{ name: string }` | `200 FridgeSummary` | 403 `fridge.owner_required` |
| DELETE | `/fridges/{id}` | — | `204` | 403 |
| POST | `/fridges/{id}/invites` | — | `201 Invite` | 403 |
| GET | `/fridges/{id}/invites` | — | `200 Invite[]` (active) | 403 |
| DELETE | `/fridges/{id}/invites/{inviteId}` | — | `204` | 403 |
| GET | `/invites/{token}` | — | `200 InvitePreview` | 404 `invite.not_found` (also expired/revoked) |
| POST | `/invites/{token}/accept` | — | `200 FridgeSummary` (idempotent for existing members) | 404 |
| DELETE | `/fridges/{id}/members/{userId}` | — | `204` (owner removes anyone except self; member removes self) | 403, 400 `fridge.owner_cannot_leave` |
| GET | `/fridges/{id}/items` | — | `200 FridgeItem[]` | 404 |
| POST | `/fridges/{id}/items` | `FridgeItemWrite` | `201 FridgeItem` | 404 |
| POST | `/fridges/{id}/items/bulk` | `{ item: FridgeItemWrite; count: number }` (`count` 1–50) | `201 FridgeItem[]` (no `Location`; one save, all or nothing) | 404, 400 `validation.failed` |
| PUT | `/fridges/{id}/items/{itemId}` | `FridgeItemWrite & { version }` | `200 FridgeItem` | 409 |
| DELETE | `/fridges/{id}/items/{itemId}` | — | `204` | |

```ts
type FridgeSummary = { id: Uuid; name: string; role: FridgeRole; owner: UserRef; memberCount: number; itemCount: number };
type FridgeDetail = FridgeSummary & { members: (UserRef & { role: FridgeRole })[] };
type Invite = { id: Uuid; token: string; url: string /* "/zaproszenie/<token>" */; expiresAt: DateTime; createdAt: DateTime };
type InvitePreview = { fridgeName: string; owner: UserRef; expiresAt: DateTime; alreadyMember: boolean };
type FridgeItem = {
  id: Uuid; version: Version; product: ProductRef;
  packageAmount: number;        // base units, > 0
  remainingPercent: number;     // 0–100, up to 2 decimals
  remainingAmount: number;      // packageAmount * remainingPercent / 100 (server-computed)
  note?: string; addedBy: UserRef; createdAt: DateTime; updatedAt: DateTime;
};
type FridgeItemWrite = { productId: Uuid; packageAmount: number; remainingPercent: number; note?: string };
```
A `PUT` with `remainingPercent = 0` deletes the item and returns `204`.

## 7. Deductions and shopping list

| Method | Path | Body | Response | Errors |
|---|---|---|---|---|
| POST | `/fridges/{id}/deductions` | `DeductionRequest` | `201 DeductionResult` | 404, 400 `deduction.empty` |
| POST | `/fridges/{id}/deductions/{deductionId}/undo` | — | `200 DeductionResult` (with `undone: true`) | 409 `deduction.items_changed`, 409 `deduction.already_undone` |
| GET | `/fridges/{id}/shopping-list` | — | `200 ShoppingListItem[]` (unchecked first, then by category, then name) | 404 |
| POST | `/fridges/{id}/shopping-list/items` | `{ items: ShoppingListItemWrite[] }` (1–100) | `200 ShoppingListItem[]` (created or merged) | 400 `quantity.unit_incompatible`, 400 `shopping_item.invalid` |
| PATCH | `/fridges/{id}/shopping-list/items/{itemId}` | `ShoppingListItemPatch` | `200 ShoppingListItem` | 400 `quantity.unit_incompatible`, 400 `shopping_item.invalid`, 409 |
| DELETE | `/fridges/{id}/shopping-list/items/{itemId}` | — | `204` | |
| POST | `/fridges/{id}/shopping-list/complete` | `{ moveToFridge: boolean }` | `200 { removed: number; createdFridgeItems: FridgeItem[] }` | |

```ts
type DeductionRequest = {
  recipeId?: Uuid; variantId?: Uuid;              // for cook counts; variantId requires recipeId
  lines: { productId: Uuid; amount: number }[];  // base units, > 0; same product may not repeat
};
type DeductionResult = {
  id: Uuid; undone: boolean; createdAt: DateTime;
  cookCounted: boolean;                           // false without a recipeId, for an archived recipe (D-56), inside the 12-hour rule (D-43; the deduction still happens), and on an undo
  lines: {
    productId: Uuid; requested: number; deducted: number; shortfall: number;
    items: { itemId: Uuid; previousPercent: number; newPercent: number; removed: boolean }[];
  }[];
};

type ShoppingListItem = {
  id: Uuid; version: Version;
  product?: ProductRef; text?: string;            // exactly one of product / text
  quantity?: Quantity;                            // as chosen by the user (custom units embed customUnit); null = no chosen unit
  amount?: number;                                // base units, only with product (derived from quantity when it is set); null = no amount
  checked: boolean; addedBy: UserRef; createdAt: DateTime;
};
type ShoppingListItemWrite = { productId?: Uuid; text?: string; amount?: number; quantity?: Quantity };  // amount and quantity are exclusive
type ShoppingListItemPatch = {
  version: Version; checked?: boolean; text?: string;
  quantity?: Quantity;     // sets the unit and amount
  amount?: number;         // sets a base amount and drops the chosen unit
  clearAmount?: boolean;   // true removes the amount and the unit; exclusive with quantity / amount
};
```
Errors: a quantity that does not fit the product → 400 `quantity.unit_incompatible`; `quantity` and `amount` together, or either with `text` → 400 `shopping_item.invalid`.

Merge rule: posting a product that already has an **unchecked** item adds the **base** amounts together (null + x = x). The result keeps the existing item's unit, expressed exactly (value = total base ÷ base of one unit, 4 decimals); it takes the new item's unit if the existing one has none, and has no unit if neither has one.

## 8. Recipe export format (`RecipeExport`)

```ts
type RecipeExport = {
  format: 'recipes-list/recipe'; formatVersion: 1; exportedAt: DateTime;
  products: ExportProduct[];                       // every product referenced anywhere below
  customUnits?: ExportCustomUnit[];                // every custom unit referenced below (absent in files without any)
  images: Record<string /*localImageKey*/, { contentType: 'image/webp'; dataBase64: string }>;
  recipe: {
    key: string; title: string; description?: string; coverImageKey?: string; authorNickname: string;
    prepMinutes?: number; cookMinutes?: number; servings?: number; tags: string[]; utensils: string[];
    sourceUrl?: string; importLocked?: boolean;    // PROJECT §4.8; left out when there is no source / when not locked
    ingredients: { key: string; productKey: string; quantity?: ExportQuantity; note?: string; optional: boolean }[];
    prepSteps: { key: string; blocks: ExportBlock[] }[];
    instructionSteps: { key: string; blocks: ExportBlock[] }[];
  };
  variants: {
    name: string; description?: string; authorNickname: string;
    prepMinutes?: number; cookMinutes?: number; servingsOverride?: number; utensilsAdded: string[]; utensilsRemoved: string[];
    ingredientOps: unknown[]; stepOps: unknown[];  // same shapes as §5 but ids → keys, productId → productKey, imageId → imageKey
  }[];
};
type ExportProduct = Omit<ProductWrite, never> & { key: string };
type ExportQuantity = { value: number; unit: Unit; size?: PieceSize; customUnitKey?: string };  // customUnitKey iff unit = 'custom'
type ExportCustomUnit = {
  key: string; name: string; forms: PluralForms;
  productKey?: string;            // null = a unit for every product
  measureKind: MeasureKind; amount: number;
};
type ExportBlock = { type: 'text'; text: string } | { type: 'image'; imageKey: string; caption?: string };
```
Keys are opaque strings that are unique within the file (the exporter uses `i1, i2…`, `s1…`, `p1…`, `img1…`).
In `ingredientOps` and `stepOps` every `…Id` field becomes `…Key` (`id` → `key`, `targetId` → `targetKey`, `afterId` → `afterKey`, `productId` → `productKey`, `imageId` → `imageKey`, and `customUnitId` → `customUnitKey` inside a quantity, which is an `ExportQuantity`); `baseAmount` is not exported.
**Servings** (PROJECT §5.7): `formatVersion` stays 1; `recipe.servings` and `variants[].servingsOverride` (1–100) are optional, and files without them import as before. Importing as variants aligns them like the times: an override when the file's servings differ from the target's, and a file without servings keeps the target's.
**Web source** (PROJECT §4.8): `formatVersion` stays 1; `recipe.sourceUrl` and `recipe.importLocked` are optional. Import restores both, so re-importing doesn't remove the lock, and `POST /recipes/{id}/variants/import` refuses a locked file (400 `import.locked_source`). An invalid `sourceUrl` is `import.invalid_format`.
**Custom units** (PROJECT §5.6): `formatVersion` stays 1 (files without custom units have no `customUnits`). Import reuses an existing unit with the same normalized name, the same scope (the imported product, or every product), the same measure kind and an amount within 1 %; otherwise it creates the unit, adding " (2)", " (3)" to the name on a clash in that scope.
Recipe and variant descriptions: import appends `Zaimportowano — oryginalnie: @<authorNickname>` to them, and export strips that footer again and reports the nickname from it as `authorNickname`. System tags (`szybkie`) are not exported. Import matches products by normalized name and creates any that are missing, using the exported properties.

## 9. Error codes

`auth.invalid_token` · `auth.required` · `user.onboarding_required` · `user.not_found` · `nickname.taken` · `nickname.invalid` · `admin.required` ·
`product.not_found` · `product.duplicate` · `product.invalid_combination` · `product.merge_incompatible` · `tag.reserved` ·
`image.invalid_type` · `image.too_large` · `image.not_found` · `image.not_owned` ·
`recipe.not_found` · `recipe.not_author` · `recipe.public_locked` · `recipe.has_variants` · `recipe.visibility_locked` · `recipe.archived` · `recipe.import_locked` · `cook.too_soon` · `quantity.unit_incompatible` · `quantity.invalid` ·
`unit.not_found` · `unit.invalid` · `unit.in_use` ·
`variant.not_found` · `variant.not_author` · `variant.no_changes` · `variant.name_taken` · `selection.unknown_slot` ·
`fridge.not_found` · `fridge.owner_required` · `fridge.owner_cannot_leave` · `invite.not_found` ·
`fridge_item.not_found` · `deduction.empty` · `deduction.not_found` · `deduction.items_changed` · `deduction.already_undone` ·
`shopping_item.not_found` · `shopping_item.invalid` ·
`import.invalid_format` · `import.unsupported_version` · `import.too_large` · `import.locked_source` ·
`import_url.invalid` · `import_url.fetch_failed` · `import_url.no_recipe` · `import_url.too_large` ·
`concurrency.conflict` · `validation.failed` · `request.missing_csrf_header` · `request.not_found` · `request.forbidden` · `request.invalid` · `rate_limited` · `server.error`

Rate limits: any `POST`, `PUT`, `PATCH` or `DELETE` can answer `429 rate_limited` (120 per minute per user, per IP when anonymous); creating a product, tag or utensil has its own limit of 30 per minute per user; `GET /auth/config` is limited apart from login. Photos above 40 million pixels are refused as `image.invalid_type`.

Generic codes for responses that no feature produced: `auth.required` (401, not signed in), `request.not_found` (404, unknown route), `request.forbidden` (403), `request.invalid` (other 4xx such as malformed JSON or a wrong content type), `server.error` (5xx, including the 501 stubs before a feature is implemented).

Every code needs an entry in `frontend/src/lib/i18n/pl/errors.ts`. A unit test checks that every code in this list has one.
