# Coordinator runbook

The **coordinator** is the main Claude Code session. It doesn't write feature code. It starts task agents, merges their branches, keeps `main` green and makes the decisions agents escalate.
Rules that agents follow are in [IMPLEMENTATION_PLAN.md §4](IMPLEMENTATION_PLAN.md). This file is the coordinator's side.

## 0. Starting (or resuming) a coordinator session
1. Read `CLAUDE.md`, `PROJECT.md`, `TECHNICAL.md`, `docs/IMPLEMENTATION_PLAN.md`, and this file.
2. Rebuild the state from git, not from memory:
   - `git log --oneline main` and `git branch --list 'task/*'` show what is merged and what is in flight;
   - `docs/tasks/*.md` with a `## Report` section are tasks that finished (merged task files are removed afterwards);
   - the **status board** below is the summary. Update it whenever something changes (commit it on `main`).
3. Check the environment once per session: `dotnet --version` (10.x), `node --version` (24.x), `docker info` (works without sudo).

## 1. Status board

All v1 tasks (T00, B1–B8, S1, F0–F6, T90) were merged on 2026-10-24 and their worktrees and branches removed. The per-task notes are in git history (`git show 1200bc8:docs/COORDINATOR.md`) and summarised in [AGENT_DECISIONS.md](AGENT_DECISIONS.md).
Waves v1.1–v1.2 came from the user's `notes.md` (removed; `git show b2dd346:notes.md`). The v1.1–v1.4 task files were removed after merging; `git log --diff-filter=D --name-only -- docs/tasks/` finds them.
For a new wave, add rows here:

### Wave v1.1 (user notes, 2026-10-24): complete 2026-10-25
Lane A: U1 → U2. Lane B: P1 → S2 → I1 (I1 also needs U1). G1 (Google sign-in) is done by the coordinator, and needs the user's OAuth client ID.

| Task | Slot | State | Branch | Notes |
|---|---|---|---|---|
| U1 | 1 | merged | task/U1-custom-units | merged 2026-10-24 + coordinator migration `U1_CustomUnits`. Agent gate green (337 unit, 362 integration, 556 vitest, 195 playwright); full verify on main green 2026-10-25 (at 42c9da1). Accepted: ×0.6 shows `1 ¼ puszki` without `~` (4.2 % < 5 %, D-31); unknown `customUnitId` → 400 `validation.failed` / `unit.not_found`; Program.cs wired `AddUnits`/`MapUnits` |
| P1 | 2 | merged | task/P1-product-prompt-ranking | merged 2026-10-24 + coordinator migration `P1_ProductIsVerified` (seeded/admin products verified). Full verify green (298 unit, 335 integration, 507 vitest, 183 playwright). Accepted: `isVerified` added to the Recipe/Variant/Fridge product DTOs; prompt only in the recipe editor's `IngredientRow`; cancelling the new-product form keeps the text, so the prompt can repeat |
| S2 | 3 | merged | task/S2-optional-missing | merged 2026-10-24. Full verify green except 5 mobile Playwright timeouts at load ~15 (U1 building); those 2 specs rerun green with 2 workers. Accepted: own `OptionalPrompt.svelte` (AlertDialog; `ConfirmDialog` can't tell Escape from its cancel button); deduction switches still don't filter add-missing (as before); harness `?optional=1` fixture |
| I1 | 4 | merged | task/I1-import-as-variant | merged 2026-10-25, no model changes. Full verify green (350 unit, 383 integration, 568 vitest, 219 playwright). Accepted (see AGENT_DECISIONS §5.7): wider skip rule (equal to target / existing / earlier-created variant), byte-identical photo reuse, missing file time keeps the target's, section edges as step anchors, 201 Location → variant, success toast; mocks must list transfer handlers before `GET /recipes/:id` |
| U2 | 5 | merged | task/U2-shopping-units | merged 2026-10-25 + coordinator migration `U2_ShoppingItemQuantity` (4 nullable columns, FK RESTRICT to custom_units). Full verify: everything green except 6 Playwright timeouts at load ~23 (I1 verifying) in auth-profile/ui-showcase; those specs + fridge-shopping rerun green with 2 workers (96 passed). Accepted: metric quantities show a decimal comma (`1,5 l`, PROJECT §10) via `shoppingQuantityText`, others U1's formatter; no piece-size selector in the dialogs (size kept on conversion; follow-up); amount-only items open in the base unit; conversion lives in the frontend (no backend `Convert` helper). Coordinator kept main's COORDINATOR.md (the agent's rebase reverted board rows). Follow-up: "Dodaj brakujące" could send the recipe's unit |
| G1 | 0 | merged | (coordinator, on main) | Google sign-in confirmed by the user 2026-10-25 on `npm run dev` (Chrome). D-36 login page + docs (595fd2e); FedCM for the button (82175be) fixed the popup hanging on /gsi/transform. Client ID and admin email in git-ignored `.env.local` / `deploy/.env`; the Docker stack (:8080) is not tried yet |

### Wave v1.2 (user notes, 2026-10-25): complete 2026-10-25
Lane A: R1 → R2 (both change the recipe view and `SelectionState`). Lane B: I2. PROJECT D-37–D-40 record the functional choices (assumptions marked).

| Task | Slot | State | Branch | Notes |
|---|---|---|---|---|
| R1 | 1 | merged | task/R1-recipe-view-variants | sonnet/medium. merged 2026-10-25, no model or contract changes. Full verify green with 2 workers (350 unit, 383 integration, 579 vitest, 235 playwright). Accepted: `SelectionState.openVariant` (re-applied on client navigation); the base entry pins the base (PROJECT §6.7 updated); visibility fetched lazily from `GET /recipes/{id}/variants`; additive `titleAside` on `Page`; `FavoriteButton` `addLabel`/`removeLabel`. Follow-up: `?wariant=` saves even when the picks equal the remembered ones |
| I2 | 2 | merged | task/I2-import-format-help | haiku/low. merged 2026-10-25, no model or contract changes. Full verify green with 2 workers (350 unit, 383 integration, 583 vitest, 247 playwright). Accepted: focusable scroll regions (`svelte-ignore`), table wrappers `role="group"`, limits taken from openapi / `RecipeWrite`. Watch: the agent saw 4 mobile `recipe-view.spec.ts` timeouts under two-agent load (green alone and on main) |
| R2 | 3 | merged | task/R2-servings | opus/medium. merged 2026-10-25 + coordinator migration `R2_Servings` (`recipes.servings`, `variants.servings_override`, nullable, CHECK 1–100). Full verify green (370 unit, 402 integration, 625 vitest, 263 playwright). Accepted (AGENT_DECISIONS §5.10): variant clear = inherit; §5.4 `~` rule over the task's wrong vector; `ScalingState` `kind` union, unknown kind → 400 `request.invalid`; >100 typed empties the field. Coordinator added servings to the I2 help page + a schema-coverage test (`fix(merge)`). Follow-up: recipe cards don't show servings |

### Wave v1.3 (user request, 2026-10-25): complete 2026-10-25
Lane A: V2 → C1 (both change `VariantService` and the recipe view). Lane B: L1 (leaves V2's two variant components alone). PROJECT D-41–D-43.

| Task | Slot | State | Branch | Notes |
|---|---|---|---|---|
| V2 | 1 | merged | task/V2-variant-actions | sonnet/medium. merged 2026-10-25, no model changes; contract `PUT /variants/{id}/visibility`. Full verify green (370 unit, 404 integration, 625 vitest, 302 playwright). Accepted: `SelectionState.reloadMatrix()` instead of `invalidate`; keys under `variants.variantMenu`; Publiczny still confirms; visibility item waits for the list's visibility. Follow-up: `visibility` in the matrix would drop the extra `GET /recipes/{id}/variants` |
| L1 | 2 | merged | task/L1-text-clipping | haiku/low. Sent back once (fixed only PageHeader). merged 2026-10-25: one `.truncate { padding-block: .2em; margin-block: -.2em }` rule in app.css, rail label `block`. Full verify green (276 playwright). The spec fails without the rule only for the recipe h1 (the reported case); the other checks are defensive |
| C1 | 3 | merged | task/C1-cook-counts | sonnet/high. Paused at the session limit, finished by a second agent in the same worktree. merged 2026-10-25 + coordinator migration `C1_CookCounts` (`base_count` + data fix, `user_recipe_cooks`); contract `POST /recipes/{id}/cooked`, `myLastCountedCookAt`, `cookCounted`. **`fix(merge)`**: `Cooked_SimultaneousRequests_CountExactlyOnce` failed on every run on main (3 × 500, serializable `TransactionScope` → serialization failure); both cook scopes now read committed. Full verify green (370 unit, 421 integration, 632 vitest, 326 playwright). Accepted: `SelectionState.countCook`, `ActionBar` wraps, `errors.ts` key, fake-clock test infra. Note: the resume prompt forgot the cache exports (memory) |

### Wave v1.4 (user notes.txt, 2026-11-01): complete 2026-11-01
Order: A1 and T2 first, then E2, S3, F7, P2, and W1 last (it touches the editor and the import dialog). At most 2 at once. PROJECT D-44–D-50.

| Task | Slot | State | Branch | Notes |
|---|---|---|---|---|
| A1 | 1 | merged | task/A1-admin-panel | opus/medium: authorization, a model change. merged 2026-11-01 + coordinator migration `A1_AdminGranted` (`users.admin_granted`, no data fix); contract `/admin/users`, `/admin/users/{id}/admin`, `/admin/units`. Agent gate green on its 6th run (370 unit, 433 integration, 658 vitest, 388 playwright). Full verify on main: 370 unit, 435 integration, 658 vitest, 384 playwright + 2 skipped + 4 failed at load ~24 (3 axe timeouts at 60 s, the debounce test `recipe-view:254`, which counts PUTs and is timing-sensitive); those 4 rerun green (10 results, both projects) at load ~22. Accepted: `IAdminAccess` reads the database (the `rl:admin` claim is gone, `ICurrentUser.IsAdmin` removed); merge target uses `Combobox`; new `ProductEditDialog`; `/admin/units` `q` also matches the product name; a login overlapping a grant for someone just removed from config can leave `is_admin` false until the next login. Follow-up: no nav item highlighted on `/admin`. **`test(infra)`**: `expect` 15 s, Vitest 20 s |
| T2 | 2 | merged | task/T2-tag-rows | haiku/medium: small UI, tricky row measuring. merged 2026-11-01, no model or contract changes. Agent gate never green (Playwright timeouts in unrelated specs, each run different). Full verify on main: 370 unit, 421 integration, 648 vitest, 344 of 348 playwright (2 skipped, 2 mobile `recipe-view` timeouts at load ~10); that spec rerun green (24) after raising the limits. **`test(infra)`**: Playwright test timeout 60 s, web server 300 s. Accepted: chips stay rendered, `inert` and clipped (measuring needs them); front-loading also on resize; more selected tags than fit stay reachable through Pokaż więcej |
| E2 | 3 | merged | task/E2-reorder-animation | haiku/low: one pattern. merged 2026-11-01; agent gate red on 14 Vitest timeouts at load ~14, `npm test` (652) and Playwright (350) green run alone. Coordinator `fix(merge)`: at the end of a list focus moves to the opposite arrow instead of the page. Accepted: `vitest-setup.ts` `getAnimations` polyfill, a wrapper `div` per step block. Full verify green (370 unit, 435 integration, 663 vitest, 392 playwright + 2 skipped) |
| S3 | 4 | merged | task/S3-shopping-delete | haiku/low: small UI, existing endpoint. merged 2026-11-01, no model or contract changes. Agent gate: 370 unit, 433 integration, 668 vitest, 399 playwright + 2 skipped + 3 failed (untouched specs at load ~30, green rerun). Accepted: a non-404 failure reloads the list quietly; the toast lives in `ShoppingBody`. Full verify on main: 370 unit, 439 integration, 408 playwright + 2 skipped; `npm test` failed once (`BottomSheet` focus test at load 26), then 668 green alone. Watch that test |
| F7 | 5 | merged | task/F7-fridge-multiple | sonnet/low: small additive endpoint. merged 2026-11-01; contract `POST /fridges/{id}/items/bulk`, no model change. Agent gate red on 4 Vitest timeouts at 20 s (files untouched, green alone), so its Playwright ran only the fridge spec (50). Accepted: single endpoint when N = 1; `NumberField`'s own min/max messages for 0 and 51; count checked in the service. Full verify: 370 unit, 439 integration, 663 vitest, 397 playwright + 2 skipped + 1 failed (the debounce test, now rewritten: `selection.svelte.test.ts` holds the count with fake timers) |
| P2 | 6 | merged | task/P2-recipe-pdf | sonnet/medium: new library. merged 2026-11-01 (8770139), no model or contract changes. Agent gate: 437 integration, 675 vitest, 409 playwright + 2 skipped + 3 timeouts in untouched specs, green rerun. Full verify on main green with 2 workers (370 unit, 439 integration, 680 vitest, 422 playwright + 2 skipped). Accepted: pdfmake with bundled Roboto (lazy, 769 + 855 KB raw), `pdfjs-dist` for tests, base named as on screen ("Przepis podstawowy"), removed slots struck through. Worktree `agent-a8967699a7e820762` and its branch remain: fully merged, but locked by the Claude process that owns the agent |
| W1 | 7 | merged | task/W1-web-import | opus/high: SSRF surface, model change. First agent stopped at the usage limit; a second one finished it in the same worktree. merged 2026-11-01 (6e9db59) + coordinator migration `W1_WebImport` (`recipes.source_url`, `recipes.import_locked`); contract `POST /recipes/import-url` and the lock fields. Full verify green (621 unit, 536 integration, 699 vitest, 450 playwright + 2 skipped). Real-backend check on a throwaway database: 5 blocked addresses → 400, a real page over HTTPS with its cover → draft, a page without JSON-LD → `no_recipe`, public create and visibility change on a locked recipe → 409; a redirect to a blocked address and the browser flow were not run against the real backend. Accepted (AGENT_DECISIONS §5.11): 10 s per fetch, `productName` in the draft, `coverImage` as `ImageInfo`, every step in `instructionSteps` |

### Wave v1.5 (audit fixes, user request 2026-11-01): running
From [AUDIT.md](AUDIT.md). PROJECT D-51–D-56. At most 2 at once. Order: X1, X2; then X3, X4 (needs X1, X2); then X5, X6 (need X1); X8 fits any free place; X7 last. X9 (a second audit) isn't a fix and isn't scheduled.

| Task | Slot | State | Branch | Notes |
|---|---|---|---|---|
| X1 | 1 | merged | task/X1-input-limits | sonnet/medium: many write paths, one rule. merged 2026-11-01 (411b555), no model change; contract: limits in API §0. First merge lost when the machine crashed at 15:30 (24 empty git objects, 38 empty files, moved aside, `main` reset to f19bba9, merged again; `git fsck` clean). Full verify on main with X2 first failed on 23 integration tests at the inotify limit (128), fixed by **`test(infra)`** 7f324dc (no config file watchers in `ApiFactory`); then green (656 unit, 635 integration, 701 vitest, 450 playwright + 2 skipped). Accepted: `ControlCharacterMiddleware` line in `Program.cs`; `/variants` paging field code `out_of_range`; a shopping entry that would make an oversized package stays on the list on "Gotowe"; limits 10^15 on deduction lines and file custom units, 1 000 000 on three product fields; JSON bodies over 25 MB aren't scanned (413). An oversized fridge row is readable and deletable but can't be updated until lowered |
| X2 | 2 | merged | task/X2-image-access | opus/high: authorization across every feature with images. merged 2026-11-01 + coordinator migration `X2_ImageReferenceIndexes` (GIN `jsonb_path_ops` on `recipe_steps.blocks`, `variants.step_ops`). Agent gate green on its 2nd run (621 unit, 597 integration, 699 vitest, 450 playwright + 2 skipped; first run lost the `BottomSheet` focus test at load ~16). Accepted: unknown id in a variant write is `image.not_owned`; two query methods on `IAppDbContext`; Polish `image.not_owned` text widened by the coordinator; a photo reused before leaving a fridge stays usable (AGENT_DECISIONS §8). PDF path checked by reading only. Worktree base was stale (`b2dd346`), so spawns now check it |
| X3 | 3 | merged | task/X3-revocable-sessions | opus/medium: auth + model change, small surface. Interrupted by the crash and resumed in the same worktree. merged 2026-11-01 + coordinator migration `X3_SessionVersion` (`users.session_version`, int, default 0). Agent gate green (656 unit, 647 integration, 701 vitest, 452 playwright + 2 skipped). Accepted: `session.svelte.ts` treats a 401 from logout as logged out; every user is signed out once on deploy; 30-second cache lifetime has no test (real clock). Full verify on main green (656 unit, 649 integration, 701 vitest, 452 playwright + 2 skipped) |
| X4 | 4 | merged | task/X4-resource-limits | sonnet/medium: concurrency + limit setup. merged 2026-11-01, no model change; 429 in the contract on the three catalog creates. Agent gate green (656 unit, 660 integration, 701 vitest, 452 playwright + 2 skipped). Accepted: sync `ImagePipeline.Process` stays public and ungated for tests (production uses `ProcessAsync`); over-limit images stay `400 image.invalid_type`. Storage quota stays a follow-up. Full verify on main green (656 unit, 662 integration, 701 vitest, 452 playwright + 2 skipped) |
| X5 | 5 | merged | task/X5-transactions | sonnet/medium: subtle, few files. merged 2026-11-01, no model change; contract: `cookCounted` description. Agent gate green on its 2nd run (656 unit, 651 integration, 452 playwright + 2 skipped; concurrency tests 5 runs in a row). Accepted: `Scopes.ReadCommitted()` is the only scope factory; the concurrent first-login failure wasn't reproduced, so that fix is by reading with the test kept as a guard; the frontend shows nothing for an uncounted deduction |
| X6 | 6 | blocked | task/X6-product-merge | opus/medium: rewrites stored recipe data. Stopped unfinished at the usage limit; work is in its worktree, resume there. X5 full verify not yet read: log `/media/jan/shared/jan/.cache/recipies-list-crash-2026-11-01/verify-x5.log` |
| X7 | 7 | todo | task/X7-remove-duplication | haiku/low: large but mechanical |
| X8 | 8 | todo | task/X8-deployment | haiku/low: config and docs |

States: `todo` → `running` → `review` (Report written) → `merged` (or `blocked` with a reason).

## 2. Loop
Repeat until every task is `merged`:

1. **Pick ready tasks**: `todo` tasks whose dependencies are all `merged` (plan §3). Start them in parallel, but no more than **2 at once** (user decision, 2026-10-24). Prefer the critical path (B3, B4, F0, F1, F2).
2. **Spawn** each one with the Agent tool, `isolation: "worktree"`, the prompt in §3, and a `model` + `effort` from §2.1. Set it to `running`.
   - **Two agents at once → Playwright runs with 2 workers** (user decision, 2026-10-25). Whenever a second agent is (or will be) running, both get `PLAYWRIGHT_WORKERS=2` in their `.env.local`; tell an already-running agent by SendMessage. The coordinator exports `PLAYWRIGHT_WORKERS=2` for its own `verify.sh` while any agent runs. With a single agent and an idle coordinator, leave it unset (Playwright's default).
3. **When an agent finishes**, read its Report and go through it:
   - *Model changes / Contract changes / Dependencies added*: check that they are justified and within the agent's own scope;
   - *Requests for other tasks*: turn them into notes on the affected task (or a small follow-up task) before that task starts;
   - *Deviations*: accept them, or send the agent back (SendMessage to the same agent) with a concrete fix request.
4. **Merge** it (§4). Set it to `merged`, update the board, and go back to step 1.

### 2.1 Model and effort (user decision, 2026-10-25)
Pass `model` and `effort` on every spawn.

| Model | Use for |
|---|---|
| `haiku` (Haiku 5.5) | Small UI changes, refactors, other low-risk tasks: local, easy to review, a mistake is cheap and visible |
| `sonnet` (Sonnet 5.5) | **The default**: every task that isn't clearly one of the other two |
| `opus` (Opus 5.5) | Only essential tasks with **high compound risk**: data model or migration-shaping changes, auth, contract changes many tasks build on, cross-cutting logic (scaling, variant resolution) where a subtle error spreads |

**Effort follows the task's complexity, not its workload.** A large but mechanical task (many files, one pattern) stays `low`; a small task with subtle logic or edge cases gets `medium` or `high`. Note the choice and the reason in the board's Notes column.

## 3. Spawn prompt

> You are implementing task `<ID>` of the RecipesList project, port slot `<n>`.
> First create `.env.local` in your worktree with `API_PORT=<5100+n>`, `WEB_PORT=<5200+n>` and `PREVIEW_PORT=<5300+n>`<, and `PLAYWRIGHT_WORKERS=2` (only when another agent runs, §2)>, and export them in every shell command that starts a server or Playwright. If the coordinator later tells you to set `PLAYWRIGHT_WORKERS=2`, add it to `.env.local`.
> Read `CLAUDE.md`, then `docs/tasks/<file>.md`, and every document it lists under "Read first". Follow `docs/IMPLEMENTATION_PLAN.md §4` exactly: file ownership, no migrations, test vectors in your own file, ports, and dependencies as separate `deps:` commits.
> Work on branch `task/<ID>-<slug>`. Commit in small Conventional Commits.
> When the acceptance criteria are met: `git fetch && git rebase main`, then run `scripts/verify.sh --agent` until it is green, append `## Report` (sections from plan §4.7) to the task file, commit, and stop. Do not merge.
> If something in the specs is contradictory or missing, do not guess silently. Choose the most conservative option, mark it in the Report under *Deviations*, and continue.

## 4. Merge procedure (one task at a time)
```bash
git checkout main && git pull --ff-only                  # no-op locally, keeps the habit for when there is a remote
git merge --no-ff task/<ID>-<slug> -m "merge: <ID> <title>"
```
Resolve conflicts with these rules:

| File | Resolution |
|---|---|
| `package-lock.json` | Take `main`'s version, keep both sides' additions in `package.json`, then run `npm install` to regenerate |
| `Directory.Packages.props` | Keep both sides' `PackageVersion` lines; if two versions of the same package clash, use the higher one |
| `schema.d.ts` | Take either side, then `npm run gen:api` |
| `openapi.yaml` / `API.md` | Both sides should be inside different feature sections; merge by hand. If they truly overlap, decide, and note it in the decision log |
| Entity configurations / `AppDbContext` | Keep both additive changes |
| Anything an agent did not own | Prefer `main`, and re-apply the agent's intent by hand if needed (note it on the board) |

Then:
1. If the merge brought **model changes**: `dotnet ef migrations add <ID>_<Short> --project backend/src/RecipesList.Infrastructure --startup-project backend/src/RecipesList.Api`, review the migration, and commit it.
2. If it brought **contract changes**: `npm run gen:api` and commit `schema.d.ts`.
3. Run **`scripts/verify.sh`** (the full mode, including the Migrations trait).
   - Green → commit the merge and move on.
   - Red because of the merge → fix it on `main` in a `fix(merge): …` commit if it's small (≤ ~30 lines); otherwise `git merge --abort` and send the agent back with the failure output.
4. Tell the still-running agents that `main` moved only if the merge touched files they depend on (SendMessage: "main now contains <ID>; rebase before finishing").

## 5. Escalate to the user
> **User instruction (2026-10-24): do not escalate for the rest of this session.** Decide yourself, ranking PROJECT.md first, then TECHNICAL.md, then the task files; record new functional decisions in PROJECT.md's decision log as `assumption` and note them on the board. Still never push, deploy, or touch non-local data.

Ask the user, and don't decide alone, when:
- a requested change contradicts PROJECT.md (a functional decision);
- two tasks' contract changes truly conflict;
- an agent fails the same gate twice after feedback;
- anything would push, deploy, or touch data outside the local machine.
