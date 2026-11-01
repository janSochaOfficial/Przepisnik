# X2: Image access (backend, security)

**Wave v1.5 · no dependencies · model `opus`, effort `high` (authorization across every feature that holds images) · no migration**

## Goal
Fix audit finding S1 ([AUDIT.md](../AUDIT.md)). PROJECT D-52 sets the rule: a photo is readable by its uploader, or by anyone who can see a recipe or variant that uses it. Otherwise 404.

## Read first
`docs/AUDIT.md` (S1) · PROJECT §4.4, D-52 · TECHNICAL §3.2, §3.7 · API.md §3 · `Api/Features/Images/ImagesFeature.cs`, `Core/Visibility/VisibilityRules`, `Infrastructure/Storage/OrphanImageCleaner.cs` (the list of everything that can reference an image, jsonb included).

## Skills
`dotnet-webapi`, `optimizing-ef-core-queries`.

## Deliverables
- **Failing test first**: a stranger reads a private recipe's photo and gets 200.
- **Read check** on `GET /images/{id}`: compose with `VisibilityRules`; never re-implement the fridge rule. Every kind of reference `OrphanImageCleaner` knows about counts: recipe cover, step blocks, variant operations and whatever else exists. A stranger, a former fridge member and a viewer of a recipe that went private all get 404 `image.not_found`, the same response as an id that doesn't exist.
- **Close the bypass.** With this rule, referencing someone's image id from your own recipe would grant you access to it. So a recipe or variant write may only reference images its author can already read; otherwise 400. The code `image.not_owned` already exists in API.md §9: see what it guards today, and reuse it rather than adding a second rule. Cover create, update, variants, file import and web import. Saving an existing recipe with an existing photo keeps working, including when the author's variant uses a photo of the base recipe.
- **Archived recipes** (§4.4, D-27) and locked web imports follow the same visibility rules.
- **Caching.** `Cache-Control: private, max-age=86400` (D-52), no `public`, no `immutable`.
- **Cost.** One indexed query per image. Don't load documents to scan them in C#; if jsonb needs a containment query, use parameterized SQL. Check the query plan on the jsonb path. If an index would be needed, report it as a model change rather than adding a migration; the coordinator will generate it.
- **Other paths.** Check that recipe export and the frontend PDF (which fetches images in the browser) still work, and that a variant or list page never produces a 404 for a photo the viewer should see. Export must not hand out a photo the requester couldn't read.
- **Docs.** TECHNICAL §3.7, API.md §3 and `openapi.yaml` (404 on the GET already exists; check).

## Owns
`Api/Features/Images/**`, `Core/Images/**`, an additive method in `VisibilityRules`, image-reference validation in recipe, variant, transfer and web-import write paths.

## Acceptance
- Integration matrix: uploader / public viewer / fridge member / former fridge member / stranger × cover / step photo / variant photo / unreferenced upload. The D-22 "joining or leaving a fridge changes access immediately" case is included.
- The bypass test: referencing another user's private image → 400, and it stays unreadable.
- Thumb and full behave the same. The `Cache-Control` header is asserted. Anonymous still gets 401.
- `scripts/verify.sh --agent` is green.
