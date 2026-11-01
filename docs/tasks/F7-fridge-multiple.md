# F7: Add several packages to the fridge at once (full stack)

**Wave v1.4 · no dependencies · model `sonnet`, effort `low` (small additive endpoint, one form field)**

## Goal
PROJECT §8.2 (D-49). The add dialog gets **"Liczba opakowań"** (whole number 1–50, default 1). N creates N separate items, atomically.

## Read first
PROJECT §8.2 · API §6 · `Core/Fridges/**` (item creation), `Api/Features/Fridges/**` · frontend `components/fridge/AddItemDialog.svelte`, `FridgeScreen.svelte`, `group.ts`.

## Skills
`dotnet-webapi`, `optimizing-ef-core-queries`, `svelte-core-bestpractices`, `svelte-code-writer` (autofixer on every changed `.svelte` / `.svelte.ts`).

## Contract (API.md + openapi.yaml together, then `npm run gen:api`)
| Method | Path | Body | Response | Errors |
|---|---|---|---|---|
| POST | `/fridges/{id}/items/bulk` | `{ item: FridgeItemWrite; count: number }` (`count` 1–50) | `201 FridgeItem[]` (no `Location`: there are several resources) | 404, 400 `validation.failed` |

`POST /fridges/{id}/items` stays unchanged. No model change.

## Owns
Fridge item creation in `Core/Fridges/**`, `Api/Features/Fridges/**`, API §6, `backend/http/`, `AddItemDialog.svelte`, `FridgeScreen.svelte` (the callback only), keys in `i18n/pl/fridge.ts`, fridge mocks and specs.

## Deliverables
- One `SaveChanges`, the same validation and rules as a single add.
- The dialog always uses the bulk endpoint or uses it only for N > 1: your choice, keep the code simple. `onAdded` takes the created items. The toast uses Polish plurals ("Dodano 3 opakowania"; §5.5 rules, strings in i18n). The field works for `count` products too (3 × 10 eggs is three packages).
- The field rejects values outside 1–50 and fractions, with an inline error.

## Acceptance
- Integration: N items created with identical amount, percent and note; `count` 0, 51 → 400 and nothing created; another user's fridge → 404; response validates against the contract.
- Playwright: add 3 packages → 3 items appear (grouped as `group.ts` does) and the toast is right; the default 1 behaves as before; invalid count blocks submit; axe light + dark.
- `scripts/verify.sh --agent` is green.

## Report

### Summary
`POST /fridges/{id}/items/bulk` (`{ item, count }`, count 1-50, one `SaveChanges`, `201 FridgeItem[]`, no `Location`). The add dialog has "Liczba opakowań" (default 1); it calls the single endpoint for N = 1 and the bulk endpoint for N > 1. `onAdded` now takes `FridgeItem[]`. Toast "Dodano 3 opakowania." / "Dodano 5 opakowań." (strings in `i18n/pl/fridge.ts`). Tests: 3 new integration tests (identical items and contract, count 0/51 gives 400 and nothing created, other user's fridge gives 404); 3 new Playwright tests (add 3, invalid count blocks submit, axe light + dark).

### Deviations
- verify.sh --agent: backend and contract steps green (370 unit, 437 integration). The first run failed on `npm run check` (my test typing, fixed). The second run failed at `npm test` on 4 timeouts (20 s) in files I did not touch (StepList, ProductPicker, IngredientRow, toast); rerun alone: 27/27 pass. Steps after `npm test` (Playwright suite) were therefore not run by the script; I ran `fridge-shopping.spec.ts` alone: 50 passed.
- NumberField shows its own min/max messages for 0 and 51 ("Najmniejsza wartość to 1." / "Największa wartość to 50."); the custom message appears for fractions.
- `count` out of range is rejected by the service as `validation.failed` field error `count: out_of_range` (not by DataAnnotations).

### Model changes
None.

### Contract changes
New `POST /fridges/{id}/items/bulk`, schema `FridgeItemBulkWrite`; API.md §6, openapi.yaml, `backend/http/fridges.http`, `schema.d.ts` regenerated.

### Dependencies added
None.

### Requests for other tasks
None.

### Follow-ups
None.
