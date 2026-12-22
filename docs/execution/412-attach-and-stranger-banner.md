# 412 — A workspace ended while it loads never opens, and the stranger banner always shows

> **Type:** fix
> **Scope:** ui
> **Depends on:** none
> **Declared paths:**
> - `ui/Nx.UI.ViewModels/Shell/{AppShellViewModel,WorkspaceScope,WorkspaceScopeRegistry}.cs`
> - `ui/Nx.UI.ViewModels/Workspace/Rooms/{RoomPeerRelationshipViewModel,ActiveRoomViewModel}.cs`, `ui/Nx.UI.ViewModels/Workspace/WorkspaceViewModel.cs`: only what the banner needs
> - `tests/app/Nx.UI.Tests/**`

## Findings

- Verified (review of PR #533, reproduced there): `AppShellViewModel.AttachSessionAsync` awaits `workspace.InitializeAsync` and then activates the workspace without looking again. When the server ends the session during that await, the disposed workspace becomes the active one, the choose-server screen is hidden, no notice is shown and signing out does nothing. When a second attach of the same account finishes first, the first one then activates its disposed workspace.
- Verified: `WorkspaceScopeRegistry` already has the question the fix needs, `IsAttached(scope)`.
- Hypothesis: the callers that attach (`RestoreLastSessionAsync` and the privacy gate) treat a returned attach as success, so they may need to learn that it did not happen.
- Verified (same review, headless): when a chat with a stranger is opened from a group, `ShowStrangerBanner` is `true` in the view model while the banner stays invisible. `Relationship.Refresh()` runs when `IsDirectRoom` still describes the previous room, and nothing raises the property again after that. The existing tests read only the view model.
- Verified (same review): no test covers the rule that no toast is shown while the user chooses a server; removing `!_isChoosingServer()` from `ShellToastRouter` leaves every test green.

## Tasks

1. After the await, an attach whose scope is no longer attached, or whose shell is disposed, activates nothing and leaves what the ending or the second attach has set. Follow the result through every caller. Also look at a throwing `InitializeAsync`: no half-attached scope may stay behind.
2. Make the banner follow both things it depends on, whichever changes last. Prefer a cause-based notification to a second `Refresh()` call.
3. Add the missing case to the toast tests.

## Constraints

- Prompt 387 changes `ActiveRoomViewModel.cs` and `WorkspaceViewModel.cs` in a pull request that merges soon: keep the change there small and merge `master` before you open yours.

## Definition of done

- [ ] Tests for: session ended during the load, second attach first, shell disposed during the load, a load that throws. Each fails without its fix.
- [ ] The banner test asserts on the view, from a group and from an omnichannel conversation, and fails on `master`.
- [ ] The toast test fails when the choosing rule is removed.
- [ ] Every `Verification` command exits `0` with `0 Warning(s), 0 Error(s)`.

## Verification

```pwsh
dotnet build app/Nx.Desktop/Nx.Desktop.csproj -c Release
dotnet test tests/app/Nx.UI.Tests/Nx.UI.Tests.csproj -c Release --verbosity minimal
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
```

## Out of scope

- The composer (prompt 411).
