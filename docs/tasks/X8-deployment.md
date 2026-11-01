# X8: Deployment (config, docs)

**Wave v1.5 · no dependencies · model `haiku`, effort `low` (config and docs) · no migration**

## Goal
Audit findings S6, S7 and S8 ([AUDIT.md](../AUDIT.md)).

## Read first
`docs/AUDIT.md` (S6–S8) · TECHNICAL §9 · `deploy/compose.yaml`, `deploy/compose.dev.yaml`, `deploy/*.Dockerfile`, `deploy/Caddyfile`, `deploy/.env.example`, `deploy/README.md`.

## Deliverables
- **S6.** `POSTGRES_PASSWORD` is required everywhere in `deploy/compose.yaml`: `${POSTGRES_PASSWORD:?…}` with a clear message. Decided by the coordinator: one rule, no special case for local stacks. `compose.dev.yaml` keeps its default. `.env.example` and the README say how to set it, and that changing it for an existing database also needs `ALTER USER`, since the volume keeps the old one. Also check the API's connection string in `compose.yaml` uses the same variable.
- **S7.** Pin `postgres`, `caddy`, `node` and the .NET images to exact minor or patch versions that exist and that TECHNICAL §1 allows (Postgres 18, Node 24, .NET 10, Caddy 2). Check that a tag exists with `docker manifest inspect` or by pulling; don't invent one. `compose.dev.yaml` uses the same Postgres version. Caddy runs as non-root: a `USER` in `web.Dockerfile` with writable data and config directories, keeping binding to 80/443 working (the image's binary has `cap_net_bind_service`; verify it). The README explains that an existing Caddy volume owned by root needs a `chown` once, or certificates can't be written.
- **S8.** A README note: the session cookie is `Secure`, so production-mode sign-in needs HTTPS or `localhost`; plain `http://` on a LAN address doesn't work, even with `SITE_ADDRESS=:8080`.
- The README mentions upgrading pinned versions on purpose. TECHNICAL §1 and §9 are updated to say the images are pinned.

## Tests
This task's tests are the checks, recorded in the Report:
- `docker compose -f deploy/compose.yaml config` fails with the clear message without the password, and passes with one.
- `docker compose build web`, then the container starts as non-root (`id`), serves `/` and can bind its ports. Use a throwaway project name and a free host port, leave no containers behind, and don't touch `recipes-list-dev-db-1` or any existing volume.
- If a repo test or script reads these files (for example `scripts/verify.sh --e2e`), it still works, with the password passed.

## Acceptance
- `scripts/verify.sh --agent` is green.
