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
