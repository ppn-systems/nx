# 8 — Package the server and every satellite as GHCR images, add release-only CI/CD, Cloudflare Tunnel deploy, and secrets/variables docs

> **Type:** ci
> **Scope:** `shared: build/deploy` (`.github/workflows`, `deploy/`, `docs/deploy/`)
> **Depends on:** none
> **Declared paths:**
> - `.github/workflows/packages.yml`
> - `.github/workflows/deploy.yml`
> - `.dockerignore`
> - `deploy/**`
> - `docs/deploy/**`
> - `scripts/gh-bootstrap-environments.sh`
> - `docs/execution/8-packages-cicd-cloudflare-deploy.md`

## Context

The owner wants: the server (`Nx.Host`) as one package and **each satellite as its own package**, built by CI and kept ready; images must **not** be rebuilt on every merge (too slow/costly) — build only when a release is published or when someone runs the workflow by hand (same model as the `ppn-systems/nalix` repo: `release: published` + `workflow_dispatch`). Deploy goes through a **Cloudflare Tunnel** (no open inbound ports); GitHub Actions reaches the host by **SSH through Cloudflare Access** with a service token. Two GitHub Environments: **staging** (auto-deployed after a release is published) and **production** (manual, approval-gated). Secrets and variables must be clearly separated and documented so the owner can configure them later; a bootstrap script must create both environments and prompt for every value. The upcoming `Nx.FCM` push satellite and the Zalo connector must already have their secret/variable names reserved.

## Findings

- Verified: CI builds/tests on every push/PR but never builds images — `.github/workflows/ci.yml:1-120`; it already AOT-publishes `Nx.Host`, `Nx.Sidecar`, `Nx.Connector.Messenger` for `linux-x64` (`ci.yml:107-113`).
- Verified: release drafts already exist with tag template `v$RESOLVED_VERSION` — `.github/release-drafter.yml:1-2`, `.github/workflows/release-drafter.yml`.
- Verified: `nuget.config` maps `Nalix.*` and `Zalo.Net` to both `github` and `nuget.org` sources — `nuget.config:1-13`; `Zalo.Net` `1.1.0` and Nalix packages are on nuget.org (checked 2026-12-18), so image builds can restore from nuget.org only; CI optionally adds the GitHub Packages feed with `secrets.GH_PACKAGES_TOKEN` — `ci.yml:52-62`.
- Verified: service projects and current state: `server/Nx.Host` (Nalix WebSocket, `NX_WS_PORT`…), `satellites/Nx.Sidecar` (HTTP, `/healthz` at `satellites/Nx.Sidecar/Program.cs:60`), `satellites/Nx.Connector.Zalo` and `satellites/Nx.Connector.Messenger` are skeletons that print one line and exit (`satellites/Nx.Connector.Zalo/Program.cs:12-18`). All are `PublishAot`.
- Verified: configuration env vars today — Host (`server/Nx.Host/Configuration/HostOptions.cs:47-105`): `NX_ENVIRONMENT, NX_WS_HOST, NX_WS_PORT, NX_WS_PATH, NX_MAX_CONNECTIONS, NX_AUTO_MIGRATE, NX_CERT_PATH, NX_POSTGRES_CONNECTION_STRING, NX_BOOTSTRAP_ORG_SLUG, NX_BOOTSTRAP_ORG_NAME, NX_BOOTSTRAP_OWNER_EMAIL, NX_BOOTSTRAP_OWNER_NAME, NX_BOOTSTRAP_OWNER_PASSWORD, NX_SIDECAR_PUBLIC_URL, NX_STORAGE_TICKET_SECRET`; Sidecar (`satellites/Nx.Sidecar/Configuration/SidecarOptions.cs:46-77`): `NX_ENVIRONMENT, NX_STORAGE_TICKET_SECRET, NX_S3_ENDPOINT, NX_S3_PUBLIC_ENDPOINT, NX_S3_BUCKET, NX_S3_REGION, NX_S3_ACCESS_KEY, NX_S3_SECRET_KEY, NX_S3_FORCE_PATH_STYLE, NX_LOCAL_STORAGE_DIR`.
- Verified: the root `docker-compose.yml` is a dev-only stack (Postgres 17 + MinIO) — `docker-compose.yml:1-50`; there is no `deploy/` folder and no Dockerfile.
- Verified (prior art in a sibling project): satellites run with no `ports:`, `read_only: true`, `cap_drop: [ALL]`, small `mem_limit`; `cloudflared` image pinned and run as `tunnel --no-autoupdate run` with `TUNNEL_TOKEN`; tunnel ingress (public hostname → `http://<service>:<port>`) is configured in the Cloudflare Zero Trust dashboard; production and staging use different tunnels; values are upserted into the host's `.env` without echoing.
- Suspected: Native AOT inside Docker needs the `mcr.microsoft.com/dotnet/sdk:10.0-noble-aot` build image (clang/zlib preinstalled) and runs on `mcr.microsoft.com/dotnet/runtime-deps:10.0-noble-chiseled`. Check: the image builds in the workflow; if the tag name differs, use the documented AOT SDK tag for .NET 10.

## Tasks

1. **Dockerfiles** — one per service under `deploy/docker/`: `host.Dockerfile`, `sidecar.Dockerfile`, `connector-zalo.Dockerfile`, `connector-messenger.Dockerfile`. Multi-stage: restore with only the needed `.csproj`/props first (layer cache), `dotnet publish <proj> -c Release -r linux-x64 -p:PublishAot=true -o /out`, final stage `runtime-deps:10.0-noble-chiseled`, non-root (`USER $APP_UID`), `ENTRYPOINT ["/app/<AssemblyName>"]`, OCI labels (`org.opencontainers.image.source`, `.version`, `.revision`). Root `.dockerignore` excludes `**/bin`, `**/obj`, `tests/`, `app/`, `ui/`, `.git`, `docs/`.
2. **Packages workflow** `.github/workflows/packages.yml`:
   - Triggers: `release: types: [published]` and `workflow_dispatch` with inputs `version` (required, no `v`), `services` (default `all`; comma list of `host,sidecar,connector-zalo,connector-messenger`). **No `push`/`pull_request` triggers.**
   - Matrix over services (one job per image, `fail-fast: false`); `docker/setup-buildx-action`, `docker/login-action` to `ghcr.io` with `GITHUB_TOKEN` (`permissions: packages: write, contents: read`), `docker/build-push-action` with `cache-from/to: type=gha,scope=<service>`.
   - Image names `ghcr.io/${{ github.repository_owner }}/nx-<service>` (lowercase owner). Tags: `<version>`, `sha-<12-char sha>`; also `latest` only for `release` events that are not prereleases.
   - The matrix is driven by a single list at the top of the file so adding `fcm` later is a one-line change; add a commented `fcm` entry.
   - On `release` events only: after all images succeed, call `deploy.yml` (`uses: ./.github/workflows/deploy.yml`, `with: target: staging, version: <version>`, `secrets: inherit`).
3. **Deploy workflow** `.github/workflows/deploy.yml`:
   - Triggers: `workflow_dispatch` (inputs `target`: `staging|production` choice, `version`) and `workflow_call` (same inputs). `environment: ${{ inputs.target }}`; `concurrency: deploy-${{ inputs.target }}` (no cancel).
   - Steps: install a pinned `cloudflared` release; write `secrets.DEPLOY_SSH_PRIVATE_KEY` to a 0600 file; SSH config with `ProxyCommand cloudflared access ssh --hostname %h --id $CF_ACCESS_CLIENT_ID --secret $CF_ACCESS_CLIENT_SECRET`; `scp` `deploy/docker-compose.yml` to `${{ vars.DEPLOY_PATH }}`; upsert every key of `deploy/.env.example` into the remote `.env` from the matching `secrets.*`/`vars.*` (printf + strip newlines, never `echo` secrets, never `set -x`); set `NX_IMAGE_TAG=<version>`; run `docker login ghcr.io` with a token (`GITHUB_TOKEN` is not usable on the host — use `secrets.GHCR_PULL_TOKEN`, a fine-grained PAT with `read:packages`), `docker compose pull`, `docker compose up -d --remove-orphans`.
   - Health gate: wait up to 120 s for every service to be `running` and not restarting, and for `GET http://sidecar:8080/healthz` to return 200 (probe from a throwaway `curlimages/curl` container on the compose network). On failure, redeploy the previous `NX_IMAGE_TAG` (read from `.env.previous`) and fail the job.
   - Production protection is configured on the GitHub Environment (required reviewers) — document it; the workflow must not bypass it.
4. **Compose** `deploy/docker-compose.yml` (production/staging stack; the root dev compose is unchanged): services `postgres` (17-alpine, volume, healthcheck), `host` (`ghcr.io/<owner>/nx-host:${NX_IMAGE_TAG:?}`), `sidecar`, `connector-zalo` and `connector-messenger` under `profiles: ["omnichannel"]` (they are skeletons until their prompts land), `cloudflared` (`cloudflare/cloudflared:${CLOUDFLARED_VERSION:-<pinned>}`, `tunnel --no-autoupdate run`, `TUNNEL_TOKEN`). No service publishes `ports:` except none — all public traffic enters via the tunnel. Each service gets only the env vars it needs (`environment:` lists, not `env_file` for everything). Satellites: `read_only: true`, `cap_drop: [ALL]`, `security_opt: [no-new-privileges:true]`, `mem_limit`. Postgres connection string is assembled from `POSTGRES_PASSWORD`. Add a commented `fcm` service block reserved for `Nx.FCM`.
5. **Env template** `deploy/.env.example`: every key used by the compose file, grouped and commented, with **no real values**.
6. **Docs** (Vietnamese prose, English identifiers) under `docs/deploy/`:
   - `README.md` — overview: packages, when they build, how staging/production deploy, rollback.
   - `secrets-and-variables.md` — one table per scope (Repository, Environment `staging`, Environment `production`) with columns *Name · Secret or Variable · Required now / Reserved (feature) · Used by (workflow/service) · How to obtain/generate · Example format*. Rule stated at top: **Secret** = anything that grants access or decrypts data; **Variable** = non-sensitive config (hostnames, ids, bucket names, flags). Must include at least:
     - Secrets (per environment): `DEPLOY_SSH_PRIVATE_KEY`, `CF_ACCESS_CLIENT_ID`, `CF_ACCESS_CLIENT_SECRET`, `CLOUDFLARE_TUNNEL_TOKEN`, `GHCR_PULL_TOKEN`, `POSTGRES_PASSWORD`, `NX_STORAGE_TICKET_SECRET`, `NX_S3_ACCESS_KEY`, `NX_S3_SECRET_KEY`, `NX_BOOTSTRAP_OWNER_PASSWORD`; reserved: `NX_OMNI_SECRET_KEY` (Zalo session-material encryption key, 32 random bytes base64), `FACEBOOK_APP_SECRET`, `FACEBOOK_VERIFY_TOKEN`, `FCM_SERVICE_ACCOUNT_JSON_B64` (Google service-account JSON, base64 one line), `APNS_AUTH_KEY_P8_B64`, `WNS_CLIENT_SECRET`.
     - Variables (per environment): `DEPLOY_SSH_HOST` (the Cloudflare Access SSH hostname), `DEPLOY_SSH_USER`, `DEPLOY_PATH`, `NX_SIDECAR_PUBLIC_URL`, `NX_S3_ENDPOINT`, `NX_S3_PUBLIC_ENDPOINT`, `NX_S3_BUCKET`, `NX_S3_REGION`, `NX_S3_FORCE_PATH_STYLE`, `NX_BOOTSTRAP_ORG_SLUG`, `NX_BOOTSTRAP_ORG_NAME`, `NX_BOOTSTRAP_OWNER_EMAIL`, `NX_BOOTSTRAP_OWNER_NAME`, `CLOUDFLARED_VERSION`; reserved: `FCM_PROJECT_ID`, `APNS_KEY_ID`, `APNS_TEAM_ID`, `APNS_BUNDLE_ID`, `APNS_USE_SANDBOX`, `WNS_CLIENT_ID`.
     - Repository level: `GH_PACKAGES_TOKEN` (optional, existing CI).
   - `cloudflare-tunnel.md` — step by step: create one tunnel per environment, public hostnames (`ws.<domain>` → `http://host:<NX_WS_PORT>` with WebSockets on, `files.<domain>` → `http://sidecar:8080`), an SSH hostname (`ssh-<env>.<domain>` → `ssh://localhost:22`) protected by an Access application whose policy allows only the service token, creating the service token (→ `CF_ACCESS_CLIENT_ID/SECRET`), server bootstrap (`/opt/nx`, Docker, deploy user, authorized key), and how to verify.
   - `packages.md` — how to cut a release (publish the drafted release → images built → staging deployed), how to build by hand (`workflow_dispatch`), image names/tags, how to roll back production (`deploy.yml` with an older version).
   - `push-providers.md` — placeholder guide for the reserved FCM (Android/iOS via Google FCM HTTP v1), APNs (macOS) and WNS (Windows) values: where each comes from in Firebase/Apple/Microsoft consoles and how to base64 them.
7. **Bootstrap script** `scripts/gh-bootstrap-environments.sh` (bash, `set -euo pipefail`, requires `gh`): creates environments `staging` and `production` (`gh api -X PUT repos/{owner}/{repo}/environments/<env>`), then for each name in the docs table prompts with `read -rs` (secrets) / `read -r` (variables), skips empty input, and sets values with `gh secret set --env` / `gh variable set --env`. Supports `--env staging|production|both` and `--only-required`. Never prints secret values. Document usage in `docs/deploy/README.md`.

## Constraints

- `AGENTS.md`: satellites stay isolated processes; Sidecar remains the only HTTP surface (tunnel ingress only to `host` WebSocket and `sidecar`); Native AOT images; no Redis.
- `review-gates` Gate 2 (AOT publish) and Gate 5 (privacy): no secrets in images, logs, workflow output, or the repo; `.env.example` holds placeholders only.
- GitHub Actions hygiene: pin third-party actions to a major version at least (`actions/checkout@v7` style as in `ci.yml`), least-privilege `permissions:` per job, no `pull_request_target`.
- Plausible wrong fix: adding image builds to `ci.yml` on every push — the owner explicitly rejected it (slow/costly). Another: exposing `ports:` and pointing the tunnel at `localhost` — the tunnel container reaches services by compose service name.
- Do not change application code, `ci.yml`, or the root dev `docker-compose.yml`. Do not set any real secret value or create environments from this session (the owner runs the script).
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue, not an ad-hoc change.

## Definition of done

- [ ] `packages.yml` has only `release` (published) and `workflow_dispatch` triggers and builds 4 images named `ghcr.io/<owner>/nx-{host,sidecar,connector-zalo,connector-messenger}` tagged `<version>` and `sha-<12>`.
- [ ] `docker build -f deploy/docker/<svc>.Dockerfile .` succeeds locally for `host` and `sidecar` (record the commands and results in the PR; if Docker is unavailable in the executor, say so and rely on a `workflow_dispatch` run note).
- [ ] `deploy.yml` uses `environment: ${{ inputs.target }}`, SSH via `cloudflared access ssh` with `CF_ACCESS_CLIENT_ID/SECRET`, and has a health gate with automatic rollback to the previous tag.
- [ ] `deploy/docker-compose.yml` publishes no host ports, starts `cloudflared` with `TUNNEL_TOKEN`, and passes `docker compose -f deploy/docker-compose.yml --env-file deploy/.env.example config` (with `NX_IMAGE_TAG=test`).
- [ ] Every `${{ secrets.X }}` / `${{ vars.X }}` referenced in `packages.yml`/`deploy.yml` and every key in `deploy/.env.example` appears in `docs/deploy/secrets-and-variables.md` with its Secret/Variable classification, and vice versa (add a small check: `scripts/gh-bootstrap-environments.sh --list` prints the names; the PR shows the diff is empty).
- [ ] `actionlint` (or `docker run rhysd/actionlint`) reports no errors on both new workflows; `bash -n scripts/gh-bootstrap-environments.sh` and `shellcheck` pass.

## Verification

```bash
# No dotnet build needed for this prompt beyond the existing CI; run sequentially:
docker run --rm -v "$PWD:/repo" -w /repo rhysd/actionlint:latest .github/workflows/packages.yml .github/workflows/deploy.yml
bash -n scripts/gh-bootstrap-environments.sh && shellcheck scripts/gh-bootstrap-environments.sh
NX_IMAGE_TAG=test docker compose -f deploy/docker-compose.yml --env-file deploy/.env.example config > /dev/null
docker build -f deploy/docker/host.Dockerfile -t nx-host:test .
docker build -f deploy/docker/sidecar.Dockerfile -t nx-sidecar:test .
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
```

## Out of scope

- The `Nx.FCM` project and its image (its prompt adds the Dockerfile and flips the reserved matrix/compose entries).
- Client app packaging (MSIX/DMG/APK/IPA) and app-store signing.
- Database backups/DR, monitoring, multi-arch (`arm64`) images.
- Implementing the Zalo/Messenger connectors (they ship as images that the `omnichannel` compose profile keeps off until ready).
