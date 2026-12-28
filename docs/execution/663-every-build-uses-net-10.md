# 663 — Every build uses the .NET 10 SDK

- **Type:** ci
- **Scope:** which SDK builds Nx in CI, in releases and on a developer's machine
- **Depends on:** nothing
- **Declared paths:** `global.json`, `.github/`, `deploy/docker/`, `tests/architecture/`, `tests/deploy/`, `.agents/skills/deploy-and-ci/SKILL.md`, `docs/`

## Findings

- There is no `global.json`. `actions/setup-dotnet` asks for `10.0.x`, but the hosted runner images also contain SDK 11.0.101, and without a `global.json` the `dotnet` command takes the highest SDK installed.
- Seen on PR #867: CA2027 failed every CI build, while the same code builds without a warning on SDK 10.0.405.
- So CI, and the release builds of `packages.yml` and `deploy-admin.yml`, compile with an SDK that D6 does not name, that nobody chose, and that changes when GitHub updates its image. The Docker images use `sdk:10.0`, so the two halves of one release come from different compilers.

## Decided

1. A `global.json` at the root allows any .NET 10 SDK and no other major version or preview: `version` 10.0.100, `rollForward` `latestFeature`, `allowPrerelease` false.
2. Workflows read the version from that file, so that it is written once.

## Definition of done

- The log of a CI run of the PR shows a 10.0 SDK for Linux, Windows, the Android head and the AOT publish: print `dotnet --version` in the shared setup action, after the checkout.
- `packages.yml` and `deploy-admin.yml` use the same action or the same file. They are not run; say so.
- Every Dockerfile that builds has the file in its context before the first `dotnet` command, or needs no change because the image holds only one SDK; say which and why. `.dockerignore` does not hide a file that a build needs.
- The mobile workload is installed for the SDK that then builds with it.
- A test fails when `global.json` is gone or names another major version, if one can check that without reading the text of a workflow.
- Any warning that only the .NET 10 analyzers report is fixed in the code, not suppressed.

## Constraints

- No other version changes, no package updates.
- If CI times or caches change, say by how much.

## Verification

`Nx.Architecture.Tests`, the deploy script tests, builds of `Nx.Host` and `Nx.Desktop` here, and the CI of the PR.

## Out of scope

Moving to .NET 11.
