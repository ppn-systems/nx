# 13 — Make CI a real gate: restore Zalo.Net from nuget.org, fail on any failing command, and fix the tests already red on master

> **Type:** fix
> **Scope:** `shared: build/ci` (shared: NuGet configuration, CI workflow, identity store)
> **Depends on:** none
> **Declared paths:**
> - `nuget.config`
> - `.github/workflows/ci.yml`
> - `server/Nx.Infrastructure/Persistence/PostgresIdentityStore.cs`
> - `server/Nx.Infrastructure/Persistence/IdentitySql.cs`
> - `server/Nx.Infrastructure/Migrations/Scripts/0001_initial_schema.sql`
> - `tests/server/Nx.Application.Tests/PostgresIdentityStoreIntegrationTests.cs`
> - `tests/architecture/Nx.Architecture.Tests/**`
> - `tests/app/Nx.UI.Tests/MessageActionsAndMentionTests.cs`
> - `tests/app/Nx.UI.Tests/MobileZaloLayoutTests.cs`
> - `tests/app/Nx.UI.Tests/ProfileAndRoomDetailsTests.cs`
> - `docs/execution/13-ci-baseline-green.md`

## Context

Every PR currently shows a green "Build & Test" check even when restores, builds and tests fail, so CI cannot be used as a merge gate (the coordinator now auto-merges on green CI). Three independent problems hide each other: `Zalo.Net` cannot be restored, so `Nx.Connector.Zalo` and the architecture tests never build; the pwsh steps ignore native exit codes, so only the last command of a step counts; and some tests fail on `master` itself. This prompt makes CI honest and green on `master` without changing product behavior.

## Findings

- Verified: `nuget.config` maps `Zalo.Net` **only** to the `github` source (`nuget.config:4-7`); the most specific pattern wins, so nuget.org is never tried. CI logs on PRs #14 and #19: `error NU1101: Unable to find package Zalo.Net. No packages exist with this id in source(s): github. PackageSourceMapping is enabled, the following source(s) were not considered: nuget.org.` `Zalo.Net` `1.0.0`…`1.1.0` are published on nuget.org (checked 2026-12-18). Executors without GitHub Packages credentials hit the same error (issues #13, #16, #18).
- Verified: CI steps use `shell: pwsh` with `$ErrorActionPreference = 'Stop'`, which does **not** stop on a failing native command; a multi-command step only fails if its last command fails — `.github/workflows/ci.yml:62-90`. On PR #14 the job was green although `Nx.Application.Tests` reported `Failed: 2` and the architecture tests never restored.
- Verified: two tests fail on clean `master` (`f5540a2`) — reported in issue #18 and in CI logs:
  - `PostgresIdentityStoreIntegrationTests.StandaloneAuthAndRbac_RolesAndMembersAreTenantIsolated` → `Npgsql.PostgresException 42601: syntax error at or near "{"` from `PostgresIdentityStore.UpsertOrganizationRoleAsync` (`server/Nx.Infrastructure/Persistence/PostgresIdentityStore.cs:~760-795`; array parameters at `:781-782`).
  - `PostgresIdentityStoreIntegrationTests.RuntimeRole_WithoutOrganizationContext_FailsClosedOnTenantTablesAndBlocksAuditDelete` expects SQLSTATE `42501` for `DELETE FROM audit_log;` as the runtime role but gets `42704` (`tests/server/Nx.Application.Tests/PostgresIdentityStoreIntegrationTests.cs:97-109`).
- Verified: on PR #19 (based on master), `Nx.UI.Tests` failed 3 tests (`RichMessageTextControl_AndSharedLinks_ClickOpensExternalUri_WhilePlainTextDoesNot`, `ConversationTimeline_SmoothWheelScroll_InterpolatesDiscreteNotches`, `LabelTagAndAvatarControls_RenderDistinctPaletteColors`) while PR #14's run of the same suite passed — suspected flaky (timing / shared static state / test ordering).
- Suspected: once restore works, `Nx.Architecture.Tests` may expose violations that were hidden on master. Check by running it.
- Suspected: `42704` (undefined object) suggests the runtime role or a policy/trigger referenced by the audit-delete guard does not exist under that name in the Testcontainers setup. Check the migration's grants/trigger for `audit_log` against the test's role setup before changing either.

## Tasks

1. `nuget.config`: keep `Nalix.*` mapped to both sources; map `Zalo.Net` to `nuget.org` (remove it from `github`). Confirm `dotnet restore` of `satellites/Nx.Connector.Zalo` and `tests/architecture/Nx.Architecture.Tests` succeeds **with no GitHub source configured**.
2. `ci.yml`: make every failing command fail its step — set `$PSNativeCommandUseErrorActionPreference = $true` at the top of each multi-command pwsh step (or switch those steps to `shell: bash` with `set -euo pipefail`); keep the "Configure GitHub NuGet source" step (harmless) and all existing commands. Also add `dotnet build satellites/Nx.Connector.Zalo/...` to the AOT publish smoke list only if it publishes with 0 warnings; otherwise leave it out and say so in the PR.
3. Fix the root cause of `StandaloneAuthAndRbac_RolesAndMembersAreTenantIsolated` (likely the SQL text or the array parameter binding in `UpsertOrganizationRoleAsync`); do not weaken the test.
4. Fix `RuntimeRole_WithoutOrganizationContext_FailsClosedOnTenantTablesAndBlocksAuditDelete` at the root: the runtime role must get `42501` (permission denied / RLS) when deleting audit rows. If the fix needs a schema change, edit `0001_initial_schema.sql` idempotently (this repo still has a single baseline script; prompts 6/10/12 add later scripts) — do not relax the assertion.
5. Run `Nx.Architecture.Tests`; fix real violations on master within declared paths, or open a `blocked` issue listing the ones that need production-code changes outside them.
6. Make the 3 UI tests deterministic (run the UI suite 5 times locally; all runs must pass). Fix the test or its fixture; change production UI code only if the test proves a real bug, and in that case open a `blocked` issue instead because UI code is outside declared paths.
7. Close issues #13 and #16 by commenting with the PR link once restore works (use `gh api -X PATCH repos/ppn-systems/nx/issues/<n> -f state=closed` after the comment); leave #18 open for the coordinator.

## Constraints

- Do not change product behavior, wire contracts, or package versions; no `--no-verify`-style shortcuts, no skipped/quarantined tests, no `continue-on-error`.
- `csharp-aot` / `review-gates`: 0 warnings; SQL stays hand-written with `organization_id` scoping intact.
- Plausible wrong fix: adding `|| true` / `continue-on-error` or splitting tests into "allowed to fail" groups — the point is an honest gate. Another: adding a GitHub token to `nuget.config` — never commit credentials.
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue, not an ad-hoc change.

## Definition of done

- [ ] `dotnet restore tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj` succeeds on a machine with only nuget.org available.
- [ ] Every Verification command below passes with 0 failed tests; the PR's own CI run is green on ubuntu and windows **and** its log shows `Passed!` for every test project (no `Failed!`, no `NU1101`).
- [ ] A deliberately failing command in the first line of a CI step would fail the job (state in the PR how you checked, e.g. a throwaway commit that was then reverted, or by reasoning over the pwsh setting).
- [ ] Issues #13 and #16 are closed with a link to the PR.

## Verification

```pwsh
# Run sequentially — never run dotnet build/test in parallel, and target .csproj directly:
dotnet build satellites/Nx.Connector.Zalo/Nx.Connector.Zalo.csproj -c Release
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
dotnet test tests/contracts/Nx.Contracts.Tests/Nx.Contracts.Tests.csproj -c Release --verbosity minimal
dotnet test tests/server/Nx.Application.Tests/Nx.Application.Tests.csproj -c Release --verbosity minimal
dotnet test tests/server/Nx.Host.Tests/Nx.Host.Tests.csproj -c Release --verbosity minimal
dotnet test tests/app/Nx.Socket.Tests/Nx.Socket.Tests.csproj -c Release --verbosity minimal
dotnet test tests/app/Nx.UI.Tests/Nx.UI.Tests.csproj -c Release --verbosity minimal
```

## Out of scope

- New CI jobs, caching, or matrix changes; the packages/deploy workflows (prompt 8).
- Any feature work.
