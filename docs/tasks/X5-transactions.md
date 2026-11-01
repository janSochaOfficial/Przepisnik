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
