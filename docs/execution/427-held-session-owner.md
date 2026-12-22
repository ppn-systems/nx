# 427 — A session held by the privacy notice is always released

> **Type:** fix
> **Scope:** ui
> **Depends on:** none
> **Declared paths:**
> - `ui/Nx.UI.ViewModels/Shell/PrivacyGateCoordinator.cs`, `AppShellViewModel.cs`, `WorkspaceScopeRegistry.cs`
> - `tests/app/Nx.UI.Tests/Shell/**`, `tests/app/Nx.UI.Tests/Fixtures/**`

## Findings

From the review of PR #558 (prompt 421), which settled the ownership of attached sessions. The first four are verified by reading; the fifth was reproduced by the reviewer. A session left behind keeps its connection and its token.

- `PrivacyGateCoordinator` holds the one session that waits for the notice in the field `_pendingGateSession`. `OnSignedInAsync` awaits `DiscardPendingGateSessionAsync`, which signs the earlier one out over the network, and then assigns the field. A second sign-in or a restore that ends in between is overwritten and never disposed. `AttachOrHoldRestoredAsync` assigns the field without looking at what it holds.
- `DisposeAsync` releases what is held at that moment. An evaluation that ends afterwards still puts its session into the field of a disposed coordinator.
- `DiscardPendingGateSessionAsync` clears the field before `SignOutAsync`. When that throws, the session is not disposed.
- No test covers the release in the two new `catch` blocks of prompt 421: with both `ReleaseAsync` calls removed all tests pass.
- An explicit sign-out does not end an attach of the same account that is still pending: with the old scope slow to close, the account signed out comes back on screen. No screen is known to reach this today.

## Tasks

1. One place takes a session into the hold and out of it. Whatever leaves it is attached or released, exactly once; what replaces another releases the other; a disposed coordinator releases at once what it is given.
2. A sign-out that fails or never ends does not keep a session from being disposed, nor a new sign-in from being shown its notice.
3. An explicit sign-out of an account invalidates its pending attach. A load that failed or a scope ended by the server does not.
4. Prefer removing states over adding flags: say in the PR what became simpler.

## Definition of done

- [ ] A test for each of the five findings, with counts of disposals and held tasks instead of delays; all but the fourth fail without the change, the fourth fails when a release is removed.
- [ ] Declining the notice still signs out on the server and shows the choose-server screen; accepting it still attaches.
- [ ] `OverlappingAttachTests`, `AttachSessionRaceTests`, `WorkspaceScopeLifecycleTests` and the privacy gate tests pass unchanged.
- [ ] Every `Verification` command exits `0`.

## Verification

```bash
dotnet build app/Nx.Desktop/Nx.Desktop.csproj -c Release
dotnet test tests/app/Nx.UI.Tests/Nx.UI.Tests.csproj -c Release --verbosity minimal
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
```

## Out of scope

- The content and version of the notice, when it is asked for, and everything inside a workspace.
