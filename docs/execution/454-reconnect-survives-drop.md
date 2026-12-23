# 454 — A connection that drops during a resume never ends reconnecting

> **Type:** fix
> **Scope:** app, portal
> **Depends on:** nothing (PR #598 is on `master`)
> **Declared paths:**
> - `socket/Nx.Socket.Sessions/**`
> - `app/Nx.Shell/Services/Connection/**`
> - `wasm/Nx.Web.ViewModels/Session/**`, `wasm/Nx.Web.ViewModels/Screens/ChangePasswordScreen.cs`
> - `wasm/Nx.Web/Layout/ChangePasswordForm.razor`, `wasm/Nx.Web/Resources/Strings*.resx`
> - `tests/socket/Nx.Socket.Sessions.Tests/**`, `tests/app/Nx.UI.Tests/**`, `tests/wasm/Nx.Web.Tests/**`

## Findings

Read in the code, not reproduced; start with failing tests.

The socket client cancels a pending request when the connection drops, so the caller gets an `OperationCanceledException` that nobody asked for. PR #598 handles that for the sign-in (`SessionLifecycle.IsUnanswered`). Elsewhere it still reads as "stop":

- **App.** `SessionLifecycle.AttemptAsync` catches with `IsTransportFailure`, which leaves cancellations out. The exception reaches `RunLoopAsync`, whose `catch (OperationCanceledException)` means "stopped by sign-out, revocation or disposal". The loop ends, the state stays `Reconnecting`, and nothing starts it again until the app does. A drop during a resume is likely on a weak network, which is when the loop is needed.
- **Portal.** `SessionRestorer.RestoreLockedAsync` rethrows the cancellation and `ReconnectLoop.RunTrackedAsync` ends the loop in the same way; `AdminSession.StartAsync` restores through the same method. A later trigger may restart the loop; check which one, and what the page shows until then.
- **Discard after a device failure** (review note on PR #598). When a sign-in succeeds on the server and fails on the device, the gateway signs it out. `SignInAsync` had already overwritten the entry the vault held for that account, so an earlier sign-in of the same account is lost with it, also for a workspace that is open on it.
- **Portal `Conflict` text** (review note on PR #598). It says to sign in again, while `ChangePasswordForm.razor` has no way to leave. `PrivacyNoticeForm.razor` has a sign-out button.

## Tasks

1. A cancellation that the loop's own token did not ask for counts as an unanswered attempt, in the app and in the portal: the stored token stays and the next attempt follows after the usual backoff. A sign-out, a revocation and a disposal still end the loop at once. Look for other awaits in both loops and in both start paths that a drop can end the same way.
2. After a discarded sign-in, an earlier stored sign-in of that account is there again if the server still accepts it. Check first whether the server keeps the earlier device session after a second sign-in on the same device; if it does not, putting the entry back is useless: say so in the PR and leave this part out.
3. The portal's forced password change has a sign-out button, like the privacy notice form.

## Constraints

- A drop never counts as a rejected token and never deletes a stored sign-in.
- No attempt without backoff: a server that drops every connection must not cause a tight loop.
- No token and no exception text in a log or on the screen.
- What happens when the server rotated the token and only the reply was lost is a separate prompt. Change nothing on the server.

## Definition of done

- [ ] App: a test in which the connection drops while the resume request is pending; the next attempt restores the session. It fails on `master`.
- [ ] The same for the portal, for the loop and for the start of the page.
- [ ] Tests that sign-out, revocation and disposal during a pending resume still end the loop, with no later attempt.
- [ ] A test that repeated drops follow the backoff.
- [ ] A test for task 2, or the finding that makes it unnecessary.
- [ ] A test that the button signs the administrator out.
- [ ] Every `Verification` command exits `0`.

## Verification

```bash
dotnet build app/Nx.Desktop/Nx.Desktop.csproj -c Release
dotnet build wasm/Nx.Web/Nx.Web.csproj -c Release
dotnet test tests/socket/Nx.Socket.Sessions.Tests/Nx.Socket.Sessions.Tests.csproj -c Release --verbosity minimal
dotnet test tests/app/Nx.UI.Tests/Nx.UI.Tests.csproj -c Release --verbosity minimal
dotnet test tests/wasm/Nx.Web.Tests/Nx.Web.Tests.csproj -c Release --verbosity minimal
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
```

## Out of scope

- The server, the token rotation, the texts of the sign-in screen.
