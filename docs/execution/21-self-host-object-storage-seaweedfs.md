# 21 — Replace MinIO with SeaweedFS for dev and self-host object storage

> **Type:** chore
> **Scope:** `deploy` + dev compose + docs/skills (no application code)
> **Depends on:** 11
> **Declared paths:**
> - `docker-compose.yml`
> - `deploy/docker-compose.yml`
> - `deploy/.env.example`
> - `deploy/seaweedfs/**`
> - `deploy/remote-deploy.sh`
> - `docs/deploy/**`
> - `Directory.Packages.props`
> - `tests/server/Nx.Host.Tests/Nx.Host.Tests.csproj`
> - `AGENTS.md`
> - `ARCHITECTURE.md`
> - `SECURITY.md`
> - `.agents/skills/testing/SKILL.md`
> - `.agents/skills/identity-and-deployment/SKILL.md`
> - `.agents/skills/identity-and-deployment/reference/deployment-topologies.md`
> - `.agents/skills/csharp-aot/reference/build-and-packages.md`
> - `docs/execution/21-self-host-object-storage-seaweedfs.md`

## Context

MinIO no longer publishes community container images. `minio/minio` is gone from Docker Hub and quay.io requires authentication — issue #26, found when prompt 11's integration test could not pull an image. Prompt 11 moved that test to the official SeaweedFS image `chrislusf/seaweedfs:4.58` (S3 gateway with signature verification).

The repository still points developers and self-host operators at MinIO:

- the root `docker-compose.yml` (dev) uses `minio/minio:latest` and `minio/mc:latest`, which no longer pull;
- the production `deploy/docker-compose.yml` has no object storage service at all, so it assumes an external S3/R2 — fine for SaaS, but a single-node self-host has nothing to point `NX_S3_ENDPOINT` at;
- skills, `AGENTS.md`, `ARCHITECTURE.md`, `SECURITY.md` and docs say "MinIO".

This prompt switches dev and self-host to SeaweedFS, keeps R2 for SaaS unchanged, and updates the docs.

## Findings

- Verified: dev compose MinIO services at `docker-compose.yml:18-43` (bucket `nx-objects`, anonymous access `none`).
- Verified: `deploy/docker-compose.yml`:
  - services `postgres`, `host`, `sidecar` (env `NX_S3_ENDPOINT, NX_S3_PUBLIC_ENDPOINT, NX_S3_BUCKET, NX_S3_REGION, NX_S3_ACCESS_KEY, NX_S3_SECRET_KEY, NX_S3_FORCE_PATH_STYLE` at lines 54-60), `connector-zalo`, `connector-messenger`, `fcm`, `cloudflared` (lines 110-118);
  - no ports published; volume `nx_postgres_data` only.
- Verified: public hostnames are routed by the Cloudflare tunnel ingress documented in `docs/deploy/cloudflare-tunnel.md` §2; secrets vs variables are documented in `docs/deploy/secrets-and-variables.md` (MinIO mentioned at lines 56, 108).
- Verified: no test references `Testcontainers.Minio` after prompt 11 (`git grep -n Minio -- 'tests/*.cs'` is empty on master), but `Directory.Packages.props:57` and `tests/server/Nx.Host.Tests/Nx.Host.Tests.csproj:19` still list it.
- Verified: prompt 11's test runs SeaweedFS with `server -s3` and an S3 identities JSON — read the merged test in `tests/satellites/Nx.Sidecar.Tests/` for the exact command and config shape, and reuse them.
- Suspected: whether `weed s3` can take credentials from environment variables instead of a config file. Check the SeaweedFS 4.58 docs/wiki. If env-based identities are not supported, generate `s3.json` at container start from env vars with a tiny `sh` entrypoint: `printf` into `/tmp`, no secrets baked into the image or committed.
- Suspected: presigned URLs signed for the public hostname must reach SeaweedFS with the same `Host` header. Cloudflare tunnel forwards the original Host by default. Verify, and document `httpHostHeader` must **not** be overridden for the files hostname.

## Tasks

1. **Dev compose** (`docker-compose.yml`):
   - Replace `minio` / `minio-init` with `seaweedfs` (`chrislusf/seaweedfs:4.58`, pinned; command `server -dir=/data -s3 -s3.port=8333 -s3.config=/etc/seaweedfs/s3.json`, volume `nx_seaweedfs_data`, port `8333:8333`), with a dev-only identities file `deploy/seaweedfs/s3.dev.json` (access key `nxadmin`, a clearly dev-only secret).
   - Add `seaweedfs-init`, which creates bucket `nx-objects` via `weed shell` (`s3.bucket.create -name nx-objects`), idempotently.
   - Remove the `nx_minio_data` volume.
2. **Self-host production** (`deploy/docker-compose.yml`):
   - Add an `object-storage` service (SeaweedFS, pinned, `read_only` where possible, `cap_drop: [ALL]`, `mem_limit`, data volume `nx_seaweedfs_data`, **no published ports**) under compose profile `self-host-storage`, so SaaS deployments using R2 are unchanged.
   - Credentials come from `NX_S3_ACCESS_KEY` / `NX_S3_SECRET_KEY` (env or generated config per Findings). Add a one-shot bucket-create step (profile-scoped).
   - The sidecar keeps reading `NX_S3_*`. For self-host, `NX_S3_ENDPOINT=http://object-storage:8333` and `NX_S3_PUBLIC_ENDPOINT=https://files-<env>.<domain>`.
   - `deploy/remote-deploy.sh`: pass `--profile self-host-storage` when `NX_SELF_HOST_STORAGE=true`, only if the script builds the compose command. Keep its rollback behaviour intact.
3. **Docs:**
   - `docs/deploy/README.md`: self-host storage section.
   - `docs/deploy/cloudflare-tunnel.md`: new ingress `files-<env>.<domain>` → `http://object-storage:8333`, no Host header override, and Cloudflare Access must **not** protect this hostname, because presigned URLs are the auth.
   - `docs/deploy/secrets-and-variables.md`: `NX_SELF_HOST_STORAGE` (variable) and the S3 rows' MinIO wording → SeaweedFS.
   - `deploy/.env.example`: the new keys with placeholder values only.
4. **Cleanup:** remove `Testcontainers.Minio` from `Directory.Packages.props` and `tests/server/Nx.Host.Tests/Nx.Host.Tests.csproj` (unused). If prompt 11 added `Testcontainers` (generic), keep it.
5. **Wording:** replace MinIO with SeaweedFS (S3-compatible) as the self-host / dev / test backend in:
   - `AGENTS.md` (Data & storage bullet; skills table row for `testing`);
   - `ARCHITECTURE.md` diagram label;
   - `SECURITY.md`;
   - `.agents/skills/testing/SKILL.md` (object storage row + the "MinIO" bullet: one SeaweedFS container per assembly, unique bucket per test, assert private);
   - `identity-and-deployment` SKILL + `reference/deployment-topologies.md` (volumes, routes, backups/lifecycle notes);
   - `csharp-aot/reference/build-and-packages.md` (test packages list).
   - Keep the meaning: private buckets, short-lived presigned URLs.

## Constraints

- `AGENTS.md`:
  - the Sidecar stays the only HTTP surface for the app;
  - object storage is never exposed except through presigned URLs on its own hostname;
  - private buckets;
  - no secrets in git (dev-only credentials in `s3.dev.json` must be obviously dev-only and never used by `deploy/`).
- Production compose security posture stays: no published ports, `read_only`, `cap_drop`, `no-new-privileges`.
- Plausible wrong fixes:
  - pinning an unofficial MinIO rebuild;
  - `:latest` tags (pin versions);
  - enabling anonymous read on the bucket;
  - putting Cloudflare Access in front of the files hostname, which breaks presigned downloads in the app.
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue.

## Definition of done

- [ ] `docker compose -f docker-compose.yml config` and `docker compose -f deploy/docker-compose.yml --profile self-host-storage config` (with a filled `.env` from `.env.example`) both succeed. If Docker is unavailable in the session, state it in the PR; the CI `config` check, if any, must pass.
- [ ] No remaining `minio` reference outside `docs/execution/` (`git grep -n -i minio -- ':!docs/execution'` returns nothing).
- [ ] `Testcontainers.Minio` removed; all test projects still build.
- [ ] Docs describe the files hostname, profile, and variables.
- [ ] All `Verification` commands exit `0` with `0 Warning(s), 0 Error(s)`.

## Verification

```pwsh
# Run sequentially — never run dotnet build/test in parallel, and target .csproj directly:
dotnet build tests/server/Nx.Host.Tests/Nx.Host.Tests.csproj -c Release
dotnet test tests/satellites/Nx.Sidecar.Tests/Nx.Sidecar.Tests.csproj -c Release --verbosity minimal
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
# Expected to print nothing (git grep exits 1 when there is no match):
# git grep -n -i minio -- ':!docs/execution'
```

## Out of scope

- Migrating existing MinIO data for operators who already run it (document "copy with any S3 sync tool" in one line).
- SaaS R2 configuration, lifecycle/retention policies, backups of object data beyond a docs note.
