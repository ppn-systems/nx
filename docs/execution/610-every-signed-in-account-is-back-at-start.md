# 610 — Every signed-in account is back when the app starts

> **Type:** fix (chat app)
> **Scope:** the start of the app for a user who is signed in to several organizations
> **Depends on:** 608 (PR 785), merged. Start from `origin/master`.
> **Declared paths:**
> - `ui/Nx.UI.ViewModels/Shell/`
> - `ui/Nx.UI.ViewModels/Settings/` (only the preference of Decided 2)
> - `ui/Nx.UI.Core/Abstractions/ISessionRestoreGateway.cs`, `ui/Nx.UI.Core/Models/UserPreferences.cs` and where preferences are read and written
> - `app/Nx.Shell/Services/Connection/`, `app/Nx.Shell/Platform/FileSessionTokenVault.cs`, `app/Nx.Shell/ShellApplication.cs`
> - `socket/Nx.Socket.Sessions/` (only `ISessionTokenVault` and `InMemorySessionTokenVault`)
> - `tests/app/Nx.UI.Tests/`, `tests/socket/Nx.Socket.Sessions.Tests/`
> - `docs/execution/610-every-signed-in-account-is-back-at-start.md`

## Findings

1. The vault stores one entry per account, and the app holds several accounts at once. `AppShellViewModel.RestoreLastSessionAsync` restores one: `ISessionTokenVault.ReadMostRecentAsync`. After a restart the others are missing from the rail and show no unread count and no desktop alert, though they were never signed out. Only a tapped push brings one back (`RestoreSessionAsync`).
2. `SessionVaultEntry.LastUsedAtUnixMs` is written at every resume (`SessionLifecycle`), not when the user looks at an account. With several accounts connected, the "most recent" one is the last that reconnected.
3. `AttachSessionAsync` always takes the screen: it sets `ActiveWorkspace`, closes the choose-server screen, changes the lock, records activity and the last sign-in.
4. The privacy gate holds a single session. `PrivacyGateCoordinator.HoldAsync` discards the one it replaces, and `DiscardAsync` **signs it out**. Restoring several accounts through `AttachOrHoldRestoredAsync` one after the other would sign accounts out.

## Decided

1. At start every stored account is restored. The one shown last comes first and is on screen as fast as today; nothing waits for the others.
2. Which account was shown last is remembered when the user switches to it or signs in, as its scope key, in the preferences. It is not an e-mail, and it is kept whatever "remember last sign-in" says, because it only orders accounts that are stored anyway. Signing out of the account removes it. Without it, or when it matches no entry, the most recently used entry comes first, as today.
3. The others follow one at a time, in the background: they appear in the rail with their unread counts and alerts, and change nothing else. The shown account, an open dialog, the choose-server screen, the lock, the idle time and the last sign-in stay as they are. If the first account could not be restored, the next one that can takes the screen, as long as the user has not signed in to something meanwhile.
4. An account that needs its temporary password changed or its privacy notice confirmed does not take the hold from another one and is never signed out by the restore. Such accounts come after all the others, one at a time, each when no session is held and no gate is up. If the user is on the choose-server screen or the workspace is locked, they wait for that to end. A sign-out (on a gate screen or of the shown account) that leaves no account to stand behind the choose-server screen is the exception: the next waiting one is served at once, and the one after it when that is declined too.
5. A user who signs in to, or signs out of, an account while the restore runs wins: the stored session of that account is not attached over it, and an explicit sign-out of the shown account does not stop the others from coming.
6. An entry that cannot be restored (key no longer pinned, local store unreadable) does not stop the next one. An unreadable vault behaves as today. An account whose session the server had ended is named by the notice of 608.
7. A tapped push still waits only for the first account, and an account restored in the background serves a waiting target of its organization.
8. Closing the app or disposing the shell while the restore runs releases every session exactly once and signs nothing out.

## Definition of done

- Tests through the real shell and the real privacy gate: three accounts, shown one first and the others only in the rail; the choice after switching, after a sign-out and without a stored choice; a background attach while the choose-server screen, a dialog and the lock are up; two accounts that need a password or notice, none signed out; a sign-in and a sign-out in the middle; a failing entry in the middle; the first one failing; a push target for a background account; disposal in the middle.
- Vault tests for both implementations: the list of entries, its order, an unreadable file.
- Gateway test with a real `FileSessionTokenVault` holding three entries: none is deleted, each is connected once.

## Constraints

- Nothing new goes on disk except the scope key of Decided 2. No token, e-mail or name in a log.
- `AttachSessionAsync` keeps its ownership rule: from that call on the shell owns the session. Prefer one attach path with an explicit "takes the screen" choice over a second copy of it.
- `ReadMostRecentAsync` goes away if nothing uses it afterwards.
- A comment inside a multi-line expression, between arguments, or between a signature and its body fails IDE0055 on Windows. Tests with background work use `SingleThreadFact` and waits of 30 s.

## Verification

`dotnet test` on `tests/app/Nx.UI.Tests`, `tests/socket/Nx.Socket.Sessions.Tests` and `tests/architecture/Nx.Architecture.Tests`; `dotnet build` of `app/Nx.Desktop`. Say in the PR how long the first account takes to appear with one and with five stored accounts (a test with a slow second account is enough proof that it does not wait).

## Out of scope

- A screen to manage stored accounts, a limit on their number, forgetting a pinned server.
