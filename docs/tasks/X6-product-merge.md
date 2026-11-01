# X6: Product merge (backend, maybe frontend)

**Wave v1.5 · after X1 · model `opus`, effort `medium` (touches ingredient and jsonb data across recipes and variants) · no migration expected**

## Goal
Fix audit findings B5 and B6 ([AUDIT.md](../AUDIT.md)). PROJECT D-55 sets the rules.

## Read first
`docs/AUDIT.md` (B5, B6) · PROJECT §4.2, §5.1, §5.6, §6.1, §7.2, §7.3, D-55 · `Api/Features/Catalog/ProductAdmin.cs`, `Api/Features/Units/UnitAdmin.cs`, `Core/Fridges/DeductionService.cs` (`:224`), `IQuantityConverter`, how variant operations refer to products and ingredients, and the deduction and shopping paths in the frontend (does the UI combine duplicate rows?).

## Skills
`optimizing-ef-core-queries`; for any `.svelte` change `svelte-core-bestpractices` and the `svelte-code-writer` autofixer.

## Deliverables
- **Failing tests first**: a merge leaves `woda` twice; deducting a recipe with duplicate products; changing `measureKind` on a product used only by a variant operation or a custom unit.
- **Combine (B5).** Within one transaction: when a recipe has both products and both amounts convert to base units, keep one row with the summed amount (and a sensible unit: the entered unit if both match, otherwise base). A "do smaku" row or an amount that doesn't convert → keep both rows. Optional flags that differ → keep both rows. The same applies to ingredient lists inside variant documents; a variant operation that targets a removed row must keep resolving. Add the test vectors for this case to `shared/test-vectors/variants/X6.json` if you touch resolution.
- **Deductions accept duplicates.** `DeductionService` no longer rejects two lines for one product when they come from such a recipe: it sums them. Check the frontend dialog and "Dodaj brakujące" on a recipe with duplicates (keys, switches), and fix only what is broken.
- **Incompatible merge (B6).** Refuse with `product.merge_incompatible` when `measureKind`, `gramsPerMl`, `gramsPerPiece`, `hasSizes` or piece data differ in a way that changes what stored amounts mean. Fields that are only about display don't block a merge. List your choice per field in the Report.
- **In use (B6).** `IsReferencedAsync` also finds variant operations (jsonb, parameterized query), custom units and any other reference `RepointJsonbAsync` knows about. Check that the same concern doesn't apply to other edited fields, e.g. `gramsPerMl` or `gramsPerPiece`: if changing them also corrupts stored amounts, block them the same way and report it.
- Update `AGENT_DECISIONS.md` only through the Report. API.md's merge and update error lists change with `openapi.yaml`.

## Owns
`Api/Features/Catalog/ProductAdmin.cs`, `Api/Features/Units/UnitAdmin.cs` (if needed), `Core/Fridges/DeductionService.cs`, catalog and deduction tests, API.md catalog section.

## Acceptance
- Integration: recipe and variant data after a merge is correct for convertible, non-convertible and "do smaku" pairs; a cook and undo on a recipe with duplicates; a refused merge changes nothing; `measureKind` change refused for each reference type; the transaction rolls back on failure.
- `scripts/verify.sh --agent` is green.
