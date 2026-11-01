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
