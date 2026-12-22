# 380 — Rename client/ to socket/ and Nx.Client.Sessions to Nx.Socket.Sessions

> **Type:** refactor
> **Scope:** repository layout, `socket`
> **Depends on:** 376 (merged); runs in parallel with 379
> **Declared paths:**
> - `client/**` → `socket/**`, `tests/client/**` → `tests/socket/**`
> - Every file that names the old paths, project or namespaces: `Nx.sln`, `*.slnx`, `*.csproj`, `.github/**`, `.agents/skills/**`, `AGENTS.md`, `ARCHITECTURE.md`, `CONTRIBUTING.md`, `SECURITY.md`, `docs/*.md`, `wasm/**`, `app/**`, `tests/**`, `ui/**`

## Context

The owner decided both names. No behaviour changes.

## Findings

- Verified: `client/` holds `Nx.Socket` and `Nx.Client.Sessions`; `tests/client/` holds their test projects.
- Verified: `.github/workflows/ci.yml` names the paths in the Android path filter (line 59), the `light` test shard (line 88) and the Windows job (lines 189–190). A stale filter does not fail; it silently skips the Android build.
- Verified: architecture tests hold the paths and names as strings: `ChannelFriendRequestClientStructureTests`, `ChannelKindProductionGuardTests`, `GroupParticipantsStructureTests`, `ClientInterfaceNoDefaultMembersStructureTests`, `LayerDependencyTests`, `ContractUsageStructureTests`. A scan of a folder that no longer exists can pass without checking anything.
- Verified: no string literal in production code holds the old project name, so stored sessions and key names are not affected.
- Verified: `Nx.Socket` already has a folder and namespace `Session`. Next to a project `Nx.Socket.Sessions` the two names differ by one letter.

## Tasks

1. `git mv` the two folders and the two session projects (`Nx.Socket.Sessions`, `Nx.Socket.Sessions.Tests`), so that history is kept. Rename the namespaces to `Nx.Socket.Sessions[.*]`.
2. Rename folder and namespace `Nx.Socket/Session` to `Nx.Socket/Connection`. Type names stay.
3. Update every solution, project reference, CI path, `InternalsVisibleTo`, architecture-test string, skill and document. Keep the project GUIDs in `Nx.sln`.
4. The dependency rules stay the same: `Nx.Socket.Sessions` references no `Nx.Socket`, no `Nalix` and no UI. Check that a rule that matches by the prefix `Nx.Socket` does not now include the new project by accident.
5. Leave the older files in `docs/execution/` as they are; they are a record.

## Constraints

- `avalonia-client`, `csharp-aot`, `testing`, `do-not-do`. Only names, paths, `using` lines and their order change in code.
- Prompt 379 changes `ui/Nx.UI.ViewModels`, `ui/Nx.UI.Components` and `tests/app/Nx.UI.Tests` at the same time. In those folders change only the lines that need it.
- Plausible wrong results: a CI filter or scan that points to the old folder; a solution that opens with a missing project; leftover `client/**/bin` or `obj` folders committed.
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue, not an ad-hoc change.

## Definition of done

- [ ] `git grep -nE 'Nx\.Client\.Sessions|(^|[^A-Za-z.])client[/\\](Nx\.|\*)|tests/client' -- . ':!docs/execution'` finds nothing, and `client/` and `tests/client/` do not exist.
- [ ] `git diff -M` shows the moved files as renames, and moved code differs only in namespace and `using` lines.
- [ ] Every project of every solution file exists on disk.
- [ ] Every `Verification` command exits `0` with `0 Warning(s), 0 Error(s)`.

## Verification

```pwsh
dotnet build Nx.sln -c Release
dotnet test tests/socket/Nx.Socket.Tests/Nx.Socket.Tests.csproj -c Release --verbosity minimal
dotnet test tests/socket/Nx.Socket.Sessions.Tests/Nx.Socket.Sessions.Tests.csproj -c Release --verbosity minimal
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
dotnet build tests/app/Nx.UI.Tests/Nx.UI.Tests.csproj -c Release
dotnet build tests/wasm/Nx.Web.Tests/Nx.Web.Tests.csproj -c Release
dotnet build tests/server/Nx.Host.Tests/Nx.Host.Tests.csproj -c Release
```

If `Nx.sln` needs a mobile workload that is missing, build its other projects one by one and record it.

## Out of scope

- Type names, splitting `Nx.Socket`, and any behaviour.
