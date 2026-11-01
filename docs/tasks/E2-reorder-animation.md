# E2: Animated reordering in the recipe editors (frontend)

**Wave v1.4 · no dependencies · model `haiku`, effort `low` (one pattern in a few places)**

## Goal
PROJECT D-47. When rows change order while editing, they slide to their new places instead of jumping.

## Read first
`components/recipe-editor/IngredientList.svelte`, `StepList.svelte`, `lists.ts`, `blocks.ts` · `frontend/DESIGN.md` (motion) · the `prefers-reduced-motion` rule in `app.css`.

## Skills
`svelte-core-bestpractices`, `svelte-code-writer` (autofixer on every changed `.svelte`).

## Owns
`IngredientList.svelte`, `StepList.svelte`, a small shared motion helper if useful, a Playwright spec.

## Deliverables
- `animate:flip` from `svelte/animate` on the keyed `{#each}` of ingredient rows, steps, and the blocks inside a step (images can move there). Every reorder path animates: arrow buttons and the desktop drag and drop. The variant editor uses the same components, so it gets this too.
- The duration matches DESIGN.md's motion or about 200 ms. Under `prefers-reduced-motion: reduce` the duration is 0; the global CSS rule doesn't cover a JS-driven `animate:` on its own, so check this explicitly.
- **Focus stays on the arrow button that was pressed**, so repeated presses keep working by keyboard. Typed text and row state are untouched, and the moving row isn't clipped or painted under its neighbours.

## Acceptance
- Playwright (recipe editor): pressing "move down" starts an animation on the moved row (`element.getAnimations()` is non-empty) and the order changes; focus remains on the button; with `reducedMotion: 'reduce'` no running animation is left; the final order is what gets saved.
- `scripts/verify.sh --agent` is green.

## Report

### Summary
- Ingredient rows, steps and the blocks inside a step (text and photo blocks) use `animate:reorder`, a FLIP slide of 200 ms built on `svelte/animate`'s `flip`. The duration is 0 under `prefers-reduced-motion: reduce` (checked in JS, `motion.ts`). Every reorder path animates: arrow buttons and drag and drop (drop goes through the same keyed each).
- Focus: the arrow buttons (rows, steps, photo blocks) call `keepFocusAfter`, which re-focuses the pressed button after the DOM move. Typed text and row state are untouched.
- The moving row is `relative` and gets `z-index: 1` while sliding, so it is not painted under its neighbours. No clipping containers were added.
- Tests: `motion.test.ts` (duration with and without reduced motion, focus restore), and `tests/integration/recipe-reorder.spec.ts` (4 runs: mobile and desktop, normal and reduced motion). The spec checks that `getAnimations()` is non-empty after "move down", focus stays on the button, no animation is running under reduced motion, and the saved PUT body carries the new order.

### Deviations
- **Focus on a disabled button.** When a press moves a row to the end, its "move down" button becomes disabled and cannot take focus, so focus is not kept there. Keeping it focusable (aria-disabled) would change `IconButton` for every user, so I left it as is. Follow-up below.
- **Photo block wrapper.** To make `animate:` legal on the blocks of a step, each block is wrapped in a `<div class="relative">`. The layout is unchanged (the spacing comes from the step's `gap-3`).
- **`frontend/vitest-setup.ts` touched** (not in Owns). It gained a guarded `Element.prototype.getAnimations` polyfill, because jsdom has no Web Animations API and the keyed `animate:` calls it. The guard `typeof Element !== 'undefined'` keeps node-environment tests working. The change is additive.
- **Variant editor** uses the same components, so it gets the animation. It has no separate test in this task.
- **Verify gate not green in two runs.** Run 1 failed in `npm test` because of my first polyfill (a missing `Element` guard), fixed in commit `8a59794`. Run 2 failed in `npm test` with 14 Vitest component tests timing out at 5 s. The machine was under load (load average about 14) while another agent's gate ran in parallel. The same `npm test` run alone passed 652/652, so I judge the failures to be load-related and not caused by this change. The gate stopped at `npm test`, so `npm run test:integration` did not run inside it. I ran it on its own: 350 passed (mobile and desktop).

### Model changes
None.

### Contract changes
None.

### Dependencies added
None.

### Requests for other tasks
None.

### Follow-ups
- Keep the "move down" and "move up" controls focusable when they reach the end (`aria-disabled` instead of `disabled`) so keyboard users keep their place. This needs a decision on `IconButton`, which is shared.
- The 5 s Vitest timeout is tight for component tests when several gates run at once. Raising it globally is a separate decision.

### Gate results (agent mode, branch rebased on main at 9cc3fdd)
- `dotnet format`, `dotnet build`: pass.
- `dotnet test`: unit 370/370, integration 419/419 (Category=Migrations excluded).
- Contract lint, `gen:api` diff, seed and test-vector validation: pass (249 products, 35 tags, 50 utensils).
- `npm run check`: 0 errors, 0 warnings. `npm run lint`: pass.
- `npm test`: 652/652 when run alone (the failed run above was under load).
- `npm run test:integration`: 350/350 when run alone.
