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
