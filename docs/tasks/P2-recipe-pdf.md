# P2: Download a recipe as PDF (frontend)

**Wave v1.4 · no dependencies · model `sonnet`, effort `medium` (a new library and layout; must mirror the screen's state exactly)**

## Goal
PROJECT §4.9 (D-45). "Pobierz PDF" in the recipe view's top-right menu downloads a real `.pdf` of exactly what is shown. Not `window.print()`.

## Read first
PROJECT §4.9, §5.3–5.5, §5.7, §6.7 · `routes/przepisy/[id]/+page.svelte` (the menu, `exportIt`, `selection`, `active`) · `lib/state/selection.svelte.ts` · `components/recipe-view/rows.ts`, `IngredientRow.svelte`, `StepList.svelte`, `ServingsControl.svelte` · `lib/domain/format.ts` · `recipe-editor/transfer.ts` (how a file download is triggered) · `frontend/DESIGN.md`.

## Skills
`svelte-core-bestpractices`, `svelte-code-writer` (autofixer on every changed `.svelte` / `.svelte.ts`).

## Decisions already made
- **Generated in the browser.** The screen state (picks, custom mix, scaling, unit setting) lives on the client and all formatting is client code, so no contract or backend change.
- **Library:** `pdfmake` is suggested for automatic wrapping and page breaks; choose another MIT-compatible library if it serves better and say why in the Report. Add it as a separate `deps:` commit. It and the fonts **must load lazily** on first use (dynamic `import()`), keeping them out of the initial bundle; state the chunk size in the Report.
- **Fonts trap:** every Polish letter must render: `ąćęłńóśźż ĄĆĘŁŃÓŚŹŻ`, plus the fraction glyphs ¼ ½ ¾, `×` and `~`. The `@fontsource` files are split into `latin` and `latin-ext` subsets, and PDF libraries can't use woff2 subsets or variable fonts directly. Use a full-coverage static font under a compatible licence (the app's fonts if obtainable in a suitable form, otherwise pdfmake's bundled Roboto), and record the licence in `SOURCES.md` if you add font files.
- **Cover trap:** images are served as WebP, which PDF libraries don't embed. Decode through a canvas and embed as JPEG, capping the size sensibly. A failed cover load still yields a PDF.

## Owns
A new `lib/pdf/` (or `components/recipe-view/pdf/`): a **pure** `buildRecipeDocument(model)` that turns the shown state into a document definition, separate from the lazy rendering/download; the menu item in `routes/przepisy/[id]/+page.svelte`; keys in `i18n/pl/variants.ts` (every string in the PDF is Polish and lives in i18n); a Playwright spec.

## Deliverables
- Reuse the same rows and formatters as the screen; don't reformat amounts separately. Whatever the screen says for an ingredient (including `~`, "do smaku", notes, "opcjonalnie") the PDF says.
- Content per PROJECT §4.9. The variant line names the shown variant, "Przepis bazowy" or "Własna kombinacja". When scaled, show the scaling as the banner does. Text blocks only from steps: **no step images and no captions**.
- File name: a safe slug of the title, plus the variant name when one is shown, ending in `.pdf`.
- The menu closes; a busy state prevents double generation; a failure shows a toast.
- Layout: A4, readable in black and white, sensible page breaks (a heading doesn't end a page).

## Acceptance
- Vitest on `buildRecipeDocument`: scaled amounts equal the screen's formatter output; metric vs kitchen setting differ; variant/custom-mix naming; **no image other than the cover**, with step images and captions absent; no cover → no image node.
- Playwright: choose a variant and set scaling → menu → a download event with a `.pdf` name, bytes starting `%PDF-`; extract the text (a dev-only `pdfjs-dist` is acceptable, or an equivalent) and assert the scaled amount, the variant name and the Polish letters come through as text; cover image failing (mock 500) still downloads; the embedded image count is 1 with a cover and step photos, 0 without a cover; axe on the open menu.
- The initial bundle doesn't contain the PDF library.
- `scripts/verify.sh --agent` is green.
