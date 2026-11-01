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
