# X1: Input limits (backend, small frontend)

**Wave v1.5 · no dependencies · model `sonnet`, effort `medium` · no migration**

## Goal
Fix audit findings B1, B2, B3, B4 and D1 ([AUDIT.md](../AUDIT.md)). PROJECT D-51 sets the rules.

## Read first
`docs/AUDIT.md` (B1–B4, D1) · PROJECT §5.1, §8.2, D-51 · API.md §9 and the paging section · `Core/Fridges/FridgeItemService.cs`, `FridgeModels.cs`, `DeductionAllocator.cs`, `ShoppingListService.cs`, `Quantity.cs`, the paging code in `RecipeQueries`, `AdminService`, `FavoriteService`, `VariantService` and their endpoints.

## Skills
`dotnet-webapi`, `optimizing-ef-core-queries`; for any `.svelte` change `svelte-core-bestpractices` and the `svelte-code-writer` autofixer.

## Deliverables
- **Failing tests first**: reproduce B1 (`packageAmount: 1e27`, then the list), B2 (shopping merge, `kg` on a recipe), B3 (`page=30000000`), B4 (NUL in JSON text and in a query string).
- **Amounts.** One shared constant: an entered amount or package amount is at most 1 000 000 in the entered unit. Apply it on every write path: fridge items (single, bulk, update), shopping items, recipes, variants, custom units, file import, web import. Over the limit → 400 `validation.failed` with a field error (`too_large`), nothing saved. Computing a base amount can't overflow within the limit; check each conversion factor (custom units included).
- **Old data.** Rows above the limit may exist. Reading them must not crash: `RemainingAmount` and allocator arithmetic must not throw, so `GET /fridges/{id}/items` works and the row can be deleted. Add a test that inserts such a row directly. Decide what is returned for it and record that in the Report.
- **Merging.** A shopping merge whose sum would pass the limit doesn't throw. Keep it a separate row rather than clamping (no silent data change), or explain a better choice in the Report.
- **Control characters.** Reject them in one place: U+0000–U+001F and U+007F in any JSON string and any query-string or route value → 400 (`request.invalid` or `validation.failed`; follow what malformed JSON gives today). Tab, LF and CR stay allowed in JSON strings. Cover JSON bound to `JsonElement` or stored as jsonb too, and the file-import path. Query strings don't need line breaks, so all control characters are refused there. Web import's own filter stays.
- **Paging (D1).** One `Paging.Validate`, used by all four features: `page` 1–1 000 000, and `pageSize` from 1 to the maximum the contract gives that endpoint (100 unless it says less), otherwise 400 as today. Check every endpoint listed in the audit, including those it marks "Read", plus anything else that computes an offset.
- **Contract.** The limits go in API.md and `openapi.yaml` (`maximum`), then `npm run gen:api`. Note that shared `Quantity`/amount schemas are used by the file import schema and its help page: keep them consistent.
- **Frontend.** Number fields show the limit with the existing inline validation, and new codes map to Polish text in `i18n/pl/`. Keep the change small.

## Owns
The files above; `Api/Middleware/` or JSON setup for the control-character check. Don't edit `Program.cs` beyond one registration if that is truly needed; list it in the Report.

## Acceptance
- Each reproduction above now gives 400, with nothing stored, and 1 000 000 itself is accepted.
- An oversized row inserted directly doesn't break the fridge list, a deduction or the shopping list, and can be deleted.
- `scripts/verify.sh --agent` is green.

## Report

### Summary
- **Amounts (B1, B2).** `AmountLimits.MaxEntered = 1 000 000` (Core/Quantities) is checked before any conversion on every write path: fridge items (create, bulk, update), shopping items (add, patch), recipe ingredients, variant ingredient ops, custom units (`equals`), product `gramsPerMl` / `gramsPerPiece` / `defaultPackageAmount` (which also covers product creation by file import), file import (`ExportValidator`: quantity values and custom-unit amounts) and web import (a too-large parsed amount drops the quantity; `rawText` keeps it). Over the limit gives 400 `validation.failed` with the field error `too_large` (`packageAmount`, `items[i].amount`, `…quantity.value`, `equals.value`, `gramsPerMl`, …). 1 000 000 itself is accepted.
- **Conversions never throw.** `QuantityConverter.ToBaseAmount` catches `OverflowException` and returns null for a result above `AmountLimits.MaxBase` (10^15); null already means "cannot convert" (`quantity.unit_incompatible`). This covers absurd product data (huge density, tiny piece weight) that the entered-value limit cannot.
- **Old oversized rows.** `FridgeItemModel.RemainingAmount` and `DeductionAllocator` use `DeductionAllocator.Remaining`, which divides before multiplying for a package above the limit. A row with `packageAmount = 7e28` is therefore listed with its exact remaining amount, can be deducted from, and deleted (integration test inserts it directly). Shopping rows above the limit are listed, and a merge into one leaves it alone. A value above `decimal.MaxValue` cannot be read by Npgsql at all; nothing in the app can have written one, so that case is not handled.
- **Merging.** `ShoppingListService.TryMerge`: if the merged total (or the merged quantity value in its unit) would pass the limit, nothing is changed and the incoming amount becomes a separate entry (no clamping). Later items of the same batch merge into that new entry.
- **Control characters (B4).** `ControlCharacterMiddleware` (one `app.UseMiddleware` line in `Program.cs`, after `UseRateLimiter`, so anonymous requests are rejected before any body is read) refuses U+0000–U+001F and U+007F in the path, every query-string key and value, and every property name and string of a JSON request body (after unescaping; tab, LF and CR stay allowed in JSON). The answer is 400 `request.invalid`, like malformed JSON. The scan is a `Utf8JsonReader` pass (`ControlCharacters.ContainsInJson`), so it covers `JsonElement`, dictionaries, jsonb-bound records and the recipe import files (the import endpoints read the body themselves; the middleware hands them a rewound copy). Web import's own filter is untouched.
- **Paging (D1, B3).** `Core/Common/Paging.Validate` (page 1–1 000 000, pageSize 1–100, default 20) is used by `/recipes`, `/favorites`, `/variants?author=me`, `/admin/users` and `/admin/units`; the four per-feature copies are gone, and the skip count is `Paging.Offset` (checked arithmetic) in all five queries. Page 1 000 000 at size 100 is accepted and returns an empty page.
- **Contract.** API.md §0 got an "Input limits" paragraph; `openapi.yaml` has `maximum: 1000000` on `Quantity.value`, `CustomUnitEquals.value`, `AdminUnit.equals.value`, `ExportQuantity.value`, `FridgeItemWrite.packageAmount`, `ShoppingListItemWrite.amount`, `ShoppingListItemPatch.amount`, `ProductWrite` (three fields), `maximum: 10^15` on `DeductionRequestLine.amount` and `ExportCustomUnit.amount`, and `maximum: 1000000` on the `Page` parameter. `npm run gen:api` produces no change in `schema.d.ts` (the generator ignores `maximum`).
- **Frontend.** `MAX_AMOUNT` (`lib/domain/limits.ts`) is passed as `max` to the existing `NumberField` in the fridge add/edit, shopping add/edit, recipe/variant ingredient, custom unit (two dialogs) and product (two dialogs) forms, so the existing inline validation shows "Największa wartość to 1 000 000.". `recipes.fieldErrors.too_large` is new Polish text for a server `too_large`, and `mapServerErrors` puts `ingredients[i].quantity.value` on the row's quantity field. The import help page text states the limits.
- **Tests.** Failing-first integration tests in `backend/tests/RecipesList.IntegrationTests/Limits/` (amounts, old rows, merges, paging for all five endpoints, control characters in JSON, query strings and an import file) and unit tests in `backend/tests/RecipesList.UnitTests/Common/InputLimitsTests.cs`; frontend tests in `NumberField.svelte.test.ts` and `draft.test.ts`.

### Deviations
- **Field code for paging in variants.** `/variants` used the field code `validation.failed` for `page`/`pageSize`; with the shared `Paging.Validate` it is now `out_of_range` like the other four lists. Top-level code and status are unchanged. No test or document depended on the old field code.
- **Paging errors are reported separately from other query errors** on `/recipes` and `/variants` (invalid `visibility`/`sort`/`author` is reported first; the paging error appears once those are fixed). Previously both were merged into one response.
- **Where the rule says "limit in the entered unit":** a fridge package and a shopping amount without a unit are in base units, so 1 000 000 means 1 000 000 g/ml/pieces. A shopping entry entered as 1 000 000 kg is accepted (its base amount is 10^9 g), but "Gotowe" (`complete` with `moveToFridge`) then keeps that entry on the list instead of creating a fridge package above the limit.
- **Limits not in the task text, chosen conservatively:** deduction lines (base units) at most 10^15, custom-unit `amount` in files at most 10^15, and the three product fields at 1 000 000, all `too_large`.
- **Oversized request bodies.** A JSON body with `Content-Length` above 25 MB is not scanned (its endpoint already answers 413 for import; Kestrel's own limit applies elsewhere). A chunked body above 25 MB is refused with 413 `request.invalid`.
- `Program.cs`: one added line, `app.UseMiddleware<ControlCharacterMiddleware>();`.

### Model changes
None.

### Contract changes
API.md §0 ("Input limits" paragraph) and `docs/api/openapi.yaml` (maximums listed above; the `Page` parameter). Both edited together. New field error code `too_large` (field-level only, so `errors.ts` / the §9 code list are unchanged).

### Dependencies added
None.

### Requests for other tasks
- X7 (duplication): `Paging` and `ControlCharacters` are now the shared helpers; the old per-feature `CheckPaging` copies are removed. The remaining hand-built `Dictionary<string, string[]>` errors in the touched endpoints are still D5.
- Before relying on the limit in production, check real databases for rows above 1 000 000 (AUDIT note after X1); they stay readable and deletable, but a PUT of such a fridge item will be refused until the amount is lowered.

### Follow-ups
- Recipe scaling and the variant engine multiply base amounts by serving ratios; with base amounts bounded by 10^15 and servings by 100 this is safe, but it was not audited here (X9).
- A fridge item whose stored `packageAmount` is above `decimal.MaxValue` (written outside the app) cannot be read by Npgsql; a cleanup SQL is the only fix.
