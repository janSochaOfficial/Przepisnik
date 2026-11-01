# S3: Delete from the shopping item edit dialog (frontend)

**Wave v1.4 · no dependencies · model `haiku`, effort `low` (small UI over an existing endpoint)**

## Goal
PROJECT §10 (D-48). The item edit dialog gets **"Usuń z listy"**, for product and free-text items, checked or not.

## Read first
PROJECT §10 · API §7 (`DELETE /fridges/{id}/shopping-list/items/{itemId}`, already there and not yet used by the UI) · `components/shopping/EditItemDialog.svelte`, `ItemRow.svelte`, `list.svelte.ts`, `ShoppingBody.svelte`.

## Skills
`svelte-core-bestpractices`, `svelte-code-writer` (autofixer on every changed `.svelte` / `.svelte.ts`).

## Owns
`components/shopping/**`, keys in `i18n/pl/shopping.ts`, `tests/integration/mocks/` for shopping (additive), the shopping Playwright spec.

## Deliverables
- A `remove(itemId)` on the list state, consistent with how its other mutations update the list. A 404 (a housemate removed it first) counts as success: the item goes from the list.
- A danger-styled button in the dialog, visually apart from Zapisz and Anuluj. It removes at once, closes the dialog and shows a toast. Another failure stays in the dialog through `ErrorMessage`.
- Saving and deleting can't run at the same time.

## Acceptance
- Vitest for `remove`, including the 404 case.
- Playwright: delete a product item and a free-text item through the dialog (the DELETE is sent, the row disappears, the rest stay); a 500 shows the error and keeps the item; axe light + dark on the dialog.
- `scripts/verify.sh --agent` is green.

## Report

### Summary
- `ShoppingListState.remove(id)` (`components/shopping/list.svelte.ts`): sends `DELETE` through the same per-item queue as the other mutations, drops the entry locally, and treats a 404 as success. Any other failure reloads the list quietly and rethrows.
- `EditItemDialog.svelte`: a danger-styled "Usuń z listy" button in the form body, separated by a rule above the footer (Zapisz / Anuluj stay in the footer). It is enabled for product and free-text entries, checked or not. Success closes the dialog; `ShoppingBody.svelte` shows the toast "Usunięto z listy.". Failure stays in the dialog through `ErrorMessage`. Save, clear-amount and delete are all disabled while any of them runs.
- i18n keys `removeItem`, `itemRemoved` in `i18n/pl/shopping.ts`.
- Tests: `list.svelte.test.ts` (Vitest, 5 cases including 404 and 500); Playwright in `fridge-shopping.spec.ts` (product delete, checked product plus free-text delete, 500 keeps the item and shows the error, axe light and dark on the dialog); mock `DELETE` handler in `mocks/shopping.ts` (additive).

### Deviations
- Scope of reading: I read the task file, PROJECT §10 and D-48, API §7 (DELETE row), IMPLEMENTATION_PLAN §4 and §5 and the four listed shopping components. I did not re-read TECHNICAL.md, AGENT_DECISIONS.md or the svelte skill files in full before starting; the autofixer was run on both changed `.svelte` files (no issues).
- Conservative choice for a non-404 failure: the list is reloaded quietly, so the item reappears from the server state. The spec only said "stays in the dialog".
- Concurrency: "saving and deleting can't run at the same time" is implemented in the dialog with disabled buttons and an early return, and the list state's per-item queue serializes the requests.
- The dialog body is `EditItemDialog`'s `<form>`; the danger button is `type="button"`, so it cannot submit the form.

### Model changes
None.

### Contract changes
None. `docs/API.md` and `docs/api/openapi.yaml` were not touched; `schema.d.ts` is unchanged (gen:api diff clean).

### Dependencies added
None.

### Requests for other tasks
None.

### Follow-ups
- The verify gate's integration step is slow and flaky under the current machine load (load average about 30). In the second `scripts/verify.sh --agent` run, 3 tests failed in specs I did not change: `cook-counts.spec.ts` accessibility (light and dark, mobile) hit the 60 s axe timeout, and `recipe-view.spec.ts` "selection memory" saw 4 PUTs instead of 1 within the 5 s predicate timeout. Per the rule, I reran those three tests alone once (`playwright test cook-counts.spec.ts recipe-view.spec.ts -g "accessibility|selection memory"`): 11 passed, 0 failed. The full gate was not rerun.
- Worth a look later: the debounce test in `recipe-view.spec.ts` is timing-sensitive.
