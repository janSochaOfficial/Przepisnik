# X4: Resource limits (backend)

**Wave v1.5 · after X1 and X2 (X2 changes `ImagesFeature`) · model `sonnet`, effort `medium` · no migration**

## Goal
Fix audit findings S3, S4 and S5 ([AUDIT.md](../AUDIT.md)). PROJECT D-54 sets the rules. A storage quota isn't part of this task: it stays a follow-up.

## Read first
`docs/AUDIT.md` (S3–S5) · PROJECT §11, D-54 · TECHNICAL §3.5, §3.7 · `Core/Images/ImageLimits.cs`, `ImagePipeline.cs`, `Api/Hosting/RateLimiting.cs`, `Api/Features/Auth/AuthFeature.cs`, how web import and file import use the image pipeline.

## Skills
`dotnet-webapi`.

## Deliverables
- **Failing test first**, for each behaviour below.
- **S3.** The pixel limit becomes 40 million, checked from the header before any bitmap is decoded. One `SemaphoreSlim` (2 permits) around decoding, shared by every path into the pipeline (upload, web import, file import), awaited with the `CancellationToken` and always released. Bitmaps are disposed on every path. Also check EXIF rotation doesn't keep two full bitmaps longer than necessary.
- **S4.** A per-user policy on write requests: 120 per minute for `POST`, `PUT`, `PATCH`, `DELETE` under `/api/v1`, configured in `RateLimitingOptions`, with 30 per minute more specifically on creating products, tags and utensils (the shared catalog). Prefer one global limiter or group-level setup over editing every endpoint. Existing narrower policies keep working. Authenticated users are keyed by id and anonymous by IP. Make sure the integration test configuration raises the limits, as it does for others, and a test sets them low to check the 429.
- **S5.** `/auth/config` gets its own policy (60 per minute per IP). Login stays at 10 per minute per IP. Logout leaves the login limit, so it can always end a session (only the new per-user write policy applies).
- The frontend already handles `429`? Check `errors.ts` and the client; a new write-limit response must show a Polish message rather than a raw error.
- TECHNICAL §3.5 and §3.7, API.md (and `openapi.yaml` if a response is added), PROJECT §11 if it mentions pixels.

## Owns
`Core/Images/**`, `Api/Hosting/RateLimiting.cs`, the rate-limit attachments in `Api/Features/**`.

## Acceptance
- An image of 40 million pixels is accepted (a generated PNG, or the limit made testable), and one above it → 400/413 as today, without a full decode.
- At most 2 concurrent decodes (unit test with a gate).
- Limits: 429 past each policy; separate partitions per user; `/auth/config` doesn't use up login attempts; logout works with the login limit exhausted.
- `scripts/verify.sh --agent` is green.

## Report

### Summary
- S3: `ImageLimits.MaxSourcePixels` is now 40 million, checked from the codec header before any bitmap exists (a header-only PNG claiming 10000x10000 is refused as `image.invalid_type`). `ImagePipeline.ProcessAsync` waits on one static `DecodeGate` (`SemaphoreSlim`, 2 permits, `ImageLimits.MaxConcurrentDecodes`) with the request token and always releases it; `LocalDiskImageStorage.SaveAsync` uses it, and upload, web import and file import all go through that. Memory: the upright image is no longer copied after decoding, `ResizeToFit` returns its input when nothing shrinks, rotated images dispose the decoded bitmap right after drawing, and the source is disposed once the full rendition exists, so only one full-size bitmap is alive at a time.
- S4: a global partitioned limiter in `RateLimiting.cs` counts `POST`/`PUT`/`PATCH`/`DELETE` under `/api/v1`: 120/min per user (per IP when anonymous), `WritesPerMinute`. Creating products, tags and utensils also has a `catalog-create` policy, 30/min per user (`CatalogCreatePerMinute`). Existing policies are unchanged. The integration host raises all new limits; new tests set them low.
- S5: `GET /auth/config` has its own `auth-config` policy (60/min per IP, `AuthConfigPerMinute`). Logout no longer has the login policy (only the write limit applies). Login stays at 10/min per IP.
- Frontend: `429` already maps to `rate_limited` in `client.ts`, with a Polish message in `i18n/pl/errors.ts`; no change needed.
- Docs: TECHNICAL §3.5 and §3.7, API.md (rate limit note), openapi.yaml (429 on the three catalog creates), `schema.d.ts` regenerated.

### Deviations
- `ImagePipeline.Process` (sync, ungated) stays public because the existing pipeline tests call it; production code only uses `ProcessAsync`. `DecodeGate` is public so tests can hold its permits.
- An image above the pixel limit returns `400 image.invalid_type` as before (no new code).
- The decode runs on a thread-pool thread (`Task.Run`) after the permit is taken.
- The existing `AuthEndpoints_OverTheLimit_Return429RateLimited` test used `/auth/config` as its second counted call; it now uses a login call, because config has its own policy.
- Write-limit 429s are documented once in API.md and in openapi.yaml only for the catalog creates (the endpoints with a dedicated limit), not on every write operation.

### Model changes
None.

### Contract changes
429 added to `CreateProduct`, `CreateTag`, `CreateUtensil` in openapi.yaml; API.md note on rate limits and the pixel cap.

### Dependencies added
None.

### Requests for other tasks
None.

### Follow-ups
- Storage quota per user (explicitly out of scope).
- The fixed-window limiter allows a burst of up to 2x the limit across a window boundary; acceptable for these limits.
