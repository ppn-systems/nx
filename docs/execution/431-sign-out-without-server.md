# 431 — Signing out without a server leaves no sign-in and no push on the device

> **Type:** fix
> **Scope:** socket, app, ui
> **Depends on:** PR #566 (prompt 427) merged
> **Declared paths:**
> - `socket/Nx.Socket.Sessions/**`, `app/Nx.Shell/Push/**`, `app/Nx.Shell/Platform/**`, `app/Nx.Shell/Services/Session/**`
> - `ui/Nx.UI.ViewModels/Shell/PrivacyGateCoordinator.cs`, `PrivacyNoticeGateViewModel.cs`, `WorkspaceScopeRegistry.cs`
> - `ui/Nx.UI.Core/Abstractions/**`, the push token sources of `app/Nx.Android`, `app/Nx.iOS`, `app/Nx.Desktop`
> - `tests/app/Nx.UI.Tests/**`, the test project of `Nx.Socket.Sessions`, `tests/wasm/**` (only if the shared lifecycle changes a test double)

## Findings

Findings 1 to 4 were verified by reading; 5 was reproduced by the executor of prompt 427.

1. `SessionLifecycle.SignOutAsync` deletes the stored token last. A cancellation while it waits for the gate or for the send skips the deletion: the screen says signed out, and the next start signs the account in again.
2. The token is deleted by account (`SessionVaultKey`), not by session. When an older session of the same account signs out late, it deletes the token a newer sign-in has just stored.
3. When the server is not reached, the push registration stays active there, and notifications for the signed-out account keep arriving on this device. `PushRegistrationCoordinator.SignOutAsync` relies on the server invalidating devices by session, which happens only when the sign-out arrives. It also returns without clearing its stored device id when it is cancelled.
4. A session held by the privacy gate is not released when a later sign-in of the same account attaches directly.
5. A restored session that is not connected yet and has no local acknowledgement stays on "checking" for good: `ShowChecking` sets no scope key, so `EvaluateAsync` waits for the gate of another scope to close.

## Tasks

1. A sign-out chosen by the member always removes that session's own token from the device, whatever happens to the network, the time limit or the token given by the caller. It never removes a token that another session stored. Reading, comparing and deleting must hold against a sign-in at the same moment.
2. After a sign-out that did not reach the server, this device shows no notification for that account. Choose the means and give the reasons in the PR; consider that several accounts share one platform token, and that no credential of the signed-out account may stay on the device. If a platform cannot do it without a server, say which and why.
3. Fix findings 4 and 5.
4. The admin portal shares `SessionLifecycle`: its behaviour on sign-out must stay correct; read the `admin-portal` skill.

## Definition of done

- [ ] A test for each finding that fails without the change, including: offline, a send that never ends, a caller token cancelled at each wait, and a late sign-out next to a new sign-in of the same account.
- [ ] No token, account name or device id in a log.
- [ ] Every `Verification` command exits `0`; what could not be run for the mobile heads is named.

## Verification

```bash
dotnet build app/Nx.Desktop/Nx.Desktop.csproj -c Release
dotnet test tests/app/Nx.UI.Tests/Nx.UI.Tests.csproj -c Release --verbosity minimal
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
```

Also run the test projects that cover `socket/Nx.Socket.Sessions` and `wasm/`; name them in the PR.

## Out of scope

- The server side of push to ended sessions (prompt 432).
