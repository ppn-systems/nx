# 572 — A member sees where they are signed in and signs a device out

> **Type:** feat (chat app)
> **Scope:** a "signed-in devices" card in Settings, section Account and security
> **Depends on:** may start now. PR 742 (prompt 566) and PR 741 (568) edit the same two resx files, `LocalizationService.Strings.cs`, `WorkspaceViewModel.cs` and `SettingsViewModelTests.cs`; prompts 573 and 574 add strings too. Keep edits there additive and merge `origin/master` when asked.
> **Declared paths:**
> - `ui/Nx.UI.Core/Models/`
> - `ui/Nx.UI.Core/Abstractions/IAccountWorkspaceSession.cs`
> - `ui/Nx.UI.Core/Resources/Strings.resx`, `ui/Nx.UI.Core/Resources/Strings.en.resx`
> - `ui/Nx.UI.Core/Localization/LocalizationService.Strings.cs`
> - `ui/Nx.UI.ViewModels/Settings/`
> - `ui/Nx.UI.ViewModels/Workspace/WorkspaceViewModel.cs`
> - `ui/Nx.UI.ViewModels/Shell/AppShellViewModel.cs`
> - `ui/Nx.UI.Components/Views/Settings/`
> - `ui/Nx.UI.Showcase/`
> - `app/Nx.Shell/Services/Session/`
> - `tests/app/Nx.UI.Tests/`
> - `docs/execution/572-my-signed-in-devices.md`

## Findings (origin/master b7a881ab)

1. A member who loses a phone or stays signed in on a shared computer cannot see or end that session in the app. The portal has a page for it, but it turns away members without administration rights (`AdminSession.cs:501-509`). What is left is changing the password, or asking an administrator.
2. The server, the packets and the socket client exist and need no change: `IDeviceSessionSocketClient.ListMemberDeviceSessionsAsync` and `RevokeDeviceSessionAsync`, where `Guid.Empty` as the member means the caller. Revoking writes the audit row, stops the pushes and closes the connection of that device. Nothing under `ui/` or `app/` calls them.
3. A row carries id, device name, signed in at, last seen at and whether it is the current one. `last_seen_at` of an open connection is written about once a day, so it must not be shown as "online" or to the minute.
4. `AnnouncementsViewModel` shows how a settings list that belongs to one account is wired: `WorkspaceViewModel` owns it, and `AppShellViewModel.OnActiveWorkspaceChanged` hands it to `Settings` (`:802`).

## Tasks

1. Add a list and a revoke of the caller's own sessions to `IAccountWorkspaceSession`, with an app model in `Nx.UI.Core/Models`. Implement them in the shell session (use `SocketCallGuard.AnsweredAsync`, so offline and refused are answers and not exceptions) and in the Showcase. `SettingsViewModelTests` has a hand-written `IWorkspaceSession` that must follow.
2. A `DeviceSessionsViewModel` per account, owned by the workspace and handed to the settings as in finding 4, so that the rows and ids of one account can never reach another. It loads when Account and security is shown, also when the account changes while that section is open. The latest load wins. States: loading, error with retry, busy.
3. The current device comes first, with a "this device" badge and no sign-out button (the existing sign-out covers it). The others are ordered by last seen, newest first, with the date of sign-in and the date last active. An empty device name gets a neutral text.
4. Signing out one device asks first, inline in the row (precedent: the confirming state of `OmnichannelMergeViewModel`). `Ok` and `NotFound` remove the row. Anything else keeps it and says that it did not work.
5. "Sign out all other devices" asks first, then revokes the others one after the other with a pause, because the server limits the rate; the portal's sessions screen does the same (`RevokeSpacing`). Failed rows stay with an error, and the list is loaded again at the end. The button is there only when another device is.
6. One sentence tells the member that messages already stored on the other device stay there until the app is removed or its data is cleared. The app never deletes local data on sign-out (owner rule).

## Definition of done

- View-model tests: no revoke before the confirmation; the current session is never revoked, by either way; a failure keeps the row; `NotFound` removes it; a partial failure of "all others" shows what is left; the pause goes through `TimeProvider`; account switch and reopening during a load show no foreign row.
- A shell session test: list and revoke pass the caller marker and map all five fields; offline and refused give a status.
- Wiring tests that go through the real `AppShellViewModel` and the real settings view: opening the section loads the list, and the rows, the badge and the buttons are shown at desktop and at compact width.
- Each test fails without the line it covers.

## Constraints

No server, contract, socket or portal change. Device names and ids are never logged. Vietnamese is the default text, English follows; colours only from theme resources; touch targets as elsewhere in settings.

## Verification

Build and test `tests/app/Nx.UI.Tests`, build `app/Nx.Desktop`, then `tests/architecture/Nx.Architecture.Tests`.

## Out of scope

Better device names on phones, wiping the other device, a notice about new sign-ins, any administrator view.
