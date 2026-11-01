# T2: Tag filter limited to rows, with "Pokaż więcej" (frontend)

**Wave v1.4 · no dependencies · model `haiku`, effort `medium` (small UI, but row measuring has edge cases)**

## Goal
PROJECT §3.1 (D-44). The tag filter on `/przepisy` takes too much space. Show 1 row on desktop and 2 on mobile (below `md`, 768 px). Each "Pokaż więcej" adds 2 rows on desktop or 4 on mobile; once everything is visible the button is "Pokaż mniej" and collapses to the start.

## Read first
PROJECT §3.1 · `routes/przepisy/+page.svelte` (the `role="group"` tag block) · `components/ui/Chip.svelte` · `frontend/DESIGN.md`.

## Skills
`svelte-core-bestpractices`, `svelte-code-writer` (autofixer on every changed `.svelte` / `.svelte.ts`).

## Owns
A new `components/catalog/TagFilter.svelte`, a pure helper `components/catalog/tag-rows.ts` + test, the tag block in `routes/przepisy/+page.svelte`, keys in `i18n/pl/recipes.ts`, a Playwright spec.

## Deliverables
- Rows are **measured from the rendered chips** (`offsetTop`), never assumed from a chip count, and recomputed on resize (`ResizeObserver`) and when the breakpoint changes.
- Chips beyond the limit are **not rendered or are `inert`**: a clipped chip must not take keyboard focus or be read by a screen reader.
- No button when every tag fits in the collapsed rows. The button sits under the chips, ≥ 44 px touch target, with `aria-expanded`.
- Selected tags that would be hidden on load (from `?tags=`) or on collapse move to the front. Toggling a chip never reorders chips.
- No layout flash that shows all tags before clamping, where avoidable.

## Acceptance
- Vitest: the helper for row grouping, limits, the growth steps, "everything visible".
- Playwright, Pixel 7 and desktop, with enough mocked tags: collapsed rows = 2 / 1; one press adds 4 / 2 rows; "Pokaż mniej" appears at the end and restores the start; few tags → no button; a selected tag from `?tags=` that would be hidden is visible; hidden chips can't be tabbed to; axe light + dark.
- `scripts/verify.sh --agent` is green.
