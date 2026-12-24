# 555 — Tapping a phone notification opens its room, or the announcements

> **Type:** feat (client)
> **Scope:** `app/Nx.Android`, `app/Nx.iOS`, `app/Nx.Shell`, `Nx.UI.ViewModels`, `Nx.Socket.Sessions`
> **Depends on:** nothing; 553 is merged
> **Declared paths:**
> - `app/Nx.Android/MainActivity.cs`
> - `app/Nx.Android/Push/`
> - `app/Nx.iOS/AppDelegate.cs`
> - `app/Nx.iOS/Push/`
> - `app/Nx.Shell/Push/`
> - `app/Nx.Shell/ShellApplication.cs`
> - `app/Nx.Shell/Services/Connection/ServerConnectionGateway.cs`
> - `app/Nx.Shell/Platform/FileSessionTokenVault.cs`
> - `socket/Nx.Socket.Sessions/Abstractions/ISessionTokenVault.cs`
> - `socket/Nx.Socket.Sessions/InMemorySessionTokenVault.cs`
> - `ui/Nx.UI.Core/Abstractions/ISessionRestoreGateway.cs`
> - `ui/Nx.UI.ViewModels/Shell/` (not `ShellToastRouter.cs`, not `NotificationToastViewModel.cs`)
> - `ui/Nx.UI.ViewModels/Workspace/WorkspaceViewModel.cs`, and new `WorkspaceViewModel.*.cs` files beside it
> - `tests/app/Nx.UI.Tests/`
> - `tests/socket/Nx.Socket.Sessions.Tests/`
> - `tests/architecture/Nx.Architecture.Tests/DeadCodeGuardTests.cs` (only for an entry, with its reason, for a member that only the operating system calls)
> - `docs/deploy/push-providers.md`
> - `docs/execution/555-notification-tap-opens-room.md`

## Findings (master 9dffd7c5)

1. A push names what it is about and never a member: `PushPayloadBuilder.Build` sends `v` = `1`, `kind` = `chat` or `announcement`, `organization`, and for chat `room`, `seq`, `reason`. Android gets them as FCM data beside a notification block (`FcmSender.BuildBody`); iOS registers a native APNs token (`IosApnsTokenSource.Provider`) and gets them as top-level keys of the payload (`ApnsSender.BuildBody`).
2. Android drops them. `MainActivity` (`MainActivity.cs:19-23`) declares no launch mode and reads no intent. The server's pushes carry a notification block, so in the background the system shows them and a tap starts the launcher activity with the data as string extras (documented FCM behaviour, not checkable here). The local notification for data-only pushes (`MessagingService.cs:87-91`) uses the bare launch intent with request code 0.
3. iOS drops them: nothing sets `UNUserNotificationCenter.Current.Delegate` (`AppDelegate.cs:40-51`).
4. A cold start restores only the most recently used account (`ShellApplication.cs:118`, `AppShellViewModel.cs:392`, `ServerConnectionGateway.cs:259`). Other accounts keep their stored token and their push registration, so their pushes arrive for an account that is not attached. `ISessionTokenVault` cannot be read by organization; `SessionVaultEntry.OrganizationId` is there.
5. Two traps in attaching an account: `AttachSessionAsync` ends with `IsWorkspaceLocked = false` (`AppShellViewModel.cs:371`), and `PrivacyGateCoordinator.HoldAsync` signs out the session it held before (`PrivacyGateCoordinator.cs:172-180`).
6. The toast's open path is not enough to reuse. `NotificationToastViewModel.OpenAsync` changes no section, so from Contacts, Me or the customer inbox the room does not show (`WorkspaceView.axaml.cs:255-272`). `RoomOpener.SelectAsync` returns without a word for a room the list does not have yet (`RoomOpener.cs:75-79`), and opening the room that is already open replaces the composer text with the stored draft or nothing (`ComposerDrafts.Restore`). From a cold start the list may still be the local one (`WorkspaceLoader.cs:84`).

## Tasks

1. **Shared target, thin heads.** In `Nx.UI.ViewModels/Shell`: a `PushTarget` with two cases (a room of an organization; the announcements of an organization), one parser from key/value lookup to it, and one method of `AppShellViewModel` that opens it. A later target (customer conversations, prompt 556) is one new case and one new branch there and nothing in a head; say so in the summary of `PushTarget`. The parser is fail-closed: wrong `v`, unknown `kind`, a missing, malformed or empty id gives no target. A head hands over every string value it received, never a list of key names, so that a later key needs no head change. In `app/Nx.Shell/Push`: what a head calls with the raw values, which keeps the newest target until the shell connects, then delivers it on the UI thread; testable without process-wide state. `ShellApplication` connects it.
2. **One pending target**, in memory only. A newer tap replaces it. It is dropped 10 minutes after the tap (`TimeProvider`), and by an explicit sign-out, also one from the privacy notice. It waits, and is tried again when the cause ends, while any of these holds:
   - the start-up restore has not finished;
   - the workspace is locked. Apply the idle lock first (`EvaluateIdleLock`), so that a resume after the timeout does not show a room and lock afterwards;
   - the privacy notice blocks, or a session is held for it;
   - no account of that organization is attached and loaded (signed out: it waits for the sign-in).
3. **Another organization.** `ISessionRestoreGateway.RestoreSessionAsync(Guid organizationId)`, backed by `ISessionTokenVault.ReadMostRecentOfOrganizationAsync`, restores the most recently used stored account of that organization, with the same pinned-key rule as the start-up restore, and attaches it through the same entry the start-up restore uses (`PrivacyGateCoordinator.AttachOrHoldRestoredAsync`), so that whatever holds an account there (the privacy notice; prompt 560's password screen) holds it here too, and the target waits. Ask at most once per target, only when no account of that organization is attached, never while locked or while a session is held, and only after the start-up restore ended, so that one stored session is never restored twice. A vault that cannot be read now signs nobody out and leaves the target waiting.
4. **Open a room.** Among attached accounts of the organization take the active one if it has the room, else one that has it. Activate it, close Settings, the profile and the photo viewer, leave the choose-server screen, show the section the room belongs to and open it, without opening or marking read any other room on the way. A room that is already open is only brought on screen; the composer keeps its text.
   A room the account's list does not have is never requested from the server: show the conversation list at once, and open the room if it appears within 30 seconds, unless the member has meanwhile opened a room, changed account or tapped again.
5. **Announcements.** Activate the account and open Settings on the announcements section, its detail visible on the phone layout, and ask the list again.
6. **Android.** `LaunchMode.SingleTop`. Read the extras in `OnCreate` and in `OnNewIntent` (call the base). Do not act on an intent that is being replayed: a re-created activity (`savedInstanceState` not null) or a start from recent apps (`ActivityFlags.LaunchedFromHistory`); remove the extras once taken. The data-only notification puts the data on its intent and uses a request code per organization and room, so that one notification does not overwrite another's target.
7. **iOS.** A `UNUserNotificationCenter` delegate, set before launch finishes and kept referenced. Only the default action (a tap) hands over the values; the completion handler is always called. Add no `willPresent`: a push in the foreground keeps showing nothing.
8. **Docs.** In `docs/deploy/push-providers.md` (Vietnamese) say what a tap does and add a device checklist for both platforms: cold start, background, locked, signed out, a second organization, an announcement.

## Definition of done

Each in `Nx.UI.Tests` unless named; views and waits are driven by `FakeTimeProvider` and signals, never a sleep.

- [ ] Parser: the two payload forms of Finding 1 give their targets; each rejection of task 1 gives none.
- [ ] What a head submits before the shell connects is delivered once, the newest only.
- [ ] Two organizations attached, compact layout, the active one on Contacts: a room target of the other activates it, shows Messages with that room open, and no other room is marked read.
- [ ] A target given while the start-up restore runs: for that organization, no restore by organization is asked; for a second organization, exactly one, and its room opens.
- [ ] Locked: no restore is asked, the workspace stays locked and the open room is unchanged; unlocking opens the target. The same after the idle timeout passed without a tick.
- [ ] A session held by the privacy notice is not signed out by a target of another organization; the target opens after the acknowledgement.
- [ ] No account and nothing stored: the target opens after the sign-in; not after 10 minutes, and not after an explicit sign-out.
- [ ] Unknown room: the list shows and no message load is asked for that id; it opens when the room arrives within 30 s, and does not once the member opened another room.
- [ ] A target for the open room keeps the composer text.
- [ ] An announcement target shows the announcements of the right account on the compact layout.
- [ ] `ReadMostRecentOfOrganizationAsync` returns the newest entry of that organization only, and nothing when there is none, in both vaults; the real gateway restores that account and removes an entry whose host is not pinned with the same key.
- [ ] Each new test fails when its change is reverted.
- [ ] The PR says that no test covers `app/Nx.Android` or `app/Nx.iOS`, that the CI Android job result is what it is, that the iOS head was not compiled (built only on manual dispatch), and that nothing was tried on a phone.

## Constraints

- D17: a push and a target carry ids only. Extras and `userInfo` are untrusted: any app can start the launcher activity. They may only open what the signed-in account already has (D9), and they are never logged.
- D11: heads reference `Nx.Shell` only and hold no rule about locks, accounts or rooms.
- No change to satellites, payload keys, packets or the server. No new visible text.
- The plausible wrong fix is to call the toast's open path from the heads with the ids: see Finding 6 and task 2.
- Prompts that may run in parallel: 553 (window state) also edits `ShellApplication.cs`, `MainActivity.cs` and `AppShellViewModel.cs`, and owns the toast router, the toast and read marking; 558 and 560 edit `AppShellViewModel.cs`; 558 and 559 edit `WorkspaceViewModel.cs`; 560 also edits the restore path of `ServerConnectionGateway.cs` and holds a restored account until its password is changed (if it merged first, a restore by organization must be held too). Put the new shell logic in new files and keep edits to shared files to the hooks.

## Verification

`Nx.Socket.Sessions.Tests`, `Nx.UI.Tests`, then `Nx.Architecture.Tests` as `AGENTS.md` says. The phone heads cannot be built in a cloud session.

## Out of scope

Customer and assignment pushes (556); desktop notifications; inline reply; clearing notifications from the tray; restoring every stored account at start; the same section and draft faults in the in-app toast; scrolling to the pushed message.
