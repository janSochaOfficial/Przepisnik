# X7: Remove duplication (refactor)

**Wave v1.5 · after X1–X6, which touch the same files · model `haiku`, effort `low` (one mechanical pattern per item) · no migration, no contract change, no behaviour change**

## Goal
Audit findings D2–D10 ([AUDIT.md](../AUDIT.md), table "Repeated code"). D1 was done in X1.

## Read first
`docs/AUDIT.md` · TECHNICAL §3.2, §3.4, §7 · `Core/Visibility/VisibilityRules`.

## Skills
`svelte-core-bestpractices` and the `svelte-code-writer` autofixer for D9; `optimizing-ef-core-queries` for D8.

## Deliverables
One commit per item, in this order, so that any one can be reverted:
- D4 `EscapeLike`: keep `NameSearch`.
- D3 one `CappedRead` helper. Each caller keeps its own exception or error code.
- D2 one `ImageRecords.StoreAsync`, including cleanup on failure.
- D5 use `ValidationErrors` instead of hand-built dictionaries. Field names and codes stay byte-identical.
- D6 one private factory in `FridgeItemService`. `CreateAsync` may call `CreateManyAsync`.
- D7 one ordering helper in `ShoppingListService`, translatable to SQL.
- D8 one expression helper in `VisibilityRules`. It must stay translatable to SQL: no compiled delegate or method call inside the expression. Re-run the visibility test matrix.
- D9 shared `ProductFields.svelte` for `ProductEditDialog` and `NewProductDialog`. Same labels, order and validation.
- D10 shared DTO records only where the contract's shape is the same. If the generated OpenAPI would change, leave that pair alone and say so in the Report.

Skip an item that turns out riskier than it looks, and name it in the Report. Tests aren't weakened: no assertion is removed or edited, except where a test refers to a moved type.

## Acceptance
- No test changes behaviour; the contract comparison test and the visibility matrix are green.
- `scripts/verify.sh --agent` is green.
