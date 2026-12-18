# 42 — Move the dev compose stack into `deploy/` and tidy the repository root

> **Type:** chore
> **Scope:** `shared: repository layout / deploy files / docs`
> **Depends on:** none (parallel-safe with any prompt that does not touch the shared files below). `AGENTS.md`, `.github/workflows/ci.yml` and `tests/architecture/**` are edited by other prompts: the executor must `git fetch origin master && git merge origin/master` before the final push and resolve conflicts by keeping both sides.
> **Declared paths:**
> - `docker-compose.yml` (deletion only, via `git mv` to the new path)
> - `deploy/docker-compose.dev.yml` (new, the moved file)
> - `deploy/README.md` (new, only if Task 4 chooses it; otherwise `docs/deploy/README.md`)
> - `docs/deploy/README.md`
> - `README.md`
> - `ARCHITECTURE.md`
> - `AGENTS.md`
> - `.agents/skills/omnichannel/SKILL.md`
> - `.agents/skills/testing/SKILL.md`
> - `.agents/skills/identity-and-deployment/reference/deployment-topologies.md`
> - `tests/architecture/Nx.Architecture.Tests/DeploymentLayoutTests.cs` (new file; do not edit `LayerDependencyTests.cs` or `RepositoryLayout.cs`)
> - `docs/execution/42-move-dev-compose-into-deploy-and-tidy-root.md`
>
> `.github/workflows/ci.yml` is **not** declared: the guard is a test (Task 6), not a CI step. Nothing under `server/`, `satellites/`, `client/`, `app/`, `ui/`, `wasm/`, `contracts/` may change.

## Context

The owner complained (Vietnamese): "docker-compose.yml sao file này để root vậy phải để folder deploy chứ" — the root `docker-compose.yml` must live under `deploy/`. That root file is the **development dependencies stack** (PostgreSQL 17 with a throwaway password, SeaweedFS S3, a bucket-init job), while `deploy/docker-compose.yml` is the **production/staging stack** shipped by `deploy.yml`. Two compose files with the same name in two folders is confusing and a developer can start the wrong one. This prompt moves the dev stack next to the prod one under an unambiguous name, keeps the dev Docker volumes (so local data survives), updates every reference, reviews the rest of the root for other misplaced files, fixes stale layout sentences in the docs, and adds an architecture test so a compose file can never reappear at the root. No service, image, port, credential or env name changes.

## Findings

All facts from `origin/master` (re-run the greps at the start; use the real list if it differs).

**The two compose files**

- Verified: root `docker-compose.yml` has **no** top-level `name:`; services `postgres` (`postgres:17-alpine`, `POSTGRES_PASSWORD: nx_dev_password`, ports `5432:5432`, volume `nx_postgres_data`) `docker-compose.yml:1-16`, `seaweedfs` (`chrislusf/seaweedfs:4.58`, port `8333:8333`, volume `nx_seaweedfs_data`, bind mount `./deploy/seaweedfs/s3.dev.json:/etc/seaweedfs/s3.json:ro`) `:18-25`, `seaweedfs-init` (creates bucket `nx-objects`) `:27-37`, and `volumes: nx_postgres_data, nx_seaweedfs_data` `:40-41`. Last changed by `c805a45 chore(deploy): replace MinIO with SeaweedFS [exec/21] (#33)`.
- Verified: `deploy/docker-compose.yml` is the production stack: header comment `:1-2`, `name: nx` `:3`, `POSTGRES_PASSWORD: ${POSTGRES_PASSWORD?}`, no published ports, volumes `nx_postgres_data` / `nx_seaweedfs_data` `:171-173`, bind mount `./seaweedfs/entrypoint.sh:/entrypoint.sh:ro` `:46`.
- Verified: production is referenced by exact path, so it is **not** renamed: `.github/workflows/deploy.yml:134` (`scp deploy/docker-compose.yml deploy/remote-deploy.sh "nx-deploy:${DEPLOY_PATH}/"`), `deploy/remote-deploy.sh:39` (`docker compose -f docker-compose.yml --env-file .env ...`), `docs/deploy/packages.md:23`, `docs/deploy/admin-portal.md:28`. After scp the file is `docker-compose.yml` on the server, so renaming it in the repo would also break the remote script.
- Verified: `deploy/` already holds `.env.example`, `docker/{host,sidecar,connector-zalo,connector-messenger,fcm}.Dockerfile`, `remote-deploy.sh`, `seaweedfs/{entrypoint.sh,s3.dev.json}`. `s3.dev.json` is used **only** by the dev stack (`git grep -n "s3.dev.json" origin/master` returns only `docker-compose.yml:25`, plus prompt 21's text).

**Every reference to the root compose file or to running compose from the root (exhaustive on `origin/master`)**

- `docker-compose.yml:25` — the bind mount `./deploy/seaweedfs/s3.dev.json` (path must become `./seaweedfs/s3.dev.json` after the move).
- `docs/execution/21-self-host-object-storage-seaweedfs.md:7,30,38,50,91` and `docs/execution/8-packages-cicd-cloudflare-deploy.md:26,44,63` — historical execution prompts that name the root file. **Do not edit executed prompts** (they are the record of what was asked); this is the only place old paths remain, and the new test must not scan `docs/execution/`.
- **No other file** tells developers to run compose from the root: `git grep -n -i -E "docker[- ]compose" origin/master -- README.md CONTRIBUTING.md ARCHITECTURE.md SECURITY.md scripts wasm tests .github/workflows/ci.yml .github/workflows/packages.yml` returns nothing for them. Specifically: `README.md` "Build & Test" (`README.md:24-34`) has no database or compose step; `CONTRIBUTING.md` has no compose mention; `scripts/gh-bootstrap-environments.sh` only manages GitHub secrets; `wasm/Nx.Web/e2e/smoke.mjs:4,92-106` starts its own throwaway local PostgreSQL (`initdb`/`pg_ctl`, or `NX_SMOKE_PG_PORT`), not compose; integration tests start their own Testcontainers (`tests/satellites/Nx.Sidecar.Tests/AwsS3ObjectUrlPresignerS3CompatTests.cs:30-34`, `tests/satellites/Nx.Connector.Zalo.Tests/S3MediaBlobStoreIntegrationTests.cs:31-35`, mapping port 8333 dynamically with an inline S3 json) and never use the dev stack; `.agents/skills/testing/SKILL.md:38-39,53-56` describes Testcontainers, not compose.
- Verified: nothing in the tree expects the dev ports: the only `5432` hits are the prod connection strings inside the compose network (`deploy/docker-compose.yml:80,114,136,150`), and `8333` only in `deploy/docker-compose.yml:30`, `deploy/.env.example:40`, `deploy/seaweedfs/entrypoint.sh:10`, `docs/deploy/README.md:22`, `docs/deploy/cloudflare-tunnel.md:15`. There are no `launchSettings.json` / `.env` files with `localhost:5432` or `localhost:8333`. The dev password `nx_dev_password` appears only in `docker-compose.yml:6`.
- Verified, so no developer-facing "how to start the dev dependencies" text exists anywhere today. This prompt adds one (Task 4) with the new command; it is a **new** reference, not an update of an old one.
- Verified, Docker build contexts are unaffected: `.github/workflows/packages.yml:116-117` builds with `context: .` and `file: deploy/docker/${{ matrix.service }}.Dockerfile`; `deploy/docker/host.Dockerfile:2` says "Build context = repository root" and `COPY`s only `Directory.*.props`, `nuget.config`, `contracts/`, `server/`, `satellites/`. `.dockerignore` (root) excludes `deploy/`, `docs/`, `tests/`, `*.md` (except README), so the compose files are never in an image context. Moving the dev compose file changes none of this.
- Verified, `AGENTS.md` and `.agents/skills/identity-and-deployment/reference/deployment-topologies.md:55-61,124` say "self-host docker compose" generically (volume names there, `pgdata`, are stale vs the real `nx_postgres_data`; fix that one token, see Task 5).

**Compose project name and named volumes (how the old effective name was determined)**

- Verified from Docker Compose behaviour (documented rule: project name = `-p`/`COMPOSE_PROJECT_NAME`, else top-level `name:`, else the **basename of the directory containing the first `-f` file** (or the current directory when no `-f`), lowercased and stripped of characters other than `[a-z0-9_-]`). Named volumes are created as `<project>_<volume-key>` unless the volume sets an explicit `name:`.
- Verified: the root file has no `name:`, so the old project name was the **repo folder name**. The repository is `ppn-systems/nx`, so a default clone directory is `nx` and the old project was `nx`, giving the real Docker volumes `nx_nx_postgres_data` and `nx_nx_seaweedfs_data`. Containers were `nx-postgres-1`, `nx-seaweedfs-1`, `nx-seaweedfs-init-1`.
- Verified: if the file simply moved to `deploy/` with no `name:`, the default project would become `deploy` → volumes `deploy_nx_postgres_data` (fresh, empty), silently orphaning local DBs. Setting top-level `name: nx` in the moved file gives project `nx` regardless of folder, i.e. **identical** `nx_nx_postgres_data` / `nx_nx_seaweedfs_data` for everyone whose clone folder was `nx`.
- Suspected: developers whose clone folder is not `nx` (e.g. `Nx`, `nx-main`, `work`) had a different old project name; for them the volumes become fresh. Check on a machine: `docker volume ls --format '{{.Name}}' | grep -E 'nx_(postgres|seaweedfs)_data'` shows the true old names. Dev data is disposable (migrations auto-apply; the bucket is recreated by `seaweedfs-init`), so this is acceptable, but the migration note in Task 4 must say it in one line.
- Rejected alternatives (state in the PR): giving each volume an explicit `name:` (changes the name for **everyone**, e.g. to `nx_postgres_data`, so nobody keeps data); `name: nx-dev` (clean separation from prod, but changes the volume names for everyone). Collision with production is not a concern: the prod stack runs on the server, not on developer laptops, and prod also uses `name: nx` (`deploy/docker-compose.yml:3`).

**Root tidy review** (every top-level entry on `origin/master`: `.agents .dockerignore .editorconfig .github .gitignore AGENTS.md ARCHITECTURE.md CONTRIBUTING.md Directory.Build.props Directory.Packages.props LICENSE Nx.sln README.md SECURITY.md app client contracts deploy docker-compose.yml docs nuget.config satellites scripts server tests ui wasm`)

| Entry | Decision | Reason |
|:--|:--|:--|
| `docker-compose.yml` | **move** → `deploy/docker-compose.dev.yml` | Deploy artifact; the owner's complaint. |
| `Nx.sln` | keep | MSBuild/IDE entry point at root (`AGENTS.md` Repository Layout). |
| `Directory.Build.props`, `Directory.Packages.props`, `nuget.config`, `.editorconfig` | keep | MSBuild/NuGet/EditorConfig resolve these by walking up from the project; `deploy/docker/*.Dockerfile` also `COPY` the first three from the context root (`deploy/docker/host.Dockerfile:5`). |
| `.dockerignore` | keep | Docker only honours it at the build-context root, and the context is `.` (`packages.yml:116`). |
| `.gitignore`, `.github/`, `.agents/` | keep | Tooling must find them at the root. |
| `README.md`, `ARCHITECTURE.md`, `CONTRIBUTING.md`, `SECURITY.md`, `LICENSE` | keep | Conventional root documents (GitHub surfaces them). |
| `scripts/gh-bootstrap-environments.sh` | keep | It creates GitHub Environments and secrets (repo administration, `scripts/gh-bootstrap-environments.sh:1-7`), not something executed on the deployment server; `deploy/remote-deploy.sh` is the one that runs on the server and is already in `deploy/`. Moving it would churn `docs/deploy/*` links for no gain. |
| `deploy/`, `docs/`, `tests/`, and the layer folders `contracts server satellites client ui app wasm` | keep | Match `AGENTS.md` Repository Layout. |

- Verified: `AGENTS.md:7,21,22,36` already say `client/Nx.Socket` and list `Nx.UI.{Core,Storage,Showcase,ViewModels,Components}`, `Nx.{Sidecar,Connector.Zalo,Connector.Messenger,FCM}` and `wasm/` (`AGENTS.md:30-39`), so that part was fixed earlier; the Repository Layout list there is simply **missing `deploy/`, `docs/` and `scripts/`**. `README.md:15-22` is the stale one: `app/` is described as `Nx.{Socket,Shell,Desktop,Android,iOS}` (Socket is in `client/`), `ui/` lacks `Storage`/`Showcase`, `satellites/` lacks `Nx.FCM`, and `client/` and `wasm/` rows are absent.
- Verified: `.agents/skills/omnichannel/SKILL.md:17` says `satellites/Nx.Sidecar` serves "inbound Facebook webhooks, S3 presign, `/.well-known/nx-chat` discovery", contradicting `AGENTS.md:9-13` (Sidecar is only FB webhooks, file presign, `/healthz`; "server discovery uses direct Nalix WebSocket TOFU (`ServerProbeClient`)", no other HTTP endpoints). The same `.well-known` claim also appears in `ARCHITECTURE.md:23`, `.agents/skills/nalix-core/SKILL.md:17`, `.agents/skills/nalix-core/reference/{hosting-and-transports.md:14,client-lifecycle.md:114,protocol-version.md:62}`, `.agents/skills/csharp-aot/reference/build-and-packages.md:12`, `.agents/skills/identity-and-deployment/SKILL.md:72` and `reference/deployment-topologies.md:8,75,82`, `.agents/skills/avalonia-client/reference/choose-server-and-multi-server.md:40`. This prompt fixes only `omnichannel/SKILL.md:17` and `ARCHITECTURE.md:23` (owner-asked line plus the architecture doc); the rest is a separate, larger skill rewrite and must be reported as a follow-up, not edited here.
- Suspected (report, do not fix): `README.md:10` still mentions "Tenant Registry activation verification", which contradicts the standalone-auth decision in `AGENTS.md:19`. Confirm with `git grep -n "Tenant Registry" origin/master -- README.md ARCHITECTURE.md`; leave it and list it in the PR as a follow-up.

**Guard choice**

- Verified: `tests/architecture/Nx.Architecture.Tests` already does file-system assertions: `RepositoryLayout.Root` finds the repo root (`RepositoryLayout.cs:60-71`, via `AGENTS.md` + `contracts/`), `RepositoryLayout.Relative` (`:49-50`), and tests like `LayerDependencyTests.cs:555-623` enumerate files under `RepositoryLayout.Root` skipping `/bin/` and `/obj/`. The project references only `xunit` (no YAML parser), and the csproj uses SDK globbing, so a new `.cs` file is picked up with no csproj edit. **Chosen: an architecture test** (runs on both OS legs of `ci.yml`, needs no Docker, no extra CI step, no shared `ci.yml` edit). A `docker compose config -q` CI step is rejected: it needs Docker on both matrix legs (Windows runners cannot run Linux compose) and would touch the contended `ci.yml`.

## Tasks

1. **Move the file.** `git mv docker-compose.yml deploy/docker-compose.dev.yml`. Then edit only these things in the moved file (service definitions, images, ports, credentials, commands, `depends_on`, healthchecks unchanged):
   - Prepend, before `services:`, exactly this header (comments in English, same style as `deploy/docker-compose.yml:1-2`):
     ```yaml
     # Nx DEVELOPMENT dependencies only (PostgreSQL + SeaweedFS S3) — never use in production or staging.
     # Credentials here are throwaway local values. Production is deploy/docker-compose.yml.
     # Usage (from the repository root): docker compose -f deploy/docker-compose.dev.yml up -d
     name: nx
     ```
   - Change the bind mount `./deploy/seaweedfs/s3.dev.json:/etc/seaweedfs/s3.json:ro` to `./seaweedfs/s3.dev.json:/etc/seaweedfs/s3.json:ro` (compose resolves relative bind mounts against the directory of the compose file, so `./seaweedfs/s3.dev.json` is `deploy/seaweedfs/s3.dev.json`).
   - Do **not** add `name:` to the `volumes:` entries and do **not** change the volume keys (`nx_postgres_data`, `nx_seaweedfs_data`); see Findings for why.
2. **Do not rename `deploy/docker-compose.yml`.** It stays exactly as is (`deploy.yml:134`, `remote-deploy.sh:39`, `docs/deploy/packages.md:23`, `docs/deploy/admin-portal.md:28` depend on that name). Do not edit `deploy/remote-deploy.sh`, `.github/workflows/deploy.yml` or `packages.yml`.
3. **No wrapper script.** `scripts/` has only `gh-bootstrap-environments.sh` (no compose wrapper exists), so the documented command is the plain `docker compose -f deploy/docker-compose.dev.yml up -d`. Do not add a script.
4. **Document the dev stack (new references; English for `README.md`, Vietnamese prose for `docs/deploy/**` like the existing files).**
   - `README.md`: in "Build & Test" add a short subsection "Local dependencies (development only)" with: `docker compose -f deploy/docker-compose.dev.yml up -d` (PostgreSQL on `localhost:5432` user `nx` database `nx`, S3 on `localhost:8333`, bucket `nx-objects`), `docker compose -f deploy/docker-compose.dev.yml down` (add `-v` to wipe data), and the sentence "This file is for development only; production is `deploy/docker-compose.yml`." Do **not** print the password in README (it is in the compose file and is a throwaway value; README should say "dev credentials are in the compose file").
   - `README.md` Repository Layout table: make it match `AGENTS.md:31-40`: `satellites/` row adds `Nx.FCM`; `ui/` row `Nx.UI.{Core,Storage,Showcase,ViewModels,Components}`; add a `client/` row (`Nx.Socket`, Nalix client transport); `app/` row `Nx.{Shell,Desktop,Android,iOS}` (no Socket); add `wasm/` row (`Nx.Web`, `Nx.Web.ViewModels`, Blazor WebAssembly admin portal); add `deploy/` row (compose files, Dockerfiles, remote deploy script, SeaweedFS config) and `docs/`, `scripts/` rows.
   - `docs/deploy/README.md`: add a short section "Dev stack (chỉ để phát triển)" stating that `deploy/docker-compose.yml` is production/staging (do not run it locally) and `deploy/docker-compose.dev.yml` is development only, the command, and this one-line migration note: "Nếu trước đây bạn chạy `docker-compose.yml` ở thư mục gốc từ thư mục clone tên `nx`, dữ liệu dev được giữ nguyên (project name vẫn là `nx`); nếu thư mục clone có tên khác, volume mới sẽ rỗng — volume cũ xóa bằng `docker volume rm <tên_thư_mục>_nx_postgres_data <tên_thư_mục>_nx_seaweedfs_data`." Add before-pull advice: run `docker compose down` (without `-v`) with the old root file **before** merging this change, or just `docker compose -f deploy/docker-compose.dev.yml up -d` afterwards (same project name `nx`, containers are recreated in place).
5. **Fix stale layout/docs sentences (only these):**
   - `AGENTS.md` Repository Layout list (`AGENTS.md:31-40`): add lines `- \`deploy/\`: \`docker-compose.yml\` (production/staging stack), \`docker-compose.dev.yml\` (development dependencies only), \`docker/*.Dockerfile\`, \`remote-deploy.sh\`, \`.env.example\`, \`seaweedfs/\``, `- \`scripts/\`: repository administration scripts (GitHub Environments bootstrap)`, `- \`docs/\`: \`deploy/\`, \`execution/\`, \`assets/\``, and one sentence "No compose or other deployment file lives at the repository root; build/tooling files (`Nx.sln`, `Directory.*.props`, `nuget.config`, `.editorconfig`, `.dockerignore`) must stay at the root." Do not touch any other `AGENTS.md` line (other prompts edit it; keep the diff to these lines). Do not re-edit the already-correct `client/` / `wasm/` / `Storage` / `Showcase` / `FCM` statements.
   - `.agents/skills/omnichannel/SKILL.md:17`: replace "`satellites/Nx.Sidecar` (HTTP: inbound Facebook webhooks, S3 presign, `/.well-known/nx-chat` discovery)" with "`satellites/Nx.Sidecar` (HTTP only for inbound Facebook webhooks, file presign/S3 handoff and `GET /healthz`; server discovery is the Nalix WebSocket TOFU probe, not an HTTP document)". Nothing else on that line.
   - `ARCHITECTURE.md:23`: replace "and the server discovery document (`/.well-known/nx-chat`)" with "and `GET /healthz`; server discovery uses the Nalix WebSocket TOFU probe". 
   - `.agents/skills/identity-and-deployment/reference/deployment-topologies.md:61`: replace the stale volume token `pgdata` with `nx_postgres_data` (read the line first; if the line already differs, leave it and mention it in the PR). Add after `:55-56` heading text one sentence: "Dev dependencies are `deploy/docker-compose.dev.yml` and are never used for self-host." Do not touch the `.well-known` lines in this file (follow-up).
   - `.agents/skills/testing/SKILL.md`: after the Object storage row context (near `:56`) add one sentence: "Integration tests start their own Testcontainers; `deploy/docker-compose.dev.yml` is for manual local runs only and tests must not depend on it."
6. **Guard test.** Create `tests/architecture/Nx.Architecture.Tests/DeploymentLayoutTests.cs` (2-line PPN Systems Apache-2.0 header copied from `RepositoryLayout.cs:1-2`; `namespace Nx.Architecture.Tests;`, `public sealed partial class DeploymentLayoutTests`; explicit types, no `var`, `[GeneratedRegex]` for regexes, same style as `LayerDependencyTests`). Tests:
   - `RepositoryRoot_HasNoComposeFiles`: enumerate files directly in `RepositoryLayout.Root` (`SearchOption.TopDirectoryOnly`) whose name matches `^(docker-)?compose(\..+)?\.ya?ml$` or `^docker-compose.*\.ya?ml$` (case-insensitive); assert empty with message listing relative paths and "move deployment files to deploy/".
   - `DeployFolder_HasProductionAndDevComposeFiles`: assert `deploy/docker-compose.yml` and `deploy/docker-compose.dev.yml` exist (`File.Exists(Path.Combine(RepositoryLayout.Root, "deploy", ...))`).
   - `ComposeFiles_BindMountSources_ResolveToExistingFiles`: for each of the two files read all lines; for each line matching `^\s*-\s+(\.{1,2}/[^:\s]+):` (a relative bind mount) resolve `Path.GetFullPath(Path.Combine(deployDir, source))` and assert `File.Exists || Directory.Exists`; collect missing as `"<compose file> -> <source>"`; assert empty. This fails on the exact bug a naive move would cause (`./deploy/seaweedfs/s3.dev.json` resolving to `deploy/deploy/seaweedfs/...`). Also assert each file yields at least one relative bind mount (`deploy/docker-compose.yml` has `./seaweedfs/entrypoint.sh`, dev has `./seaweedfs/s3.dev.json`) so the regex cannot silently match nothing.
   - `ComposeFiles_DeclareProjectNameNx`: assert both files contain a line matching `^name:\s*nx\s*$` (guards the volume-name decision; failure message explains that changing it orphans developers' `nx_nx_*` volumes).
   - `DevComposeFile_IsMarkedDevelopmentOnly`: assert the first 5 lines of `deploy/docker-compose.dev.yml` contain `development` (case-insensitive) and `never use in production`... use `Contains("DEVELOPMENT", StringComparison.OrdinalIgnoreCase)` and `Contains("never", ...)`.
   - No YAML library is added; do not add package references or edit the csproj.
7. **Verification of the move itself.** In a clean checkout run both `git grep -n -E "docker-compose\.yml" -- . ':!docs/execution'` and confirm every remaining hit is `deploy/docker-compose.yml` (prod) or `deploy/docker-compose.dev.yml`; if Docker is available run `docker compose -f deploy/docker-compose.dev.yml config -q` (exit 0) and `docker compose -f deploy/docker-compose.dev.yml config --format json` and check `.name == "nx"` and the seaweedfs bind mount source ends with `deploy/seaweedfs/s3.dev.json`. If Docker is unavailable, say so in the PR (the architecture test is the evidence).

## Constraints

- No change to services, images, ports, credentials, env var names, healthchecks or commands in either compose file; the only edits to the moved file are the header, `name: nx`, and the one bind-mount path (`identity-and-deployment`, `review-gates`).
- Never put real secrets anywhere; the dev password already in the file is a throwaway and stays only in the compose file, not copied into docs (`do-not-do`).
- The plausible wrong fix: moving the file without `name: nx`. The default project name then becomes `deploy`, developers get empty `deploy_nx_*` volumes and orphaned old containers/volumes. A second wrong fix: renaming `deploy/docker-compose.yml` for symmetry, which breaks `deploy.yml:134` and `remote-deploy.sh:39`. A third: moving `.dockerignore`, `nuget.config` or `Directory.*.props` into `deploy/`, which breaks MSBuild/Docker context resolution.
- Production deploy flow is unchanged: do not edit `.github/workflows/*.yml`, `deploy/remote-deploy.sh`, `deploy/.env.example`, `deploy/docker/*`, `deploy/seaweedfs/*`, `deploy/docker-compose.yml`.
- Do not edit historical prompts under `docs/execution/` (other than this prompt's own file). The new test must not scan them.
- No C# outside the one new test file; test code follows `csharp-aot`/`testing` style (explicit types, no `var`, no reflection serializers) and runs on both `ubuntu-latest` and `windows-latest` (use `Path.Combine`, normalise with `RepositoryLayout.Relative`, no Docker, no shell).
- Do not fix the other `/.well-known/nx-chat` mentions or `README.md:10` Tenant Registry text here; list them in the PR as follow-ups.
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue, not an ad-hoc change.

## Definition of done

- [ ] `git ls-tree --name-only HEAD` on the branch shows no `docker-compose.yml` (or any `*compose*.y*ml`) at the repository root; `deploy/docker-compose.dev.yml` exists and `git log --follow` shows it as a rename of the root file.
- [ ] `deploy/docker-compose.dev.yml` lines 1-4 are the header with `name: nx`; the seaweedfs volume line is exactly `- ./seaweedfs/s3.dev.json:/etc/seaweedfs/s3.json:ro`; `git diff -M --stat` shows no other changed line in that file besides the header; `deploy/docker-compose.yml` is byte-identical to `origin/master`.
- [ ] (Docker available) `docker compose -f deploy/docker-compose.dev.yml config -q` exits `0` and `config --format json` reports project `name` `nx`, so volumes resolve to `nx_nx_postgres_data` and `nx_nx_seaweedfs_data` for a clone folder named `nx` (state the check result in the PR; if Docker is absent, state that).
- [ ] `git grep -n -E "docker-compose\.yml" -- . ':!docs/execution'` returns only `deploy/docker-compose.yml` (prod) and `deploy/docker-compose.dev.yml` (dev) references; `git grep -n "docker compose -f deploy/docker-compose.dev.yml"` shows the command in `README.md` and `docs/deploy/README.md`.
- [ ] `README.md` Repository Layout table has rows for `client/`, `wasm/`, `deploy/`, `docs/`, `scripts/` and no longer lists `Socket` under `app/`; `AGENTS.md` Repository Layout lists `deploy/`, `scripts/`, `docs/`.
- [ ] `.agents/skills/omnichannel/SKILL.md:17` and `ARCHITECTURE.md:23` no longer contain `/.well-known/nx-chat`.
- [ ] Tests `DeploymentLayoutTests.RepositoryRoot_HasNoComposeFiles`, `.DeployFolder_HasProductionAndDevComposeFiles`, `.ComposeFiles_BindMountSources_ResolveToExistingFiles`, `.ComposeFiles_DeclareProjectNameNx`, `.DevComposeFile_IsMarkedDevelopmentOnly` pass; temporarily changing the dev bind mount back to `./deploy/seaweedfs/s3.dev.json` makes `ComposeFiles_BindMountSources_ResolveToExistingFiles` fail (check once locally, then revert).
- [ ] All `Verification` commands exit `0` with `0 Warning(s), 0 Error(s)`.
- [ ] The PR description lists the follow-ups (other `.well-known` mentions, `README.md:10` Tenant Registry) and the one-line volume migration note.

## Verification

```pwsh
# Run sequentially — never run dotnet build/test in parallel, and target .csproj directly:
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
# Only if Docker is available:
docker compose -f deploy/docker-compose.dev.yml config -q
```

## Out of scope

- Renaming or editing `deploy/docker-compose.yml`, `deploy/remote-deploy.sh`, any workflow, `.env.example`, Dockerfiles or SeaweedFS config.
- Moving `scripts/gh-bootstrap-environments.sh`, `.dockerignore`, `nuget.config`, `Directory.*.props`, `.editorconfig`, `Nx.sln` or the community/health documents.
- Editing executed prompts in `docs/execution/`.
- The remaining `/.well-known/nx-chat` mentions in skills and `README.md:10` Tenant Registry text (follow-up prompt).
- Adding a compose wrapper script, a CI `docker compose config` step, or YAML-parsing packages.
- Any change under `server/`, `satellites/`, `client/`, `app/`, `ui/`, `wasm/`, `contracts/`.
