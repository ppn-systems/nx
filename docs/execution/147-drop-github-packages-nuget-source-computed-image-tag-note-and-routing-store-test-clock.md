# 147 — Drop the `GH_PACKAGES_TOKEN` / GitHub Packages NuGet source, document `NX_IMAGE_TAG` as computed, and make `InMemoryRoutingStore` require a test clock

> **Coordinator decisions (2026-12-19):** approved as written. Drop the `github` NuGet source and `GH_PACKAGES_TOKEN` entirely, but only after re-checking nuget.org for every pinned Nalix package and Zalo.Net; if any one is missing, open a `blocked` issue. When `origin/master` moves, always **merge** it, never rebase or force-push (this overrides any "rebase" wording below); keep both sides' lines.

> **Type:** chore
> **Scope:** `shared: build/CI package restore`, `docs/deploy`, `scripts`, `tests/server` test double. No production C#, wire, contract, client, migration, composition-root or deploy-runtime change.
> **Depends on:** 144 (merged: `InMemoryChatStore(TimeProvider time)` is already mandatory on `origin/master`). Parallel prompts:
> - 143 (PostgreSQL backups: deploy files, `docs/deploy/secrets-and-variables.md`, `scripts/gh-bootstrap-environments.sh`, `.github/workflows/ci.yml`)
> - 146 (Facebook Page key deploy wiring: deploy files, the secrets doc, the bootstrap script)
>
> Overlap with 143 and 146 is **mechanical only**: the same three files (`ci.yml`, the secrets doc, the bootstrap script) but different hunks. Rebase onto the latest `origin/master` before the final push and re-run the architecture tests.
> **Branch:** `chore/147-drop-github-packages-nuget-source-computed-image-tag-note-and-routing-store-test-clock`
> **Migration:** none.
> **Contracts / wire:** none. `WireProtocol.Version` stays unchanged.
> **Commit read:** `origin/master` fetched on 2026-12-19. Every `path:line` below is `git show origin/master:<path>`; re-verify with `git grep -n <pattern> origin/master -- <paths>`.
> **Declared paths:**
> - `nuget.config`
> - `.github/actions/setup-dotnet/action.yml`
> - `.github/workflows/ci.yml`
> - `.github/workflows/deploy-admin.yml`
> - `docs/deploy/secrets-and-variables.md`
> - `scripts/gh-bootstrap-environments.sh`
> - `tests/architecture/Nx.Architecture.Tests/NuGetSourceTests.cs` (new)
> - `tests/server/Nx.Server.TestDoubles/InMemoryRoutingStore.cs`
> - `tests/server/Nx.Application.Tests/StorageAndManagementTests.cs`

## Context

The owner asked why `GH_PACKAGES_TOKEN` must be set by hand. It does not: CI already falls back to `secrets.GH_PACKAGES_TOKEN || github.token`. The deeper question is whether the GitHub Packages NuGet source is needed at all. Every Nalix package Nx pins is published on nuget.org, and the Docker builds already restore without any GitHub source, so the source, the token and the secret can be deleted. Second, `NX_IMAGE_TAG` is computed by `deploy.yml` from the release version and must read as "never set by hand", not as a row among things to configure. Third, `InMemoryRoutingStore` still defaults its clock to `TimeProvider.System`, the same latent time bomb prompt 144 removed from `InMemoryChatStore` (master went red when the real clock passed a fake-clock expiry).

## Findings

Verified (part 1, NuGet source):

- `nuget.config` has only a `packageSourceMapping` (no `<packageSources>`): `github` maps `Nalix.*`; `nuget.org` maps `Nalix.*`, `Zalo.Net` and `*` — `nuget.config:3-11`. The `github` source itself is never declared in the file; it is added at run time by the CI steps below.
- The only creators of the `github` source (URL `https://nuget.pkg.github.com/phcnguyen/index.json`, user `phcnguyen`, password = token): `.github/actions/setup-dotnet/action.yml:17-26` (input `github-token` at `:5-7`, env `GH_PKG_TOKEN` at `:20`) and `.github/workflows/deploy-admin.yml:91-98` (env `GH_PKG_TOKEN: ${{ secrets.GH_PACKAGES_TOKEN || github.token }}` at `:93`).
- Callers of the action pass `github-token: ${{ secrets.GH_PACKAGES_TOKEN || github.token }}`: `.github/workflows/ci.yml:98`, `:155`, `:212`, `:245`. The action cache key hashes `nuget.config` (`action.yml:32`).
- `packages: read` permissions exist in `ci.yml` only for that feed: workflow level `ci.yml:18`, job level `ci.yml:230` (the mobile-heads job). `deploy.yml:28` and `packages.yml:134` are for GHCR image pulls and stay (`DeployHardeningTests.DeployWorkflow_GrantsOnlyPackagesRead` pins them).
- nuget.org availability, queried 2026-12-19 with `curl https://api.nuget.org/v3-flatcontainer/nalix.<id>/index.json`: version `14.4.3` is listed for **all eight** Nalix packages pinned in `Directory.Packages.props` (`Nalix.Abstractions`, `Nalix.Codec`, `Nalix.Environment`, `Nalix.Framework`, `Nalix.Hosting`, `Nalix.Network`, `Nalix.Runtime`, `Nalix.SDK`, all `Version="14.4.3"`). `Nalix.Runtime` lists `14.3.x` ... `14.4.0`, `14.4.1`, `14.4.2`, `14.4.3` as its newest versions. `Zalo.Net` is on nuget.org (`1.1.0` newest listed). The executor must repeat this check in Task 1 before deleting anything.
- The Docker builds never configure a GitHub source: `deploy/docker/host.Dockerfile:7` copies `nuget.config` only, and `git grep -n "nuget.pkg.github\|phcnguyen" origin/master -- deploy` finds nothing. The images therefore already restore every Nalix package from nuget.org. This is the second proof that the GitHub source is dead weight.
- Secret references to remove: `docs/deploy/secrets-and-variables.md:7-11` (the whole `## Repository` section with its single `GH_PACKAGES_TOKEN` row), `scripts/gh-bootstrap-environments.sh:72-73` (comment and `REPO_LEVEL=("secret|GH_PACKAGES_TOKEN|optional")`) and its use at `:90` (`"${REPO_LEVEL[@]}"`). The script has `set -euo pipefail` (`:7`), so an empty `REPO_LEVEL` array expanded as `"${REPO_LEVEL[@]}"` aborts on older bash: delete the variable and its expansion rather than leaving it empty. No test names `GH_PACKAGES_TOKEN` (`git grep -n GH_PACKAGES_TOKEN origin/master -- tests` is empty).

Verified (part 2, `NX_IMAGE_TAG`):

- `deploy.yml` computes it: `.github/workflows/deploy.yml:252` skips an incoming `NX_IMAGE_TAG` key and `:258` writes `NX_IMAGE_TAG=$VERSION` from the release version.
- `docs/deploy/secrets-and-variables.md:13-17` already has a separate section `## Do workflow tự đặt (không cấu hình)` with a one-row table; the row is `| \`NX_IMAGE_TAG\` | Computed | Required now | deploy.yml → compose | Lấy từ input \`version\` của deploy | \`1.2.3\` |`.
- `DeploymentConfigParityTests` stays untouched and exact. It requires every `deploy/.env.example` key to appear in a doc line matching `^\|\s*\`KEY\`` (`DeploymentConfigParityTests.cs:84-89`, regex `DocKey` at `:44`). `deploy/.env.example:5` holds `NX_IMAGE_TAG=`. Therefore a pure prose note **without** a `| \`NX_IMAGE_TAG\`` table row would fail `EnvExample_EveryKey_IsDocumentedInSecretsAndVariables`. The test exempts `NX_IMAGE_TAG` only from the workflow-env check (`:60-61`) and the bootstrap-catalog check (`:92-97`); the bootstrap `COMPUTED` entry (`scripts/gh-bootstrap-environments.sh:74`) is only used by `--list` and stays.

Verified (part 3, test clock):

- `tests/server/Nx.Server.TestDoubles/InMemoryRoutingStore.cs:32` `public InMemoryRoutingStore(InMemoryOmnichannelStore conversations, TimeProvider? time = null)` with `_time = time ?? TimeProvider.System;` at `:36`; `_time` is read once, at `:292` (assignment timestamp in `Assign`).
- That is the **only** `TimeProvider.System` / `?? TimeProvider` in `tests/server/Nx.Server.TestDoubles` (`git grep -n "TimeProvider" origin/master -- tests/server/Nx.Server.TestDoubles` lists `InMemoryChatStore` (already mandatory, `:40,44`) and `InMemoryRoutingStore` only).
- Construction sites of `InMemoryRoutingStore` that **omit the clock** (all in `tests/server/Nx.Application.Tests/StorageAndManagementTests.cs`, whose services use `FakeTimeProvider _time` declared at `:42`): `:337` (`new(omni)`), `:380` (`new InMemoryRoutingStore(omni)` inside `new MediaAccess(...)`), `:398` (`new(omni)`), `:424` (`new(omni)`), `:452` (`new InMemoryRoutingStore(omni)` inside `new CountingRoutingSettingsStore(...)`).
- Construction sites that **already pass a clock** and compile unchanged (list literally; do not edit):
  - `tests/server/Nx.Application.Tests/ChannelAccountManagerServiceTests.cs:182`
  - `tests/server/Nx.Application.Tests/FacebookPageAccountServiceTests.cs:75` and `:383`
  - `tests/server/Nx.Application.Tests/InboxServiceTests.cs:46`
  - `tests/server/Nx.Application.Tests/InboxServiceVisibilityBatchTests.cs:46`
  - `tests/server/Nx.Application.Tests/InputCapsServiceTests.cs:242`
  - `tests/server/Nx.Application.Tests/MemberStatusBatchTests.cs:298`
  - `tests/server/Nx.Application.Tests/MemberTargetValidationCharacterizationTests.cs:206`
  - `tests/server/Nx.Application.Tests/OmnichannelMessageActionServiceTests.cs:366`
  - `tests/server/Nx.Application.Tests/OmnichannelServiceTests.cs:49`
  - `tests/server/Nx.Application.Tests/RoutingServiceTests.cs:48`
  - `tests/server/Nx.Application.Tests/RoutingSweepCharacterizationTests.cs:60`
  - `tests/server/Nx.Application.Tests/RoutingSweepSnapshotTests.cs:215`
  - `tests/server/Nx.Application.Tests/TagServiceTests.cs:47`
  - `tests/server/Nx.Application.Tests/TagServiceVisibilityBatchTests.cs:49`
  - `tests/server/Nx.Host.Tests/FacebookPageConnectWebSocketIntegrationTests.cs:250`
  - `tests/server/Nx.Host.Tests/OmnichannelRoutingWebSocketIntegrationTests.cs:125`
  - `tests/server/Nx.Host.Tests/OmnichannelTagsWebSocketIntegrationTests.cs:96`
  - `tests/server/Nx.Host.Tests/OmnichannelWebSocketIntegrationTests.cs:679`
- `OmnichannelServiceComposer.cs:27` and `RoutingServiceComposer.cs:20` take an `InMemoryRoutingStore` parameter and do not construct one.

Suspected (not part of this prompt):

- `tests/server/Nx.Server.TestDoubles/InMemoryOmnichannelStore.cs:1090` stamps outbound messages with `DateTimeOffset.UtcNow` (no `TimeProvider`). It is a hard-coded real clock, not a `?? TimeProvider.System` default, and nothing in this prompt reads it for expiry. Do not change it here; if the executor sees a test depending on it, open a follow-up issue instead of widening scope.

## Tasks

1. **Re-verify nuget.org.** Run, for each id in `Nalix.Abstractions Nalix.Codec Nalix.Environment Nalix.Framework Nalix.Hosting Nalix.Network Nalix.Runtime Nalix.SDK` (lowercased), `curl -s https://api.nuget.org/v3-flatcontainer/<id>/index.json` and confirm the version in `Directory.Packages.props` is listed. If any is missing, STOP and open a `blocked` issue: the GitHub source is then still needed and this prompt's part 1 must not proceed (parts 2 and 3 may still be delivered).
2. **`nuget.config`:** delete the `<packageSource key="github">` block (`:4-6`). Keep the `nuget.org` mapping unchanged.
3. **`.github/actions/setup-dotnet/action.yml`:** delete the `inputs:` block (`github-token`), delete the `Configure GitHub NuGet source` step, and change the `description` to "Install .NET 10 and restore the NuGet package cache. Run actions/checkout first." Keep the setup and cache steps and the cache key.
4. **`.github/workflows/ci.yml`:** remove the four `with:\n  github-token: ${{ secrets.GH_PACKAGES_TOKEN || github.token }}` pairs (`:97-98`, `:154-155`, `:211-212`, `:244-245`), leaving `- uses: ./.github/actions/setup-dotnet` alone; remove `packages: read` at workflow level (`:18`) and in the mobile-heads job `permissions` (`:230`). Touch nothing else in the file (prompt 143 edits it).
5. **`.github/workflows/deploy-admin.yml`:** delete the whole step `Configure GitHub NuGet source` (`:91-98`).
6. **`scripts/gh-bootstrap-environments.sh`:** delete the comment and `REPO_LEVEL=...` line (`:72-73`), reword the comment to `# Not prompted here: computed by the workflow.`, and change `:90` to `for entry in "${CATALOG[@]}" "${COMPUTED[@]}"; do`. Keep `COMPUTED=("computed|NX_IMAGE_TAG|computed")`.
7. **`docs/deploy/secrets-and-variables.md`:**
   - Delete the `## Repository` section (heading, table, the `GH_PACKAGES_TOKEN` row) completely. Do not leave an empty table.
   - Rename `## Do workflow tự đặt (không cấu hình)` to `## Do deploy.yml tự tính (không bao giờ đặt tay)` and put this text under it before the table: `` `NX_IMAGE_TAG` được `deploy.yml` tính tự động từ phiên bản release (input `version`) và ghi vào `.env` trên host; không tạo nó thành secret/variable và không đặt tay. `` Keep the one-row table with the existing `NX_IMAGE_TAG` row (change its tier cell to `Computed (không đặt)`); the row **must stay** because `DeploymentConfigParityTests.EnvExample_EveryKey_IsDocumentedInSecretsAndVariables` reads it.
   - Add one sentence in the intro (after `:3`): `CI và deploy-admin restore NuGet chỉ từ nuget.org (kể cả Nalix.*), không cần token GitHub Packages.`
8. **New test `tests/architecture/Nx.Architecture.Tests/NuGetSourceTests.cs`** (`public sealed class NuGetSourceTests`, `RepositoryLayout.Root` + `File.ReadAllText` as the sibling tests do; 2-line PPN header; explicit types; `this.` on instance members):
   - `NuGetConfig_MapsNalixOnlyToNuGetOrg`: `nuget.config` does not contain `key="github"`; contains `<packageSource key="nuget.org">`.
   - `CiAndDeployAdmin_DoNotConfigureGitHubPackagesFeed`: none of `.github/actions/setup-dotnet/action.yml`, `.github/workflows/ci.yml`, `.github/workflows/deploy-admin.yml`, `scripts/gh-bootstrap-environments.sh`, `docs/deploy/secrets-and-variables.md` contains `GH_PACKAGES_TOKEN` or `nuget.pkg.github.com`.
   - `ImageTagDoc_StatesComputedNeverSetByHand`: the doc contains `không bao giờ đặt tay` and a line starting `` | `NX_IMAGE_TAG` ``.
9. **`tests/server/Nx.Server.TestDoubles/InMemoryRoutingStore.cs`:** change the constructor to `public InMemoryRoutingStore(InMemoryOmnichannelStore conversations, TimeProvider time)` (no default), add `ArgumentNullException.ThrowIfNull(time);`, set `_time = time;`, and extend the constructor XML doc: "Pass the same clock the services under test use; assignment timestamps are taken from it." Do not otherwise edit the file.
10. **`tests/server/Nx.Application.Tests/StorageAndManagementTests.cs`:** pass `_time` at `:337`, `:380`, `:398`, `:424` and `:452` (`new(omni, _time)` / `new InMemoryRoutingStore(omni, _time)`). No other construction site changes (list under Findings). After editing, run `git grep -n -E "new\(omni\)|InMemoryRoutingStore\(omni\)" -- tests` and confirm no routing-store construction without a clock is left; also `git grep -n "TimeProvider.System" -- tests/server/Nx.Server.TestDoubles` must return nothing.

## Constraints

- `do-not-do`, `review-gates`, `identity-and-deployment`, `testing`, `csharp-aot`: test-only C# edits, explicit types (no `var`), `this.` on instance members, 2-line PPN Apache-2.0 header on the new file, no `Nx`/`Nalix` type prefixes.
- Keep `DeploymentConfigParityTests`, `MessengerDeploymentWiringTests` and `DeployHardeningTests` unmodified and green. Never weaken, skip or delete a test or assertion.
- Wrong fix 1: keeping the `github` source but "only `github.token`". The source is unnecessary; keeping it keeps a clear-text password in the NuGet config on the runner and a permission nobody needs.
- Wrong fix 2: deleting the `NX_IMAGE_TAG` row from the secrets doc or from `deploy/.env.example` to "hide" it; the parity test would fail. Keep the row under the computed note.
- Wrong fix 3: giving `InMemoryRoutingStore` a new default (for example a fresh `FakeTimeProvider`) or passing `TimeProvider.System` at the five sites. They must receive the `_time` the services use.
- Do not touch `.github/workflows/deploy.yml`, `packages.yml`, `deploy/*`, `Directory.Packages.props` or `.github/CODEOWNERS` (CODEOWNERS keeps `/nuget.config`).
- Stay strictly inside `Declared paths`; any other edit is a blocker issue, not an ad-hoc change.

## Definition of done

- [ ] `git grep -n -E "GH_PACKAGES_TOKEN|nuget\.pkg\.github\.com|key=\"github\"" -- . ':!docs/execution'` returns nothing.
- [ ] `.github/actions/setup-dotnet/action.yml` has no `inputs:` block and the four `ci.yml` call sites have no `with:` block; `ci.yml` has no `packages: read` line.
- [ ] `scripts/gh-bootstrap-environments.sh --list` still prints `NX_IMAGE_TAG` and no longer prints `GH_PACKAGES_TOKEN`.
- [ ] `docs/deploy/secrets-and-variables.md` has no `## Repository` section, has the heading `## Do deploy.yml tự tính (không bao giờ đặt tay)`, and still has a line starting `` | `NX_IMAGE_TAG` ``.
- [ ] `NuGetSourceTests.NuGetConfig_MapsNalixOnlyToNuGetOrg`, `NuGetSourceTests.CiAndDeployAdmin_DoNotConfigureGitHubPackagesFeed` and `NuGetSourceTests.ImageTagDoc_StatesComputedNeverSetByHand` pass.
- [ ] `DeploymentConfigParityTests` (all 7 tests), `MessengerDeploymentWiringTests` and `DeployHardeningTests` pass unmodified.
- [ ] `InMemoryRoutingStore` has the single constructor `(InMemoryOmnichannelStore conversations, TimeProvider time)`; `git grep -n "TimeProvider.System" -- tests/server/Nx.Server.TestDoubles` returns nothing.
- [ ] A restore of `server/Nx.Host/Nx.Host.csproj` with no `github` NuGet source configured (`dotnet nuget list source` shows only `nuget.org`) succeeds.
- [ ] All `Verification` commands exit `0` with `0 Warning(s), 0 Error(s)`.

## Verification

```pwsh
# Run sequentially, never in parallel; no Nx.sln.
dotnet nuget list source
dotnet build server/Nx.Host/Nx.Host.csproj -c Release -p:EnableSourceLink=false -p:EnableSourceControlManagerQueries=false
dotnet build tests/server/Nx.Server.TestDoubles/Nx.Server.TestDoubles.csproj -c Release -p:EnableSourceLink=false -p:EnableSourceControlManagerQueries=false
dotnet test tests/server/Nx.Application.Tests/Nx.Application.Tests.csproj -c Release --verbosity minimal -p:EnableSourceLink=false -p:EnableSourceControlManagerQueries=false
dotnet test tests/server/Nx.Host.Tests/Nx.Host.Tests.csproj -c Release --verbosity minimal -p:EnableSourceLink=false -p:EnableSourceControlManagerQueries=false
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal -p:EnableSourceLink=false -p:EnableSourceControlManagerQueries=false
bash scripts/gh-bootstrap-environments.sh --list
```

## Out of scope

- Any change to `deploy.yml`, `packages.yml`, `deploy/*`, `Directory.Packages.props`, Dockerfiles, or GHCR credentials (`GHCR_PULL_TOKEN` stays).
- `InMemoryOmnichannelStore.cs:1090` (`DateTimeOffset.UtcNow`), flagged only as a possible follow-up.
- Editing `DeploymentConfigParityTests` or renaming/removing the `NX_IMAGE_TAG` key from `deploy/.env.example`.
- Bumping Nalix versions or `WireProtocol.Version`.
