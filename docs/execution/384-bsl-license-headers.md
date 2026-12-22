# 384 — Name the Business Source License in the file headers

> **Type:** chore
> **Scope:** repository
> **Depends on:** 379 (merged first)
> **Declared paths:**
> - `**/*.cs`, `**/*.sh`, `deploy/docker/*.Dockerfile`: only the license line of the header
> - `tests/architecture/Nx.Architecture.Tests/LayerDependencyTests.cs`

## Context

The owner confirmed that BSL 1.1, as in `LICENSE`, `README.md` and `CONTRIBUTING.md`, is the license of Nx. The file headers still name the Apache License.

## Findings

- Verified: the line `Licensed under the Apache License, Version 2.0.` stands in about 2,613 `.cs`, 11 `.sh`, 1 Dockerfile and 24 `.sql` files. An architecture test in `LayerDependencyTests` requires it in every `.cs` file.
- Verified: `SqlMigrationRunner` stores a Keccak-256 checksum of each migration script and refuses to start when a script changed. A new comment in a script would stop every existing database.
- Verified: the note at the end of `LICENSE` already says that headers which still name Apache are superseded.

## Tasks

1. Replace the license line with `Licensed under the Business Source License 1.1. See LICENSE in the repository root.` in all `.cs`, `.sh` and Dockerfile headers, by script. The copyright line stays.
2. Change the architecture test to require the new line. Do not weaken it.

## Constraints

- Do not touch any file under `server/Nx.Infrastructure/Migrations/Scripts/`, `LICENSE`, `docs/execution/`, `AGENTS.md` or `.agents/` (prompt 383 owns the last two).
- Keep line endings, byte-order marks and file modes. No other change in any file.
- Do not change headers of third-party code, if there is any.

## Definition of done

- [ ] `git grep -l 'Licensed under the Apache License'` lists only the migration scripts, `docs/execution/` and files owned by 383.
- [ ] `git diff --numstat` shows exactly one added and one removed line per file, except the architecture test file.
- [ ] `git diff --stat` for the migration scripts is empty.
- [ ] Every `Verification` command exits `0` with `0 Warning(s), 0 Error(s)`.

## Verification

```pwsh
dotnet build server/Nx.Host/Nx.Host.csproj -c Release
dotnet build app/Nx.Desktop/Nx.Desktop.csproj -c Release
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
```

## Out of scope

- The license text and any code change.
