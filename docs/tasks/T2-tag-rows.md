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

## Report

### Summary
- The Przepisy tag filter is now a `TagFilter` component: 1 row on desktop and 2 on mobile (below 768 px). "Pokaż więcej" adds 2 / 4 rows, and once everything is visible the button reads "Pokaż mniej" and restores the start. No button when every tag fits.
- Rows are measured from the rendered chips (`offsetTop` relative to the filter box), and re-measured on resize (`ResizeObserver`), on breakpoint change and on collapse.
- Chips past the limit are `inert` and clipped (`max-height` at the first hidden row), so they take no focus and are not in the accessibility tree.
- Selected tags hidden on load, on collapse or on a breakpoint/width change move to the front. Toggling a chip never reorders.
- Files: `frontend/src/lib/components/catalog/tag-rows.ts` (+ `tag-rows.test.ts`, 16 Vitest cases), `frontend/src/lib/components/catalog/TagFilter.svelte`, `frontend/src/routes/przepisy/+page.svelte` (tag block replaced), `frontend/src/lib/i18n/pl/recipes.ts` (`showLess`), `frontend/tests/integration/tag-filter.spec.ts` (mobile and desktop projects, 60 mocked tags).
- Gate: `scripts/verify.sh --agent` is NOT green in a single run. See the verify result under Follow-ups. Backend (370 unit + 419 integration), contract, shared, `npm run check`, `npm run lint` and `npm test` (648) pass on every run.

### Deviations
- Spec says chips beyond the limit are "not rendered or inert". I render them all and use `inert` plus a `max-height` clip, because measuring rows needs every chip laid out. The clip is at the first chip of the first hidden row, so no part of a hidden row shows.
- Front-loading moves every hidden selected tag to the front (not only those on load). If more tags are selected than fit in the collapsed rows, the extra ones stay hidden. Spec does not say what to do then; I did not add a count or auto-expand.
- Front-loading also runs on resize and breakpoint change (the spec mentions only load and collapse). Without it a selected tag could be hidden by a resize, which breaks "an active filter is always visible".
- `aria-expanded` is `true` once the user has pressed "Pokaż więcej" (even before everything is visible), and the button `aria-controls` the group `#tag-filter`.
- "Pokaż więcej" reuses the existing `recipes.catalog.showMore` key (the same label as the list's load-more button). Only "Pokaż mniej" is new.
- The component assumes its tags are loaded before mount. The route already mounts it only when `allTags` is non-empty.
- No layout flash: measurement runs in the ResizeObserver callback, which fires before the first paint. I verified this through the Playwright assertions only, not a screenshot.
- Commit trailers name `Claude Opus 5.5`, as the brief specified. The session attribution guidance names `Haiku 5.5`, and this agent runs as Haiku 5.5. Trailers follow the brief; the coordinator may want to correct them.

### Model changes
None.

### Contract changes
None (no API change).

### Dependencies added
None.

### Requests for other tasks
None.

### Follow-ups
- Verify gate, final state: `scripts/verify.sh --agent` ran four times on this branch.
  - Backend unit (370) and integration (419), contract, shared, `npm run check`, `npm run lint` and `npm test` (648 in 44 files) passed on every run.
  - Playwright (`npm run test:integration`, 2 workers, machine shared with another agent) failed each time, on different tests: run 1, 4 `recipe-editor` desktop tests (30 s timeouts); run 2, the web server did not start within 180 s; run 3, 3 `recipe-view` axe tests; run 4, 2 `import-format` mobile axe tests (34 s).
  - Each failing spec passes when run alone (`recipe-editor` desktop 17/17, `recipe-view` desktop 23/23). The `tag-filter` spec passed in every run (20 results in the last log, none failed).
  - So the failures look like load-induced timeouts in axe tests, not caused by this change. The coordinator should check the full gate on a quieter machine, or consider raising the axe test timeouts or lowering the Playwright worker count under load.
- Visual check at phone and desktop widths was not done (no screenshot). Worth a glance in the running app before merge.
- If more tags are selected than fit in the collapsed rows, some stay hidden. Decide whether the filter should show a count or expand.
