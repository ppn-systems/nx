# 25 — Move `Nx.Socket` to `client/` and allow a WASM admin portal in the locked rules

> **Type:** refactor
> **Scope:** `shared: repository layout` (project move, solution files, CI path, agent docs)
> **Depends on:** 20 (never run concurrently with prompt 24 or any prompt that edits `app/Nx.Socket/**`)
> **Declared paths:**
> - `app/Nx.Socket/**`
> - `client/Nx.Socket/**`
> - `tests/app/Nx.Socket.Tests/**`
> - `tests/client/Nx.Socket.Tests/**`
> - `app/Nx.Shell/Nx.Shell.csproj`
> - `app/Nx.Desktop.slnx`
> - `app/Nx.Mobile.slnx`
> - `ui/Nx.UI.slnx`
> - `tests/Nx.Tests.slnx`
> - `Nx.sln`
> - `tests/architecture/Nx.Architecture.Tests/**`
> - `tests/server/Nx.Host.Tests/Nx.Host.Tests.csproj`
> - `.github/workflows/ci.yml`
> - `AGENTS.md`
> - `.agents/skills/**`
> - `docs/execution/25-move-socket-to-client-folder.md`

## Context

The owner approved a browser admin portal under `wasm/` (Blazor WebAssembly, administration only: accounts, roles, sessions, audit log). It must use the same Nalix client wrapper as the Avalonia apps. `Nx.Socket` has no Avalonia dependency, so it moves out of `app/` into a neutral `client/` folder that both `app/Nx.Shell` and the future `wasm/` projects reference. `AGENTS.md` currently says "no Browser WASM head"; the owner approved narrowing that rule: the chat client still has no browser head, only the admin portal runs in the browser. This prompt is a pure move plus documentation; it changes no C# behaviour.

## Findings

- Verified: `Nx.Socket` references only `Nalix.SDK`, `Microsoft.Extensions.Logging.Abstractions` and the five contracts projects — `app/Nx.Socket/Nx.Socket.csproj:8-19`.
- Verified: project files that reference `app\Nx.Socket\Nx.Socket.csproj`:
  - `app/Nx.Shell/Nx.Shell.csproj:16`
  - `tests/app/Nx.Socket.Tests/Nx.Socket.Tests.csproj:16`
  - `tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj:33`
  - `tests/server/Nx.Host.Tests/Nx.Host.Tests.csproj:25`
- Verified: solution files that list it: `Nx.sln:58`, `app/Nx.Desktop.slnx:16`, `app/Nx.Mobile.slnx:16`, `ui/Nx.UI.slnx:10`, `tests/Nx.Tests.slnx:31,49`.
- Verified: CI runs `dotnet test tests/app/Nx.Socket.Tests/Nx.Socket.Tests.csproj` — `.github/workflows/ci.yml:88`.
- Verified: `AGENTS.md:7` and `AGENTS.md:21` name `app/Nx.Socket`; `AGENTS.md:21` says "(no Browser WASM head)". Skill files under `.agents/skills/avalonia-client`, `nalix-core`, `csharp-aot`, `testing`, `review-gates` name `app/Nx.Socket` or `tests/app/Nx.Socket.Tests`.
- Suspected: an architecture test hard-codes the `app/Nx.Socket` path as a string. Check with `git grep -n "Nx.Socket" -- tests/architecture`.

## Tasks

1. Move the project with `git mv app/Nx.Socket client/Nx.Socket`. Keep the assembly name, root namespace (`Nx.Socket`) and every file name unchanged. Fix the relative `ProjectReference` paths inside `client/Nx.Socket/Nx.Socket.csproj` (they stay `..\..\contracts\...`; confirm they resolve).
2. Move the tests with `git mv tests/app/Nx.Socket.Tests tests/client/Nx.Socket.Tests` and fix its `ProjectReference` to `..\..\..\client\Nx.Socket\Nx.Socket.csproj`.
3. Update every reference listed in Findings to the new paths: the three other `.csproj` files, `Nx.sln`, the four `.slnx` files, and `.github/workflows/ci.yml:88`. In `Nx.sln` keep the project GUID; add a `client` solution folder next to the existing folders and nest the project under it.
4. If any architecture test names the old path, update it to `client/Nx.Socket`.
5. Edit `AGENTS.md`:
   - Line 7: replace both `app/Nx.Socket` with `client/Nx.Socket`.
   - Line 21: replace the sentence start with: "**Clients:** **Avalonia 12** for Windows, macOS, Android, and iOS (the chat client has no Browser WASM head), sharing `ui/Nx.UI.{Core,ViewModels,Components}`, `app/Nx.Shell`, and `client/Nx.Socket` with platform heads `app/Nx.{Desktop,Android,iOS}`." Keep the rest of the line.
   - Add a new bullet directly after the Clients bullet: "**Admin portal (`wasm/`):** **Blazor WebAssembly** static site for organization administration only (accounts, roles and permissions, device sessions, audit log, channel-account setup). It talks to `Nx.Host` only through `client/Nx.Socket` over `wss://` with the server X25519 key pinned in its configuration (no TOFU prompt in the browser). It never hosts chat or inbox screens, adds no HTTP endpoint to any server process, and stores no password or message text in browser storage."
   - Repository Layout: add `- `client/`: `Nx.Socket`` and `- `wasm/`: `Nx.Admin`, `Nx.Admin.Core`` to the list; change `app/` to `Nx.{Shell,Desktop,Android,iOS}`; change the tests line to `client/Nx.Socket.Tests`, `app/Nx.UI.Tests`, `wasm/Nx.Admin.Tests`.
6. In `.agents/skills/**`, replace every `app/Nx.Socket` with `client/Nx.Socket` and every `tests/app/Nx.Socket.Tests` with `tests/client/Nx.Socket.Tests`. Where a skill says "no Browser/WASM head", reword to "the chat client has no Browser/WASM head; the admin portal under `wasm/` is Blazor WebAssembly". Change nothing else in the skills.

## Constraints

- Pure move: no C# source line changes except paths in project and solution files (`do-not-do`, `review-gates`).
- Use `git mv` so history follows the files; do not delete and re-add.
- Before the final push run `git fetch origin master && git merge --no-edit origin/master`. If the merge brings new files under `app/Nx.Socket/` or `tests/app/Nx.Socket.Tests/`, move them too.
- Wrong fix: leaving a copy or a shim project at `app/Nx.Socket`. There must be exactly one `Nx.Socket.csproj`.
- Do not create anything under `wasm/` in this prompt.
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue, not an ad-hoc change.

## Definition of done

- [ ] `git ls-files app/Nx.Socket tests/app/Nx.Socket.Tests` prints nothing.
- [ ] `git grep -n -E "app[/\\\\]+Nx\.Socket" -- . ":!docs/execution"` prints nothing.
- [ ] `git grep -n "no Browser WASM head" -- AGENTS.md` prints only the reworded Clients line ("the chat client has no Browser WASM head").
- [ ] `git diff origin/master --stat -- "*.cs"` shows only renames (0 insertions, 0 deletions), apart from an architecture-test path string if Task 4 applied.
- [ ] All `Verification` commands exit `0` with `0 Warning(s), 0 Error(s)` and every test project prints `Passed!`.

## Verification

```pwsh
dotnet build client/Nx.Socket/Nx.Socket.csproj -c Release
dotnet build app/Nx.Shell/Nx.Shell.csproj -c Release
dotnet test tests/client/Nx.Socket.Tests/Nx.Socket.Tests.csproj -c Release --verbosity minimal
dotnet test tests/app/Nx.UI.Tests/Nx.UI.Tests.csproj -c Release --verbosity minimal
dotnet test tests/server/Nx.Host.Tests/Nx.Host.Tests.csproj -c Release --verbosity minimal
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
```

## Out of scope

- Any project under `wasm/` (prompt 28).
- Moving `Nx.UI.*` or `Nx.Shell`.
- New socket client methods.
