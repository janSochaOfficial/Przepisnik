# W1: Import recipes from other websites (full stack)

**Wave v1.4 · no dependencies, runs last (touches the editor and the import dialog) · model `opus`, effort `high` (the server fetches user-supplied URLs, a model change, and a rule that must hold across several paths)**

## Goal
PROJECT §4.8 (D-50). Paste a recipe page's address, review the result in the editor, save a private recipe. It stays private until the saved recipe is edited with a real change.

## Read first
PROJECT §4.2, §4.4, §4.5, §4.7, §4.8, §5.5, §7.1 · API §3, §4, §8, §9 · `Core/Recipes/RecipeService.cs`, `Recipe.cs`, `Core/Transfer/**`, `Api/Features/Recipes/**`, `Api/Features/Transfer/**`, `Core/Images/**`, the rate-limit setup · frontend `components/recipe-editor/ImportDialog.svelte`, `RecipeEditor.svelte`, `draft.ts`, `transfer.ts`, `components/catalog/ChangeVisibilityDialog.svelte`, `routes/przepisy/nowy/**`, `routes/przepisy/[id]/+page.svelte`, `routes/przepisy/import/format/+page.svelte`.

## Skills
`dotnet-webapi`, `optimizing-ef-core-queries`, `svelte-core-bestpractices`, `svelte-code-writer` (autofixer on every changed `.svelte` / `.svelte.ts`).

## Contract (API.md + openapi.yaml together, then `npm run gen:api`)
| Method | Path | Body | Response | Errors |
|---|---|---|---|---|
| POST | `/recipes/import-url` | `{ url: string }` (≤ 2048) | `200 RecipeImportDraft`; saves no recipe. Rate limit: the `recipes/import` policy | 400 `import_url.invalid` (not an allowed address, including blocked targets), 422 `import_url.fetch_failed`, 422 `import_url.no_recipe`, 413 `import_url.too_large` |

```ts
type RecipeImportDraft = {
  sourceUrl: string;                    // the final address after redirects
  title: string; description?: string; coverImage?: ImageRef;   // saved through the normal image pipeline; unreferenced ones are cleaned up as usual
  prepMinutes?: number; cookMinutes?: number; servings?: number; tags: string[];
  ingredients: { rawText: string; product?: ProductRef; quantity?: Quantity; note?: string }[];
  prepSteps: { text: string }[]; instructionSteps: { text: string }[];
};
```
- `POST /recipes` (`RecipeWrite`) gains optional `sourceUrl`. With it, the server validates the address's form and requires `visibility: private` (otherwise 409 `recipe.import_locked`), storing the source and the lock.
- `RecipeDetail` gains `sourceUrl?: string` and `importLocked: boolean`.
- `PUT /recipes/{id}/visibility` to anything but `private` while locked → 409 `recipe.import_locked`. If visibility can arrive by another path (check `PUT /recipes/{id}`), that path obeys too.
- `RecipeExport.recipe` gains optional `sourceUrl` and `importLocked` (`formatVersion` stays 1). `POST /recipes/import` restores both. `POST /recipes/{id}/variants/import` with `importLocked: true` → 400 `import.locked_source`, creating nothing.
- Add the new codes to API §9 and Polish messages to `errors.ts`. Document the new fields on the "Format pliku" page; its schema-coverage test will insist.

## Model changes (report them; no migration, plan §4.2)
`recipes.source_url text null`, `recipes.import_locked boolean not null default false`.

## Fetching safely (security-critical)
The server fetches an address a user typed, so this is an SSRF surface. Put it behind `IWebPageFetcher` in Infrastructure, so tests never touch the network.
- `http` / `https` only, ports 80 and 443 only, no credentials in the URL.
- **Check the resolved IP at connect time**, in `SocketsHttpHandler.ConnectCallback`: resolve the name, reject any address that isn't public, connect to the checked address. Checking the hostname first and letting the client resolve it again allows DNS rebinding. Reject loopback, private, link-local (including `169.254.169.254`), CGNAT, multicast, reserved, unspecified, IPv6 ULA and link-local, and IPv4-mapped forms of all these. Literal IPs get the same check.
- Follow redirects by hand, at most 3, re-validating each one. Timeout 10 s overall. Stream with a cap: 5 MB for HTML (over it → `too_large`), 10 MB for the cover, plus the image pipeline's normal validation. No cookies, no proxy, an identifying `User-Agent`.
- Errors tell the client only the code; no internal address, response body or exception text. Log no response bodies.
- The cover fetch goes through the same checks. Its failure leaves `coverImage` empty.

## Parsing (pure Core code, unit-tested against HTML fixtures you write in the tests; no copied site content)
- Read `<script type="application/ld+json">` blocks. Handle a top-level array, `@graph`, `@type` as a string or array, `recipeIngredient`, `recipeInstructions` as text, `HowToStep`, `HowToSection`, ISO 8601 durations, `recipeYield` as number or text, `image` as string, array or object, `keywords` as string or array; HTML entities and tags stripped from text. Malformed blocks are skipped, not fatal. Cap counts to the `RecipeWrite` limits, and truncate over-long fields so a draft is always saveable.
- **Ingredient lines (Polish):** a number (`2`, `1,5`, `1.5`, `½`, `1/2`, `1 1/2`), a unit in any plural form (§5.5: szklanka, łyżka, łyżeczka, kropla, szczypta; `g`, `dag`/`dkg` converted to g, `kg`, `ml`, `l`, `szt.`), a name, and a note after a comma or in parentheses. "do smaku" → no quantity. Unknown units or anything unparseable → no quantity, and the amount text stays visible through `rawText`.
- **Product match:** exact normalized match, otherwise a cautious trigram match for inflected forms ("mąki pszennej" → "mąka pszenna"). Below a threshold there is no product. A wrong confident match is worse than none. **Never create catalog entries here.** A quantity the matched product can't convert to is dropped (`rawText` keeps it).
- Add new tags only through the normal save path; `szybkie` is never imported.

## Lock semantics
- `UpdateAsync` clears `import_locked` only when the saved content **really differs**: title, description, cover, times, servings, tags, utensils, ingredients (product, quantity, note, optional, order) or steps. A no-op `PUT` leaves it locked. `source_url` is never cleared.
- Editing a locked recipe follows §4.5 as usual, including the variant warning.

## Frontend
- `ImportDialog`: two ways in, the existing file and **"Ze strony"** (URL field, Polish errors per code, a busy state). Success goes to `/przepisy/nowy` with the draft in navigation state, prefilling `RecipeEditor`. A reload loses the draft and shows the empty editor: acceptable.
- Editor in import mode: a banner with the host and the private rule; visibility locked to Prywatny with the reason; an ingredient without a product shows its `rawText` and has the product field prefilled so §4.2's prompt applies; saving sends `sourceUrl`. Normal validation applies: unresolved rows must be resolved or removed.
- Recipe view: "Źródło: <host>" as an external link (`rel="noopener noreferrer nofollow"`, `target="_blank"`), only `http(s)` hrefs. "Zmień widoczność" while locked shows PROJECT §4.8's text instead of the options. After saving a real edit, the view reflects the unlock.
- JSON import's choice step (`existsTitle`) hides "Dodaj jako wariant" for a locked file.

## Owns
New `Core/WebImport/**`, `Infrastructure/WebImport/**`, `Api/Features/WebImport/**`; the additions in `RecipeService.cs`, `Recipe.cs` + its configuration, `Core/Transfer/**`, `Api/Features/Recipes/**`, `Api/Features/Transfer/**`; API §4, §8, §9; frontend files listed above, keys in `i18n/pl/recipes.ts`, `errors.ts`, mocks, specs. `shared/test-vectors/` if a vector fits.

## Acceptance
- Unit: the IP classifier over every range above, including IPv4-mapped IPv6 and literal forms; URL validation; JSON-LD parsing shapes; durations; ingredient lines including fractions, plural units, `dag`, "do smaku", garbage; product matching threshold.
- Integration (fake fetcher unless stated): draft returned and **no recipe saved, no product created**; the real fetcher refuses `http://127.0.0.1:<port>` and a redirect to a private address (use a local test server: it must not be reached), and a hostname resolving to loopback (`localhost`); oversized page → 413; no JSON-LD → 422; rate limit applies.
- Integration, lock: create with `sourceUrl` and `public` → 409; visibility change while locked → 409; a no-op PUT stays locked; a real PUT unlocks, then visibility works; a variant doesn't unlock; `sourceUrl` is still there after unlock; export → import stays locked; locked file as variants → 400 and nothing created; an unlocked one is fine; ordinary recipes are unaffected; a stranger gets 404; contract validation.
- Playwright: URL → editor prefilled with banner and locked visibility → resolve a product → save → recipe view shows the source, and visibility explains the lock → edit → visibility works; each error code's message; axe light + dark.
- `scripts/verify.sh --agent` is green.

## Report

### Summary
Import from another website works end to end (PROJECT §4.8, D-50). `POST /recipes/import-url` fetches a page through `SafeWebPageFetcher`, reads its schema.org `Recipe` and returns a draft; it saves no recipe and creates no product. The cover goes through the normal image pipeline. A recipe saved with `sourceUrl` is private and locked until a real content change; a no-op `PUT`, a variant, and export → import all keep the lock. A locked file can't be imported as variants.

On the frontend, the import dialog has "Z pliku" and "Ze strony"; the editor has an import mode (banner, locked visibility, the page's line on rows that need attention, a prefilled product field); the recipe view shows "Źródło: <host>"; "Zmień widoczność" explains the lock; the choice step hides "Dodaj jako wariant" for a locked file.

This branch was finished after an interruption. The review of the inherited work found and fixed:
- An unusable charset (`utf-7`) or a broken compressed body gave a 500 instead of a fallback or `import_url.fetch_failed`. Both fixes started from a failing test.
- `web-import.spec.ts` had no handlers for the recipe view's load, so the two axe tests failed on the error page, and the two "no source link" tests passed on that error page without checking anything. They now assert the recipe's title.
- One Playwright assertion expected `role="alert"`, which field errors don't have, and the source link's lint suppression missed the `href` line.

### Deviations
- **`productName` added to `RecipeImportDraft.ingredients`** (not in the task's type): the name parsed from the line, still inflected. The editor needs it to prefill the product field; `rawText` also holds the amount.
- **The 10 s timeout is per fetch**, covering that fetch's redirects and body, not the whole request. Page and cover have separate budgets, so one import can take about 20 s. API §4 says "10 s per fetch". This is the task's "10 s overall" read narrowly: flag it if the whole request must fit in 10 s.
- **`coverImage` is `ImageInfo`**, the type API §4 uses for images, where the task says `ImageRef`.
- **`prepSteps` in a draft is always empty**: schema.org doesn't separate preparation from instructions, so every step goes to `instructionSteps`.
- **Cautious parsing choices the task leaves open:** a range ("2-3") gives no quantity; a zero duration (`PT0M`) counts as not stated, because a real 0 would make the recipe "szybkie"; a bare count becomes pieces only when the rest of the line matched a product.
- **A row without a quantity** is "do smaku" only if its line says so or has no digit. Otherwise ("2 puszki pomidorów") the editor asks for the amount.
- **A host with any non-public address is refused entirely**, even if others are public. Too many redirects give `fetch_failed`; a blocked target gives `invalid`.
- **A file with `importLocked: true` and no `sourceUrl` is accepted** and stays locked. An invalid `sourceUrl` in a file is `import.invalid_format`.
- **Small additive edits outside the listed files:** `ui/Combobox.svelte` (`initialQuery`), `catalog/ProductPicker.svelte` and `recipe-editor/IngredientRow.svelte` (prefill, raw line), `routes/przepisy/[id]/edytuj/+page.svelte` (passes `importLocked`), `app.d.ts` (`PageState.importDraft`), `i18n/pl/import-format.ts` (the two new file fields).
- **`svelte-autofixer`:** it reports the source link's `href` without `resolve()`, which is expected for an external address and is suppressed with a reason. Its `$effect` suggestions on `routes/przepisy/[id]/+page.svelte` concern existing code and were left alone.

### Model changes
No migration added (plan §4.2). The coordinator must generate one for `recipes.source_url text null` and `recipes.import_locked boolean not null default false`. `MigrationsAreInSync` fails until then.

### Contract changes
API §4, §8, §9 and `openapi.yaml`, with `schema.d.ts` regenerated:
- New `POST /recipes/import-url` and `RecipeImportDraft`.
- `POST /recipes` gains `sourceUrl`, and can answer 409 `recipe.import_locked`.
- `PUT /recipes/{id}/visibility` can answer 409 `recipe.import_locked`.
- `RecipeDetail` gains `sourceUrl` and `importLocked`.
- `RecipeExport.recipe` gains `sourceUrl` and `importLocked`; `formatVersion` stays 1.
- `POST /recipes/{id}/variants/import` can answer 400 `import.locked_source`.
- New codes: `recipe.import_locked`, `import.locked_source`, `import_url.invalid`, `import_url.fetch_failed`, `import_url.no_recipe`, `import_url.too_large`.

### Dependencies added
None.

### Requests for other tasks
None. The rebase onto `main` had no conflicts.

### Follow-ups
- Nothing has fetched a real recipe page over the internet or with real TLS: tests use a fake fetcher or a local plain-HTTP server. Try a few real Polish recipe sites by hand after merging.
- DNS rebinding is covered by the design (the address is checked and used in `ConnectCallback`) and by tests with `localhost`, not by a test with a name that changes its answer.
- The Playwright suite mocks the API, so the browser flow hasn't run against the real backend.
