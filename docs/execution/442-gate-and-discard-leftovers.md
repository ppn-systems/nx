# 442 — A replaced held session frees the notice screen, and a cancelled discard waits before it retries

> **Type:** fix
> **Scope:** ui, app
> **Depends on:** PR #578 (merged)
> **Declared paths:**
> - `ui/Nx.UI.ViewModels/Shell/PrivacyGateCoordinator.cs`, `ui/Nx.UI.ViewModels/Shell/PrivacyNoticeGateViewModel.cs`
> - `app/Nx.Android/Push/AndroidFcmTokenSource.cs`
> - `tests/app/Nx.UI.Tests/Shell/**`

## Findings

Read in the code after PR #578 was merged; start with a failing test for the first.

- `PrivacyGateCoordinator.HoldAsync` replaces a held session and discards the old one, but the gate keeps showing the old account. The new session's evaluation waits in `WaitForOwnGateAsync` until the gate is hidden, and nothing hides it: accepting does nothing once the old client is released. Since PR #578, `ShowChecking` does not take the gate over either while the old client still exists. The member can only leave by signing out, which signs the new session out.
- It needs a session restored or signed in while another one is held, for example a sign-in made while the start-up restore still runs. `RestoreReplacingAHeldSignIn_ReleasesTheSignIn` covers the release of the session but not the screen.
- `AndroidFcmTokenSource.RetryDiscardAsync` lets an `OperationCanceledException` leave the loop. `finally` then starts a new loop at once, without the backoff. A Firebase task that ends as cancelled would make it spin.

## Tasks

1. When a held session is replaced or discarded, a gate that shows its account stops doing so, and the new session's notice (or its checking screen) appears without any action. A gate that shows a required notice of an attached, living session stays, as PR #578 decided. An acknowledgement in flight for the old account must not clear the new one's gate.
2. A cancelled attempt of the discard counts as a failed one and waits like it. The loop still ends when nothing is pending.

## Definition of done

- [ ] A test for a restore that replaces a held sign-in, and one for a sign-in that replaces a held restore, connected and not connected: the new account's notice can be accepted and its workspace opens. They fail without the change.
- [ ] The existing tests of `HeldSessionOwnershipTests` and of the gate stay as they are.
- [ ] The Android change is compiled as far as this environment can; say what was not run.
- [ ] Every `Verification` command exits `0`.

## Verification

```bash
dotnet build app/Nx.Desktop/Nx.Desktop.csproj -c Release
dotnet test tests/app/Nx.UI.Tests/Nx.UI.Tests.csproj -c Release --verbosity minimal
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
```

## Out of scope

- iOS, push registration, the session lifecycle, the texts of the notice.
