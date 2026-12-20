# 295 — Copy the root .editorconfig into every .NET image build so Docker analyzers match CI

> **Type:** fix
> **Scope:** `deploy/docker` (five .NET Dockerfiles), `tests/architecture` (Docker build-context structure test)
> **Depends on:** none
> **Declared paths:**
> - `deploy/docker/host.Dockerfile`
> - `deploy/docker/sidecar.Dockerfile`
> - `deploy/docker/fcm.Dockerfile`
> - `deploy/docker/connector-zalo.Dockerfile`
> - `deploy/docker/connector-messenger.Dockerfile`
> - `tests/architecture/Nx.Architecture.Tests/DockerBuildContextStructureTests.cs`

## Context

The `Packages` workflow (run 50642032950 on master c1f67884) fails in every `Image *` job at `dotnet publish` inside the Dockerfiles with analyzer errors that CI's native AOT publish does not raise: CA1822 at `server/Nx.Application/Identity/DataSubjectExportBuilder.cs(201)` and `server/Nx.Infrastructure/Persistence/Retention/PostgresRetentionStore.cs(287)`, CA1859 at `server/Nx.Application/Omnichannel/Tags/TagService.cs(262)` and `server/Nx.Infrastructure/Migrations/SqlMigrationRunner.cs(140)`. The cause is that the image build context never receives the root `.editorconfig`, which holds the rule severities and `dotnet_code_quality.api_surface = public`; without it the analyzers run with different settings than CI. The image build must use exactly the CI analyzer configuration. The rules are not silenced and the four source files are not edited.

## Findings

- Verified: every .NET Dockerfile copies only `Directory.Build.props Directory.Packages.props nuget.config` from the root, e.g. `deploy/docker/host.Dockerfile:7`, `sidecar.Dockerfile:7`, `fcm.Dockerfile:7`, `connector-zalo.Dockerfile:7`, `connector-messenger.Dockerfile:7`; none copies `.editorconfig`. The later `COPY contracts/`, `COPY server/`, `COPY satellites/` lines (host `:22-24`, same shape in the others) bring in subdirectories only.
- Verified: root `.editorconfig` sets `dotnet_code_quality.api_surface = public` (line 345), `dotnet_analyzer_diagnostic.severity = warning` and `warn_as_error = true` (lines 347-348), and has `root = true` (line 2).
- Verified: the only other analyzer config in git is `contracts/Nx.Contracts.Omnichannel/.editorconfig` (`git ls-files | grep -i "globalconfig\|editorconfig\|ruleset"` yields just the two). It is already inside the `COPY contracts/` source layer, so no Dockerfile change is needed for it, but the test must prove that rather than assume it. No `.globalconfig` or `.ruleset` exists today.
- Verified: `.dockerignore` does not exclude `.editorconfig` (its entries are `**/bin`, `**/obj`, `artifacts`, `.git`, `.github`, `.agents`, `tests/`, `app/`, `ui/`, `docs/`, `deploy/` with two re-includes, `*.md` with `!README.md`). `contracts/`, `server/`, `satellites/` are not excluded.
- Verified: CI treats `.editorconfig` as a build input (`.github/workflows/ci.yml:57-59`), confirming it changes analyzer results.
- Verified: `DockerBuildContextStructureTests` already parses each Dockerfile (`ParseDockerfile`: ordered `Copies`, `RestoreOrder`, `RestoreTarget`, `PublishTarget`, but no publish order), computes the project closure (`ProjectClosure`), and checks `.dockerignore` exclusion of every COPY source (`EveryDockerfileContextCopy_IsNotExcludedByDockerIgnore`). `IsCovered(path, copiedSources)` matches an exact file or a `dir/` prefix. `MissingBeforeRestore` only checks `Directory.Build.props` / `Directory.Packages.props`.
- Suspected: none. The diagnosis is consistent with every verified fact; the executor cannot run Docker, so the fix is proven by the structure test and by the coordinator re-running `Packages` after merge.

## Tasks

1. In each of the five Dockerfiles listed above add one line immediately before the `# Sources` block's `COPY contracts/ contracts/` line (after `RUN dotnet restore`, so editing `.editorconfig` does not invalidate the restore layer): `COPY .editorconfig ./`. Add nothing else; do not touch `RUN dotnet publish` lines or `-p:` flags. `db-backup.Dockerfile` is not a .NET build and stays untouched.
2. In `DockerBuildContextStructureTests.cs`:
   a. Add `int PublishOrder` to `ParsedDockerfile` and set it in `ParseDockerfile` where `publishTarget` is first assigned (same pattern as `restoreOrder`). Update the `new ParsedDockerfile(...)` call.
   b. Add `private static IReadOnlyList<string> AnalyzerConfigFiles(string repoRoot, ParsedDockerfile parsed)`: enumerate with `Directory.EnumerateFiles(repoRoot, "*", SearchOption.AllDirectories)` every file named `.editorconfig`, `.globalconfig` or ending `.globalconfig` / `.ruleset`, skipping any path with a `bin`, `obj`, `.git` or `node_modules` segment; return repo-relative `/` paths. Keep only those that govern the published closure: located in the repo root, or inside the directory of a project returned by `ProjectClosure(repoRoot, parsed.PublishTarget!)`, or in an ancestor directory of such a project. This derives the list from the repo, so a future nested `.globalconfig` in a copied project directory is checked automatically.
   c. Add `[Fact] EveryDotnetDockerfile_CopiesAllAnalyzerConfigBeforePublish`: for each Dockerfile with a `PublishTarget`, assert (i) the root `.editorconfig` is among `AnalyzerConfigFiles` (guards the enumeration itself), and (ii) every returned file is `IsCovered` by the sources of `Copies` whose `Order < PublishOrder`. Failure message format: `"{name}: analyzer config '{file}' is not COPYed before 'dotnet publish'."`. Assert at least five Dockerfiles were checked, as the existing test does.
   d. Add `[Fact] AnalyzerConfigFiles_AreNotExcludedByDockerIgnore`: parse `.dockerignore` with `DockerIgnore.Parse`; for each Dockerfile with a `PublishTarget` and each file in `AnalyzerConfigFiles`, assert `!ignore.IsExcluded(file)` with message `".dockerignore excludes analyzer config '{file}'."`.
   e. Add a mutation guard in the style of `ClosureCheck_FlagsAMissingProject`: `AnalyzerConfigCheck_FlagsAMissingEditorConfig` builds a temp repo root (same `Path.GetTempPath()` + `Guid` pattern, cleaned in `finally`) with `A/A.csproj`, a root `.editorconfig`, and `A/.globalconfig`; parses `"COPY A/A.csproj A/\nRUN dotnet restore A/A.csproj\nRUN dotnet publish A/A.csproj\n"` and asserts the uncovered list is exactly `[".editorconfig", "A/.globalconfig"]` (extract the covered-before-publish computation of 2c into a helper `MissingBeforePublish(repoRoot, parsed)` so it is testable, like `MissingBeforeRestore`). Add a second assertion that after adding `COPY .editorconfig ./` and `COPY A/ A/` before the publish line the list is empty.
3. Follow file conventions already in the test file: explicit types, no `var`, `_ = ` discards, 2-line header unchanged.

## Constraints

- `do-not-do`, `review-gates`, `testing`: structural tests only; do not add any test that pins or caps a file's line count.
- Plausible wrong fixes, all rejected: setting `dotnet_analyzer_diagnostic.severity`, `-p:TreatWarningsAsErrors=false`, `-p:NoWarn=...` or `-p:EnforceCodeStyleInBuild=false` in the Dockerfiles (hides the divergence instead of removing it); adding `#pragma warning disable` or `[SuppressMessage]`; editing the four source files to make the methods `static` or change return types just to satisfy a Docker-only configuration; copying `.editorconfig` into the restore layer (needless cache invalidation); hard-coding the file list in the test (misses future `.globalconfig` files).
- The four source files are out of scope even if making them `static`/narrower is worthwhile; if the executor believes it is, say so in the PR description only. Note that once the image build uses the CI config these four diagnostics are expected to disappear only if CI itself does not raise them (it does not today).
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue, not an ad-hoc change.

## Definition of done

- [ ] Each of `host`, `sidecar`, `fcm`, `connector-zalo`, `connector-messenger` Dockerfiles contains exactly one `COPY .editorconfig ./` line, located after `RUN dotnet restore` and before `RUN dotnet publish`.
- [ ] `DockerBuildContextStructureTests.EveryDotnetDockerfile_CopiesAllAnalyzerConfigBeforePublish` passes, and fails (verify locally by temporarily deleting the line from one Dockerfile, then restoring it) with `"<name>: analyzer config '.editorconfig' is not COPYed before 'dotnet publish'."`.
- [ ] `DockerBuildContextStructureTests.AnalyzerConfigFiles_AreNotExcludedByDockerIgnore` passes; the enumeration includes `.editorconfig` and `contracts/Nx.Contracts.Omnichannel/.editorconfig` for the host closure.
- [ ] `DockerBuildContextStructureTests.AnalyzerConfigCheck_FlagsAMissingEditorConfig` passes.
- [ ] Existing `DockerBuildContextStructureTests` facts still pass; `dotnet test` on the architecture project exits `0` with `0 Warning(s), 0 Error(s)`.
- [ ] No source file, `.editorconfig`, `Directory.*.props` or workflow file changed.
- [ ] The PR description states that executors cannot run Docker; the real proof is the coordinator manually re-running the `Packages` workflow after merge and seeing all `Image *` jobs pass `dotnet publish`.

## Verification

```pwsh
# Run sequentially — never run dotnet build/test in parallel, and target .csproj directly:
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal --filter "FullyQualifiedName~DockerBuildContextStructureTests"
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
```

## Out of scope

- Docker builds, `.github/workflows/packages.yml`, `.dockerignore`, `db-backup.Dockerfile`, the four flagged source files, and any change to analyzer severities or `.editorconfig` content.
