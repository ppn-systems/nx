# 251 — Fix the failing Packages image builds (missing Omnichannel contract in restore layers, `deploy/` excluded by `.dockerignore`) and lock them with a Docker build-context architecture test

> **Coordinator decisions (binding):**
> - URGENT: this blocks every image build. Keep the PR minimal; no production C# changes. Nx is in the dev phase, `WireProtocol.Version` stays `1`, no schema change (no migration).
> - Branch name: `fix/251-docker-build-context`. Never rebase: merge `origin/master` into the branch.
> - The executor has no Docker: run only the `.csproj` commands below. State in the PR body that the Docker build itself was not run locally and that `Packages` must be re-dispatched after merge.
> - Never skip or weaken a test. Never write the abbreviation "Org". No `Nx` prefix on new C# type names. No per-file line-count pins or caps (owner decision, prompt 215).
> - Do NOT add `push` / `pull_request` triggers or any Docker-build job to `.github/workflows/packages.yml` or `ci.yml`: `packages.yml:3-4` records an owner decision against PR-triggered image builds (slow and costly). The architecture test below is the PR-time guard.

> **Type:** fix
> **Scope:** `deploy/docker`, `.dockerignore`, `tests/architecture`
> **Depends on:** none
> **Declared paths:**
> - `.dockerignore`
> - `deploy/docker/host.Dockerfile`
> - `deploy/docker/sidecar.Dockerfile`
> - `deploy/docker/fcm.Dockerfile`
> - `deploy/docker/connector-zalo.Dockerfile`
> - `deploy/docker/connector-messenger.Dockerfile`
> - `tests/architecture/Nx.Architecture.Tests/DockerBuildContextStructureTests.cs`

## Context

The `Packages` workflow (`workflow_dispatch`, run 50572601025) fails for every image. Each .NET Dockerfile copies an explicit list of `.csproj` files, runs `dotnet restore`, then later copies sources and runs `dotnet publish --no-restore`. A project that is referenced but not copied before restore is skipped ("Skipping project ... because it was not found") and publish then fails with NETSDK1004 (assets file not found). `db-backup` fails differently: `.dockerignore` excludes `deploy/`, so `COPY deploy/backup/backup.sh deploy/backup/check-config.sh` finds nothing in the build context. Nothing in the repository currently checks that the Dockerfiles and `.dockerignore` agree with the project graph, which is how the omission shipped. Relevant skills: `identity-and-deployment`, `testing`, `review-gates`, `do-not-do`.

## Findings

- Verified: all five .NET Dockerfiles copy only `Nx.Contracts.{Chat,Common,Identity,Storage}` csproj files from `contracts/` before restore and never `contracts/Nx.Contracts.Omnichannel/Nx.Contracts.Omnichannel.csproj` — `deploy/docker/host.Dockerfile:9-12`, `deploy/docker/fcm.Dockerfile:9-12`, `deploy/docker/sidecar.Dockerfile:9-12`, `deploy/docker/connector-zalo.Dockerfile:9-12`, `deploy/docker/connector-messenger.Dockerfile:9-12`.
- Verified: the transitive `ProjectReference` closure (computed by walking the csproj XML in the current tree) of `Nx.Host`, `Nx.FCM`, `Nx.Sidecar`, `Nx.Connector.Zalo` and `Nx.Connector.Messenger` each contains `contracts/Nx.Contracts.Omnichannel/Nx.Contracts.Omnichannel.csproj`, and that is the ONLY csproj missing from each Dockerfile's restore list. The other entries already present match: host closure = Chat, Common, Identity, Omnichannel, Storage, Abstractions, Application, Domain, Handlers, Host, Infrastructure (`host.Dockerfile:9-18`); the connectors additionally need Http, Media, Runtime (`connector-zalo.Dockerfile:14-16`, `connector-messenger.Dockerfile:14-16`, already copied).
- Verified: `contracts/Directory.Build.props` is copied before restore in all five (`*.Dockerfile:8`); the other props files in the tree are the root `Directory.Build.props`/`Directory.Packages.props` (copied at `*.Dockerfile:7`) and `tests/Directory.Build.props` (not in any closure). No `Directory.Build.props` exists under `server/` or `satellites/`.
- Verified: `.dockerignore` lines 1-13 are `**/bin`, `**/obj`, `artifacts`, `.git`, `.github`, `.agents`, `tests/`, `app/`, `ui/`, `docs/`, `deploy/`, `*.md`, `!README.md`.
- Verified: `deploy/docker/db-backup.Dockerfile:58` is `COPY deploy/backup/backup.sh deploy/backup/check-config.sh /usr/local/bin/`; both files exist (`deploy/backup/backup.sh`, `deploy/backup/check-config.sh`). `.dockerignore:11` (`deploy/`) removes them from the context.
- Verified: `.github/workflows/packages.yml:3-4` forbids push/pull_request triggers by owner decision; `ci.yml:56` lists `packages.yml` in the docs-only ignore regex. So a PR-time Docker build is out of bounds.
- Verified: `tests/architecture/Nx.Architecture.Tests/RepositoryLayout.cs` exposes `RepositoryLayout.Root` (repo root discovery) — reuse it. `NoLineBudgetTests.cs:19-30` scans architecture test sources for line-count idioms (`MaxLines`, `ReadLines(...).Count()`, `lines <= x`, `lines > x`, ...); the new test file must not contain any such idiom (do not name variables `lines` and compare them with `<=`/`>`; do not use `ReadAllLines(...).Length`).
- Suspected: Docker's handling of `deploy/` followed by `!deploy/backup/backup.sh`. BuildKit re-includes a file under an excluded directory when a later `!` pattern names it explicitly, so the fix below is expected to work. If a reviewer doubts it, the fallback is replacing `deploy/` with `deploy/*` + `!deploy/backup` + `deploy/backup/*` + the two negations; do NOT use that unless needed.

## Tasks

1. In each of the five .NET Dockerfiles (`host`, `sidecar`, `fcm`, `connector-zalo`, `connector-messenger`) add, directly after the `Nx.Contracts.Identity` line (keeping alphabetical order, between Identity and Storage):
   `COPY contracts/Nx.Contracts.Omnichannel/Nx.Contracts.Omnichannel.csproj contracts/Nx.Contracts.Omnichannel/`
   Change nothing else in those files.
2. In `.dockerignore`, immediately after the `deploy/` line (before `*.md`), add exactly:
   `!deploy/backup/backup.sh` and `!deploy/backup/check-config.sh` (one per line). No wildcard, no directory re-include, nothing under `deploy/` besides these two files, and never an `.env` file.
3. Create `tests/architecture/Nx.Architecture.Tests/DockerBuildContextStructureTests.cs` (namespace `Nx.Architecture.Tests`, 2-line PPN Systems Apache-2.0 header, explicit types, no `var`, `sealed class DockerBuildContextStructureTests`). Pure text/XML analysis, no Docker. Put the logic in small `private static` methods that take the file CONTENT as a string, so the self-tests can feed synthetic input:
   - `ParseDockerfile(string content)`: join `\` line continuations; ignore blank and `#` lines; produce an ordered list of instructions. For `COPY` instructions without `--from=`, drop flag tokens (`--chown=...`, `--chmod=...`), the last token is the destination, the rest are context sources. Record the first `RUN dotnet restore <csproj> ...` and the `RUN dotnet publish <csproj> ...` targets (first token ending in `.csproj`).
   - `ProjectClosure(string repoRoot, string csprojRelativePath)`: transitive `ProjectReference Include` closure read with `System.Xml.Linq.XDocument` (replace `\` with `/`, resolve relative to the referencing project's directory, return repo-relative forward-slash paths, include the root project).
   - `IsCovered(string csprojOrPropsPath, IReadOnlyList<string> copiedSources)`: true when a copied source equals the path, or is a directory source (ends with `/`) that is a prefix of the path.
   - `DockerIgnore` matcher built from the `.dockerignore` text: ignore blank and `#` lines; `!` marks a re-include; strip one trailing `/`; convert the glob to an anchored regex (`**/` = any depth including none, `**` = `.*`, `*` = `[^/]*`, `?` = `[^/]`, everything else escaped); a pattern matches a path when it matches the whole path or any parent-directory prefix of it; the LAST matching pattern wins (re-include => not excluded); no match => not excluded.
   Tests (`[Fact]` unless noted):
   - `EveryDotnetDockerfile_CopiesTheFullProjectReferenceClosureBeforeRestore`: for every `deploy/docker/*.Dockerfile` that has a `dotnet publish <csproj>` target, assert (a) the restore target equals the publish target, (b) every csproj in `ProjectClosure(root, publishTarget)` is covered by a `COPY` that appears BEFORE the restore instruction, (c) every `Directory.Build.props` / `Directory.Packages.props` found in the root or in an ancestor directory of any closure project (walk up to the repository root; only existing files) is covered before restore. Failure message must list the Dockerfile and each missing path. Also assert at least five Dockerfiles were checked (so an empty glob cannot pass) and that the set includes `host`, `sidecar`, `fcm`, `connector-zalo`, `connector-messenger`.
   - `EveryDockerfileContextCopy_IsNotExcludedByDockerIgnore`: for every `deploy/docker/*.Dockerfile` (including `db-backup`), every context `COPY` source (a directory source is checked as its own path without the trailing `/`) must exist on disk under `RepositoryLayout.Root` AND not be excluded by the `.dockerignore` matcher; message lists Dockerfile + source.
   - `DockerIgnore_ReIncludesOnlyTheTwoBackupScriptsUnderDeploy`: every `!` pattern that starts with `deploy/` is exactly `deploy/backup/backup.sh` or `deploy/backup/check-config.sh` (no wildcard); and with the real `.dockerignore`, `deploy/.env`, `deploy/.env.example`, `deploy/docker-compose.yml` and `deploy/docker/host.Dockerfile` are still excluded while `deploy/backup/backup.sh` and `deploy/backup/check-config.sh` are not.
   - Self-tests proving the guard has teeth (synthetic strings, no repo files): `DockerIgnoreMatcher_AppliesDirectoryExclusionAndLaterReInclude` (`"deploy/\n!deploy/backup/backup.sh"` excludes `deploy/x.sh`, keeps `deploy/backup/backup.sh`); `DockerIgnoreMatcher_StarGlobDoesNotCrossDirectories` (`"*.md\n!README.md"` excludes `NOTES.md`, keeps `README.md`, does not exclude `src/a.md`); `DockerIgnoreMatcher_DoubleStarPrefixMatchesAnyDepth` (`**/bin` excludes `a/b/bin/x.dll`); `IsCovered_AcceptsExactFileOrDirectoryPrefixOnly` (`contracts/` covers `contracts/A/A.csproj`; `contracts/A/A.csproj` covers only itself; `contracts/B/B.csproj` does not cover `contracts/A/A.csproj`); `ParseDockerfile_JoinsContinuationsAndSkipsFromCopies` (a synthetic Dockerfile with a `\` continuation, `COPY --chown=1:1 a b /d/`, `COPY --from=build /out/ ./` yields sources `a`,`b` only and the right restore/publish targets); `ClosureCheck_FlagsAMissingProject` (build a temp directory under `Path.GetTempPath()` with two tiny csproj files where A references B, a synthetic Dockerfile copying only A before restore, and assert the check helper returns B as missing; delete the directory in `finally`).
4. Do not edit `packages.yml`, `ci.yml`, compose files, or any other test.

## Constraints

- `identity-and-deployment` + `review-gates`: images are built from the repository root as context (`Dockerfile` header comments); keep the restore-layer-then-sources structure intact so layer caching still works.
- Most plausible wrong fix: replacing the explicit csproj list with `COPY . .` before restore, or deleting `deploy/` from `.dockerignore`. Both bloat/invalidate the restore layer cache and (for the latter) risk sending `.env` files and deploy secrets into the build context — reject. Re-include exactly the two scripts only.
- Second wrong fix: adding a PR-triggered Docker build to CI — forbidden by `packages.yml:3-4`.
- The test must derive the expected csproj list from the project graph, never hard-code the Omnichannel path, so a future new `ProjectReference` fails the test instead of the image build.
- `csharp-aot` / `testing`: explicit types, no `var`, `this.` for instance members, no reflection beyond what is needed, tests deterministic, no Docker/Testcontainers, no network, no sleeps. Use `System.Xml.Linq` and `System.Text.RegularExpressions` only (no new package references; the test project csproj is not edited).
- Must not contain line-count idioms (see Findings) — `NoLineBudgetTests` would fail.
- Stay strictly inside `Declared paths`; any other required edit is a blocker issue, not an ad-hoc change.

## Definition of done

- [ ] Each of `host`, `sidecar`, `fcm`, `connector-zalo`, `connector-messenger` Dockerfiles contains `COPY contracts/Nx.Contracts.Omnichannel/Nx.Contracts.Omnichannel.csproj contracts/Nx.Contracts.Omnichannel/` before its `RUN dotnet restore`.
- [ ] `.dockerignore` contains `!deploy/backup/backup.sh` and `!deploy/backup/check-config.sh` after `deploy/`, and no other new pattern.
- [ ] `DockerBuildContextStructureTests.EveryDotnetDockerfile_CopiesTheFullProjectReferenceClosureBeforeRestore` passes on the fixed tree and was observed failing (locally, by temporarily deleting one Omnichannel COPY line, then restoring it) — mention the observed failure message in the PR body.
- [ ] `DockerBuildContextStructureTests.EveryDockerfileContextCopy_IsNotExcludedByDockerIgnore` passes and was observed failing with the original `.dockerignore` (temporarily remove the two negations, then restore) — mention it in the PR body.
- [ ] `DockerIgnore_ReIncludesOnlyTheTwoBackupScriptsUnderDeploy` and all six self-tests pass.
- [ ] `NoLineBudgetTests` and the rest of `Nx.Architecture.Tests` pass; `0 Warning(s), 0 Error(s)`.
- [ ] `git diff --stat` shows only the seven Declared paths.

## Verification

```pwsh
# Run sequentially — never run dotnet build/test in parallel, and target .csproj directly:
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal --filter "FullyQualifiedName~DockerBuildContextStructureTests"
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
```

After merge (coordinator, not the executor): re-dispatch the `Packages` workflow.

## Out of scope

- Any change to `packages.yml`, `ci.yml`, `deploy/docker-compose*.yml`, `deploy/docker/db-backup.Dockerfile`, or production C#.
- Adding a PR-time Docker image build, restructuring the Dockerfiles (multi-project restore, `COPY . .`), or touching the `final` stages.
- Moving `deploy/backup/*` or changing what the backup scripts do.
