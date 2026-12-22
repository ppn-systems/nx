# 390 — One command path for the portal screens

> **Type:** refactor
> **Scope:** wasm
> **Depends on:** none (391 runs in parallel on other pages; 389 edits the audit texts and the QR login warning, so merge `master` before the final push)
> **Declared paths:**
> - `wasm/Nx.Web.ViewModels/Screens/**`
> - `wasm/Nx.Web/Pages/{DataRequests,Audit,Channels,ChannelRouting}.razor`, `wasm/Nx.Web/Components/{AccessTokenDialog,QrLoginDialog,ChannelManagerDialog,GroupSenderRequestDialog}.razor`, `wasm/Nx.Web/Layout/MainLayout.razor`
> - `tests/wasm/Nx.Web.Tests/**`, except `PortalLimitGuardTests.cs` and files whose names start with `Organization` or `Role`, unless a member they use is removed here

## Context

The portal's screens repeat the same busy, send and error code, and some logic sits in pages where it cannot be tested.

## Findings

- Verified: the busy/try/transport-error/finally block is repeated in the sessions, roles, units, unit members, settings, routing, channel accounts and channel manager screens. `MemberDialogGate.SendAsync` already solves it for member dialogs, `LoadSequence.RunAsync` for loads.
- Verified: `DataRequests.razor` awaits `ListChannelAccountsAsync` in `OpenGroupSenderAsync` without catching a transport failure. It also holds the polling loop and the mapping of kind, status and size.
- Verified: `ChannelAccountsScreen` forwards every `QrLogin.Changed` to its own `Changed`, so the one-second countdown renders the whole channel page and the layout, while `QrLoginDialog` already subscribes by itself.
- Verified: `AccessTokenDialog.razor` and `ChannelRouting.razor` repeat limits as numbers.
- Verified: `OrganizationSettingsScreen.HasOpenDialog` has no reader; `LoadSequence.Latest` and `OrganizationUnitMembersScreen.SelectedCount` are read only by tests.
- Hypothesis: a cancelled call is treated as a network error in one screen and escapes in another. Check what the socket client throws.

## Tasks

1. Create one internal helper for a command (guard against a second start, busy flag, transport error, status to error key) and use it in every screen of the first finding and in `MemberDialogGate`. One rule for cancellation everywhere.
2. Move the logic of `DataRequests.razor` into its screen and handle the failed account list with the usual error text.
3. Forward only changes of the QR login that alter the channel page.
4. Bind the limits to the constants of the view models.
5. Remove the dead members above, and any other member of these files that only a test reads.
6. Tests: replace the scattered checks that audit actions have texts by one theory over all known actions and both languages. Delete tests that only assert layout, CSS or source text of a page. Keep every test that guards secrets, storage, permission or the QR code being cleared.

## Constraints

- No visible change except the error text of task 2.
- `AdminSession` stays as it is. No folder moves.
- Keep ids and `act-*` classes: the browser smoke test uses them.

## Definition of done

- [ ] A test proves that a countdown tick of the QR login does not raise `Changed` of the channel screen, and a phase change does.
- [ ] A test proves the error text when the account list fails on the data request page.
- [ ] The PR lists each deleted test with the reason or the test that still covers the rule.
- [ ] Every `Verification` command exits `0` with `0 Warning(s), 0 Error(s)`.

## Verification

```pwsh
dotnet build wasm/Nx.Web/Nx.Web.csproj -c Release
dotnet test tests/wasm/Nx.Web.Tests/Nx.Web.Tests.csproj -c Release --verbosity minimal
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
```

## Out of scope

- The pages of prompt 391, the server, and new features.
