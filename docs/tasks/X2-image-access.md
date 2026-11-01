# X2: Image access (backend, security)

**Wave v1.5 · no dependencies · model `opus`, effort `high` (authorization across every feature that holds images) · no migration**

## Goal
Fix audit finding S1 ([AUDIT.md](../AUDIT.md)). PROJECT D-52 sets the rule: a photo is readable by its uploader, or by anyone who can see a recipe or variant that uses it. Otherwise 404.

## Read first
`docs/AUDIT.md` (S1) · PROJECT §4.4, D-52 · TECHNICAL §3.2, §3.7 · API.md §3 · `Api/Features/Images/ImagesFeature.cs`, `Core/Visibility/VisibilityRules`, `Infrastructure/Storage/OrphanImageCleaner.cs` (the list of everything that can reference an image, jsonb included).

## Skills
`dotnet-webapi`, `optimizing-ef-core-queries`.

## Deliverables
- **Failing test first**: a stranger reads a private recipe's photo and gets 200.
- **Read check** on `GET /images/{id}`: compose with `VisibilityRules`; never re-implement the fridge rule. Every kind of reference `OrphanImageCleaner` knows about counts: recipe cover, step blocks, variant operations and whatever else exists. A stranger, a former fridge member and a viewer of a recipe that went private all get 404 `image.not_found`, the same response as an id that doesn't exist.
- **Close the bypass.** With this rule, referencing someone's image id from your own recipe would grant you access to it. So a recipe or variant write may only reference images its author can already read; otherwise 400. The code `image.not_owned` already exists in API.md §9: see what it guards today, and reuse it rather than adding a second rule. Cover create, update, variants, file import and web import. Saving an existing recipe with an existing photo keeps working, including when the author's variant uses a photo of the base recipe.
- **Archived recipes** (§4.4, D-27) and locked web imports follow the same visibility rules.
- **Caching.** `Cache-Control: private, max-age=86400` (D-52), no `public`, no `immutable`.
- **Cost.** One indexed query per image. Don't load documents to scan them in C#; if jsonb needs a containment query, use parameterized SQL. Check the query plan on the jsonb path. If an index would be needed, report it as a model change rather than adding a migration; the coordinator will generate it.
- **Other paths.** Check that recipe export and the frontend PDF (which fetches images in the browser) still work, and that a variant or list page never produces a 404 for a photo the viewer should see. Export must not hand out a photo the requester couldn't read.
- **Docs.** TECHNICAL §3.7, API.md §3 and `openapi.yaml` (404 on the GET already exists; check).

## Owns
`Api/Features/Images/**`, `Core/Images/**`, an additive method in `VisibilityRules`, image-reference validation in recipe, variant, transfer and web-import write paths.

## Acceptance
- Integration matrix: uploader / public viewer / fridge member / former fridge member / stranger × cover / step photo / variant photo / unreferenced upload. The D-22 "joining or leaving a fridge changes access immediately" case is included.
- The bypass test: referencing another user's private image → 400, and it stays unreadable.
- Thumb and full behave the same. The `Cache-Control` header is asserted. Anonymous still gets 401.
- `scripts/verify.sh --agent` is green.

## Report

### Summary
- `GET /images/{id}` now has a read check: the uploader, or anyone who can see a recipe or variant that uses the photo as a cover, in a step, or in a variant step op. Everyone else gets 404 `image.not_found`, field for field the same as an unknown id. Full and thumb behave the same; anonymous still gets 401.
- The check is `VisibilityRules.CanReadImageAsync`, one SQL statement composed from `VisibleRecipes` and `VisibleVariants`, so the fridge rule isn't re-implemented. The owner and cover checks run first and short-circuit the jsonb lookups.
- `Cache-Control` is `private, max-age=86400`.
- Bypass closed: recipe create and update, variant create and update, and saving a web import all use `VisibilityRules.ReadableImageIdsAsync` and answer 400 `image.not_owned`. Photos the recipe or base already uses keep working without a query.
- File import needed no change: the format carries bytes, not ids, so a file can't name someone's photo. Import as variants only reuses photos of the target and its visible variants, which the importer can read. Both are tested.
- Export needed no change: it is already limited to visible recipes and variants. Tested: a private variant's photo isn't in a stranger's file.
- The frontend PDF was checked by reading the code, not by running it in a browser: it asks only for the cover of a recipe the viewer already opened, and `loadCoverAsJpeg` makes the PDF without a cover if loading fails. Variant summaries carry no cover, so list pages can't ask for a photo the viewer can't read. `deploy/Caddyfile` sets cache headers only outside `/api/*`.
- Tests: `Images/ImageAccessTests.cs` has the matrix (uploader, fridge member, former member, stranger × cover, step, variant step × each visibility, plus unreferenced uploads; a public viewer is the stranger on a public recipe), D-22 join and leave, archived, locked import, the bypasses, export and import.

### Deviations
- **Branch base.** The worktree's HEAD was `b2dd346`, not current main, and had no task file. The empty branch was fast-forwarded to `4836e90` before any work.
- **"One indexed query per image" is not met yet on the jsonb path.** It is one query, but until the indexes below exist, a photo used only in a step is found by a sequential scan.
- **Contract behaviour change for variants.** An unknown image id in a variant write was 400 `image.not_found` and is now 400 `image.not_owned`, as recipe writes already did. Keeping both codes would tell a caller which ids exist. Nothing in the docs, the tests or the frontend relied on the old code.
- **Files outside "Owns".** `IAppDbContext` and `AppDbContext` got two additive query methods, because Core has no Relational package and can't call `FromSql` (same pattern as `TryClaimCookAsync`). No entity or configuration changed.
- **Web import coverage.** The test covers saving through `POST /recipes` with `sourceUrl`, not a real `POST /recipes/import-url` fetch. That endpoint stores the cover with the caller as owner, which was read and not changed.

### Model changes
No model change was made. **Requested:** two GIN indexes, on entities this task doesn't own (plan §4.2):
- `RecipeStepConfiguration`: `b.HasIndex(x => x.Blocks).HasMethod("gin").HasOperators("jsonb_path_ops");`
- `VariantConfiguration`: `b.HasIndex(x => x.StepOps).HasMethod("gin").HasOperators("jsonb_path_ops");`

Measured with `EXPLAIN ANALYZE` in a throwaway test with 24,000 steps and 3,000 variants, creating the indexes with raw SQL. The EF snippets themselves were not compiled.

| Path | Without indexes | With indexes |
|---|---|---|
| Owner or cover | about 0.05 ms, jsonb lookups never executed | same |
| Photo found in a variant op | 8.7 ms, seq scan | 0.09 ms, bitmap index scan |
| Denied | 10.9 ms, seq scan of both tables | 0.06 ms, bitmap index scan |

Denied requests pay the full scan, and any signed-in user can cause them, so the indexes are worth generating with this merge.

### Contract changes
`docs/API.md` §3 and `openapi.yaml` (`GetImage` 200 description; the 404 already existed), `schema.d.ts` regenerated, TECHNICAL §3.7. See also the variant error code under Deviations.

### Dependencies added
None.

### Requests for other tasks
- `docs/AGENT_DECISIONS.md` §5.3 and §5.4 describe the old image rules; the coordinator owns that file. Record there: an unknown id in a variant write is `image.not_owned`.
- The copy for `image.not_owned` in `frontend/src/lib/i18n/pl/errors.ts` and `recipes.ts` ("Możesz użyć tylko własnych zdjęć.") is now too narrow, since readable photos are allowed too. It is rarely seen, because the UI only sends photos it shows.

### Follow-ups
- **Consequence of D-52 worth a user decision.** Reading a photo is enough to reuse it, and a reuse keeps working. A fridge member can put a shared photo in their own recipe, keep it after leaving the fridge (`OwnRecipe_KeepsAPhotoItAlreadyUses_AfterItsAuthorLeftTheFridge`), and make that recipe public. The rule is implemented as written, so "a former fridge member gets 404" holds unless they copied the photo into their own recipe or variant first.
- Browsers may still show a photo for up to a day after access ends. D-52 accepts this.
- `BottomSheet.svelte.test.ts` "traps focus inside while open" failed once in the first gate run at load average 16 and passed alone and in the second run. This task didn't touch it.
