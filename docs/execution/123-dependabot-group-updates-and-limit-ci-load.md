# 123 — Dependabot: group updates into few PRs and stop flooding CI

> **Branch:** `ci/123-dependabot-group-updates`
> **Depends on:** none (89 / PR #124 merged; it added the `docker-compose` ecosystem).
> **Declared paths:**
> - `.github/dependabot.yml`
> - `docs/execution/123-dependabot-group-updates-and-limit-ci-load.md`

## Context
On 2026-12-19 at ~03:50 UTC Dependabot opened 10 PRs at once (#155–#157 GitHub Actions, #163–#166, #168, #169, #171 NuGet). Each runs the full CI pipeline (9 jobs), so they filled the runner queue and delayed every executor PR. The owner's priority is fast CI for development.

## Findings (origin/master, `.github/dependabot.yml`)
1. `nuget` (lines 3-15): weekly, `open-pull-requests-limit: 10`, only one group `dotnet-minor-patch` (minor+patch). Every **major** bump (e.g. 10.x → 11.x of `Microsoft.Data.Sqlite.Core`, `System.Security.Cryptography.ProtectedData`, `Microsoft.Extensions.*`, `Npgsql`) becomes its own PR — that is 8 of the 10 PRs.
2. `github-actions` (lines 17-26): no `groups`, no limit → one PR per action (#155 build-push-action, #156 setup-buildx-action, #157 login-action).
3. `docker-compose` (lines 28-36, directory `/deploy`): no `groups`, no limit.

## Tasks
1. `nuget`: add a second group so **all** updates land in at most two PRs per week: keep `dotnet-minor-patch` (`update-types: ["minor","patch"]`) and add `dotnet-major` (`update-types: ["major"]`). Set `open-pull-requests-limit: 2`.
2. `github-actions`: add one group `actions` with `patterns: ["*"]`; `open-pull-requests-limit: 1`.
3. `docker-compose`: add one group `compose-images` with `patterns: ["*"]`; `open-pull-requests-limit: 1`.
4. Keep schedule weekly on Monday, labels, and commit-message prefixes exactly as today. Add a one-line YAML comment above `updates:` saying why updates are grouped (CI runner budget).
5. Do not touch, close, or comment on the existing Dependabot PRs; once this merges, Dependabot itself regroups/supersedes them on its next run.

## Constraints
- Only the two declared paths. No workflow, csproj or `Directory.Packages.props` change.
- Valid Dependabot v2 schema: `groups.<name>` takes `patterns` and/or `update-types`; `update-types` values are `major`, `minor`, `patch`.

## Definition of done
- [ ] `python3 -c 'import yaml,sys; yaml.safe_load(open(".github/dependabot.yml"))'` succeeds.
- [ ] `git diff --name-only origin/master...HEAD` lists only the declared paths.
- [ ] Every ecosystem has `open-pull-requests-limit` ≤ 2 and at least one group covering all its updates.
- [ ] CI green on the PR (this file change does not affect builds).

## Verification
Paste the final `.github/dependabot.yml` into the PR body.
