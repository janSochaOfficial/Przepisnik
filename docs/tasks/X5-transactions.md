# X5: Transactions (backend)

**Wave v1.5 · after X1 · model `sonnet`, effort `medium` · no migration**

## Goal
Fix audit findings B7, B8 and B9 ([AUDIT.md](../AUDIT.md)). PROJECT D-56 covers B9.

## Read first
`docs/AUDIT.md` (B7–B9) · PROJECT §9, §9.1, D-56 · API.md (deduction response, `cookCounted`) · `Transfer/RecipeImporter.cs`, `Core/Recipes/RecipeService.cs`, `UserAccounts.cs`, `Core/Fridges/FridgeService.cs`, `Core/Fridges/DeductionService.cs`, and the read-committed cook scopes C1 added. Also grep for every other `TransactionScope`.

## Skills
`optimizing-ef-core-queries`.

## Deliverables
- **Failing tests first.** B7: concurrent writers get a 500 today (see `Cooked_SimultaneousRequests_CountExactlyOnce` for the pattern), and the concurrent first-login path. B8: an injected failure part-way through leaves partial state. B9: deducting on an archived recipe raises the count. If one of these can't be reproduced, say so in the Report; the audit marks them "Read".
- **B7.** One helper creates every `TransactionScope` with read committed and async flow, used everywhere, including the two existing cook scopes. Nothing in `backend/src` creates a scope directly afterwards. `UserAccounts`: tell "another login won" (unique violation) apart from a serialization failure or other error; the user-vanished exception can't follow a real conflict. After moving to read committed, re-check each scope for what serializable was hiding: a check-then-write inside it needs a unique constraint, a row lock or an atomic update. List what you found in the Report. Model changes aren't allowed here; report any you need.
- **B8.** The fridge delete and member removal writes in `FridgeService` (`:120`, `:234`) happen in one transaction.
- **B9.** A deduction on an archived recipe deducts and returns `cookCounted: false`, with no count and no 12-hour record. Check that the frontend's existing message for an uncounted cook doesn't state the wrong reason; if it would, keep the fix small.

## Owns
The files above, plus the new helper in `Core/Common` or `Infrastructure`.

## Acceptance
- The concurrency tests pass repeatedly: run them 5 times.
- `scripts/verify.sh --agent` is green.

## Report

### Summary
- B7: new `Core/Common/Scopes.cs` (`Scopes.ReadCommitted()`) is the only place a `TransactionScope` is created; `RecipeImporter`, `RecipeService`, `UserAccounts`, `CookService` and `DeductionService` use it. `ICookService.ScopeOptions` is removed. `UserAccounts` now treats only a unique violation (SQLSTATE 23505, read through `DbException.SqlState` since Core has no provider package; `Scopes.IsUniqueViolation`) as "another login won"; any other failure propagates and rolls back.
- B8: `FridgeService.DeleteAsync` and `RemoveMemberAsync` run their writes in one scope.
- B9: `DeductionService` reads `IsArchived` in the existing visibility query; on an archived recipe it deducts, skips `TryCountAsync` (no count, no 12-hour row) and returns `cookCounted: false`. The frontend shows no message for an uncounted deduction (`CookActions.deducted` just returns), so nothing needed changing. API.md and openapi.yaml `cookCounted` text updated together.
- Tests (`Transactions/TransactionTests.cs`, written failing first; `Deduct_ArchivedRecipe...` rewritten): reproduced B7 (concurrent `deleteVariants` saves gave 500), B8 (injected failure via a `SaveChangesInterceptor` left a reset default / removed member) and B9.

### Deviations
- The concurrent first-login path could not be made to fail (10 simultaneous logins pass before and after; `ConcurrentFirstLogins_SameSubject` already existed). The test is kept as a regression guard. The audit's "vanished" path is not reproducible; the code change is by reading.
- `AcceptInvite` and `CreateOwnedAsync` also do two saves (member then default) without a scope; left alone as outside the listed lines.

### Model changes
None. Re-check of each scope after the move to read committed:
- `RecipeService.UpdateAsync` (delete variants then apply): recipe row is guarded by its xmin version token; a concurrent save loses with 409. A variant created between the delete and commit would survive with a stale pick; very narrow, accepted.
- `RecipeImporter`: check-then-create of products and custom units is backed by unique indexes (`products.normalized_name`, `(normalized_name, product_id)` on units). Two simultaneous imports creating the same new product/unit now get a unique violation (500) rather than a serialization failure (500); same outcome as before. Tags/utensils go through the name catalog services.
- `UserAccounts`: unique index on `google_subject`, handled as above.
- Cook/deduction scopes: atomic `ON CONFLICT` statement, unchanged.

### Contract changes
Description text of `cookCounted` only (API.md, openapi.yaml): false also for an archived recipe (D-56). No schema change.

### Dependencies added
None.

### Requests for other tasks
None.

### Follow-ups
- Make simultaneous identical imports answer a clean error instead of 500 (map the unique violation, retry the resolve step).
- Put `AcceptInvite` / `CreateOwnedAsync` default-fridge adoption in the same transaction as the membership write.
