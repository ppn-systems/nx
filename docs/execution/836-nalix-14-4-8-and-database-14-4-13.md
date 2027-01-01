# 836 — Use Nalix 14.4.8 and Nalix.Database 14.4.13

> **Type:** chore
> **Scope:** Nalix packages
> **Depends on:** nothing. In parallel: 829 (`ui/Nx.UI.Storage/LocalStore/`), 831 (`wasm/`), 835 (updates in the app).
> **Declared paths:**
> - `Directory.Packages.props`: only the versions of the `Nalix.*` packages
> - `app/Nx.Desktop/Windows.x86.Suppressions.xml`: only the version in its comment
> - `server/`, `contracts/`, `satellites/`, `socket/`, `ui/`, `app/`, `wasm/`: only where the new version breaks the build
> - `tests/`: only where the new version changes what a test observes

## Context

The owner asks for both versions. Nothing of the features of Nx changes.

## Findings

Read in the sources of Nalix 14.4.8 against the commit before; nothing was built here. NuGet serves all nine packages.

- The eight core packages: encryption with ChaCha20 handles four blocks at a time on ARM64 and on x86 without AVX2, and takes the plain path where vectors run in software (the browser, Android). The bytes are the same.
- `Nalix.Database`: a rescue now keeps the intact rows behind a damaged page; a damaged key vault is repaired from a copy; a leftover file held by another process no longer stops an opening; folder entries are flushed; reads over the memory budget need about half the peak. The timers for a flush and a checkpoint now run in a plain data source, but only when their interval is set or the log is `Buffered`. `StoreEngine` sets neither, so the store keeps deciding itself.

## Decided

1. The eight core packages move together to 14.4.8, `Nalix.Database` to 14.4.13. `WireProtocol.Version` stays.
2. No change of `StoreEngine`, `StoreOpener` or the other files of the store: 829 works there. What could become simpler is one line each in the pull request.
3. A test that pinned a limit of the old engine, such as the rows a rescue loses behind a damaged page or the error of a damaged vault, is changed to what the engine does now and still proves that no draft is lost silently. Name each one. It is never deleted or loosened for this.
4. The engine itself is not tested or measured again.

## Tasks

1. Raise the versions. Repair a new diagnostic in the code; do not suppress it.
2. Run the verification, one project after another.
3. Start `ci.yml` and `ios.yml` by hand on the final head: the Windows installer, the 32-bit build, the Android emulator and the simulator must pass.

## Constraints

- D1, D2, D5, D6. The golden wire files do not change.
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue, not an ad-hoc change.

## Definition of done

- [ ] `git grep -nE "14\.4\.(7|12)" -- . ':!docs/execution'` finds only the sentence in `PipelineEscapeWebSocketTests.cs` about what was seen in that version.
- [ ] All tests of the verification pass, and both hand-started runs are green.

## Verification

```bash
dotnet test tests/contracts/Nx.Contracts.Tests/Nx.Contracts.Tests.csproj -c Release
dotnet test tests/socket/Nx.Socket.Tests/Nx.Socket.Tests.csproj -c Release
dotnet test tests/server/Nx.Host.Tests/Nx.Host.Tests.csproj -c Release --filter "Category!=Integration"
dotnet test tests/app/Nx.UI.Tests/Nx.UI.Tests.csproj -c Release
dotnet test tests/wasm/Nx.Web.Tests/Nx.Web.Tests.csproj -c Release
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release
```

Then the AOT publish of the Host.

## Out of scope

Using the new functions of `Nalix.Database` (list and drop damaged pages, rescue of commits behind damage, its timers).
