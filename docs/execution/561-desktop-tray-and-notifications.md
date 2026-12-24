# 561 — The desktop app can stay in the tray and says when something arrived

> **Type:** feat (client, desktop)
> **Scope:** `app/Nx.Desktop`, `app/Nx.Shell`, `Nx.UI.Core`, `Nx.UI.ViewModels`, one settings switch
> **Depends on:** 553, 555, 556 and 562 (merged). Prompts 560 (PR 731) and 565 (PR 734) are open and touch the same shell files; see Constraints.
> **Declared paths:**
> - `Directory.Packages.props`
> - `app/Nx.Desktop/Nx.Desktop.csproj`
> - `app/Nx.Desktop/Program.cs`
> - `app/Nx.Desktop/Notifications/` (new)
> - `app/Nx.Shell/ShellApplication.cs`
> - `app/Nx.Shell/Platform/` (new files only)
> - `ui/Nx.UI.Core/Abstractions/IDesktopNotifier.cs` (new)
> - `ui/Nx.UI.Core/Models/UserPreferences.cs`
> - `ui/Nx.UI.Core/Resources/Strings.resx`
> - `ui/Nx.UI.Core/Resources/Strings.en.resx`
> - `ui/Nx.UI.Core/Localization/LocalizationService.Strings.cs`
> - `ui/Nx.UI.ViewModels/Settings/SettingsViewModel.cs`
> - `ui/Nx.UI.ViewModels/Shell/` (existing files too: `AppShellViewModel.cs`, `ShellToastRouter.cs`)
> - `ui/Nx.UI.ViewModels/Workspace/WorkspaceViewModel*.cs` (only to read a room's section)
> - `ui/Nx.UI.Components/Views/Settings/GeneralSettingsView.axaml`
> - `tests/app/Nx.UI.Tests/`
> - `tests/architecture/Nx.Architecture.Tests/DeadCodeGuardTests.cs` (only for an entry, with its reason, for a member that only the operating system calls)
> - `docs/execution/561-desktop-tray-and-notifications.md`

## Findings (line numbers of master 815a1154 with 553 at f8f5dc6a; master is now 4b048414, so find the names again)

Repository:

1. Closing the window ends the app. `ShellApplication` creates the main window and sets `QuitRequested` to `desktop.Shutdown()` (`ShellApplication.cs:138-151`), with no tray icon and no handler for closing. Once quit, a desktop gets nothing: `NullPushTokenSource` is its push source.
2. The only alert is the in-app toast. `ShellToastRouter.NotifyIncomingMessage` (`ShellToastRouter.cs:57`) drops it when notifications are off or the workspace is locked; `ShowMessageToast` (`:125`) names the sender and the room. `DesktopNotificationService` only beeps, on Windows (`DesktopNotificationService.cs:19-33`).
3. Its input is already filtered for mute and notify level (`RoomList.cs:616`, `IncomingNotificationPolicy.cs:30-49`). The app has no do-not-disturb of its own.
4. 553 gives `AppShellViewModel.IsAppInFront` (`AppShellViewModel.cs:243`), false for a hidden, minimised or inactive window. 562 added `AppShellViewModel.InView.cs`: which workspace is in view, from `IsAppInFront` and what covers the app.
5. Unread per account is `ConversationList.ScopePriorityBadgeCount`, copied to the server rail by `WorkspaceScopeRegistry.RebuildServerRail` and `RefreshRailBadges` (`WorkspaceScopeRegistry.cs:152,168-175`).
6. A phone push carries the title `Nx`, a fixed text per reason and ids only (`PushPayloadBuilder.cs:17,29-40`); no message text, sender or room name. 556 added the two customer texts.
7. Nothing stops a second instance: `Program.Main` starts Avalonia at once (`Program.cs:22`), and no mutex or lock exists under `app/` or `ui/`. A member who does not see a hidden app starts it again, onto the same session vault and local store.

Avalonia 12.1.6 (the version in `Directory.Packages.props`; not restored here, read in its source at tag `12.1.6`):

8. `TrayIcon` needs no package: icon, tooltip, `NativeMenu`, `IsVisible`. `Clicked` is not raised on macOS (`TrayIcon.cs:61`), where the item opens its menu (`trayicon.mm:69`). On Windows left click raises it and right click opens the menu (`TrayIconImpl.cs:208-212`), and the icon is added again after Explorer restarts (`:76`). There is no badge: unread is another icon.
9. On Linux the icon needs `org.kde.StatusNotifierWatcher` (`DBusTrayIconImpl.cs:71`), which some desktops lack, and `TrayIcon` does not report that. D11 lists no Linux desktop.
10. A closing window reports `ApplicationShutdown`, `OSShutdown` and `IsProgrammatic` (`WindowClosingEventArgs.cs:28-55`); a shutdown the system asks for is not programmatic (`ClassicDesktopStyleApplicationLifetime.cs:243`), so the reason decides. `Window.Hide` hides owned windows without closing them, and the photo viewer is one (`WorkspaceView.axaml.cs:221`): its view model would stay open and the next photo would not show. macOS reports a click on the Dock icon as `ActivationKind.Reopen` (`AvaloniaNativeApplicationPlatform.cs:76-80`).
11. Avalonia itself has no operating-system notification; `Controls.Notifications` draws inside the window.

`Avalonia.Labs.Notifications` 12.2.0 (MIT, by the Avalonia team, published 2026-11-26, needs Avalonia 12.1.0 or later and `Tmds.DBus.Protocol` 0.94.1; read at tag `12.2.0`):

12. `WithAppNotifications` registers nothing on macOS without a bundle identifier (`AppBuilderExtensions.cs:25-27`), or below Windows 10 build 17763 (`:34`). `NativeNotificationManager.Current` is then null. It does register a manager on Linux (`:41-44`).
13. On Windows it writes an application id and a COM activator for the user (`Windows/NativeNotificationManager.cs:61,77`) and removes the activator on exit (`:192`). The toast XML has no audio element (`Windows/NativeNotification.cs:96`), so Windows plays its own sound.
14. On macOS it asks for permission on the first `Show` (`Apple/AppleNativeNotificationManager.cs:96`). A click is matched only to a notification of the running process (`:68`). `CloseAll` removes only pending requests and forgets every notification (`:49-53`), so a delivered one stays on screen and its click is dropped; `Close` removes only the pending request (`:128-131`). Its delegate shows a banner also while the app is active, with no sound.
15. `Show` may be called again on one notification to update it (`INativeNotification.cs:35`); a completion carries `NotificationId` and `IsActivated` (`:76-84`).
16. It is a "Labs" package, without a stability promise. Its `net8.0` assembly (the one the desktop head gets) is marked `IsTrimmable`, not AOT compatible; it uses source-generated COM (no `ComImport`), which matters because `Nx.Desktop.csproj` sets `BuiltInComInteropSupport` to false. Its `Tmds.DBus.Protocol` version is the one Avalonia 12.1.6 already brings. The alternative is hand-written interop (Windows toast with a COM activator, and `UNUserNotificationCenter`), which is what the package already contains; use it only if the package cannot be made to build or publish without IL warnings, and then report `blocked` instead of writing it.

## Tasks

1. **Where it exists.** Tray and close-to-tray on Windows and macOS only. Linux and the phone heads behave as today.
2. **One instance.** Before Avalonia starts, the desktop head takes a per-user lock in `ClientStoragePaths.AppDataRootDirectory`. A second start asks the running one to show its window (a local named pipe, no network) and exits. A lock left by a crash does not block the next start. `--showcase` is not limited. The pipe is for the current user only (`PipeOptions.CurrentUserOnly`) and its name differs per user and per directory. A second start that gets no answer, because the first is still starting or is stuck, exits after a short bounded wait. The logic lives in `app/Nx.Shell/Platform`, takes the directory as a parameter and is testable.
3. **Tray.** An icon with the tooltip `Nx` and a menu with "open" and the existing quit label. It shows a second state (a dot drawn on the logo at run time, plus a tooltip that says there is something unread) while any attached account has a priority badge, the number the rail already shows. It follows sign-out and a language change. A click (Windows), "open", the Dock icon (macOS), a second start and a notification click all use one "bring to front": show, leave minimised state, activate, apply the idle lock first (`EvaluateIdleLock`). The signal for the badge is raised by the shell view model whenever the rail badges change, also when the last account leaves.
4. **Close to tray.** A persisted preference, off by default, with a switch in the General settings beside start-on-boot, shown only where there is a tray. When on, only a close the member asked of the main window hides it (reason `WindowClosing` and not programmatic). Hiding first closes the photo viewer through its view model. Quit from the tray or the rail, macOS Quit and a system shutdown still end the app.
5. **Notifications.** When the app is not in front and the platform has native notifications, an incoming candidate raises one instead of the toast and its beep. In front, or without native support, everything is as today: never both. The existing "notifications" switch turns both off. A locked workspace does not stop the native one, since it names nothing.
   - Title `Nx`, and one fixed text by the room's section: "Bạn có tin nhắn mới" / "You have a new message", or for a customer conversation "Khách hàng vừa gửi tin nhắn mới" / "A customer sent a new message" (the wording of 556's push). A room the account's list does not have counts as internal. The candidate carries no section today, and the account may not be the active one. No sender, room, organization, count or message text.
   - One notification object per conversation, shown again, at most once per minute per conversation (`TimeProvider`), so that a catch-up after a reconnect does not flood. Coming to the front removes what the platform allows by closing each notification (never `CloseAll`, Finding 14) and resets the limit.
   - Which account and room a notification stands for is kept in memory only; nothing of it goes into the tag or the launch arguments. It is kept after a clear too: a click may bring the app to the front before its activation arrives.
   - "In front" is the shell's `IsAppInFront`, not 562's `IsInView`: an app in front behind Settings shows its toast as today.
6. **Click.** Bring to front, then hand a room target (the account's organization, the room) to the open path of 555. Do not write a second one, and do not call the toast's open path. A click for an account that has since signed out follows 555's rule.
7. **Platform seam.** `IDesktopNotifier` in `Nx.UI.Core` (show or update, activated, clear). The rules of tasks 5 and 6 live in `Nx.UI.ViewModels/Shell`. The implementation over the package is a thin class in `app/Nx.Desktop/Notifications`, registered through a static host the head fills before the shell starts, like the other platform services. Catch and log a failing `Show` (no ids in the log); post the activation to the UI thread. In `Program.cs` call `WithAppNotifications` only on Windows and macOS, with `AppName` `Nx` and `ClearOnAppClose`.

The package is referenced by `app/Nx.Desktop` only: `Nx.Shell` is shared with the phone heads, and the package has Android and iOS assets of its own.

## Definition of done

Each in `Nx.UI.Tests`, with a fake notifier and `FakeTimeProvider`; no sleeps.

- [ ] Not in front: a candidate gives one notification with exactly the fixed title and text for an internal room and for a customer conversation, and no toast and no sound. None of sender, room title or message text appears.
- [ ] In front: a toast and no notification. No notifier: a toast, also when not in front.
- [ ] None for a muted room, or with notifications off; one while locked.
- [ ] Two candidates of one conversation within a minute show once; after a minute the same object is shown again; another conversation gets its own.
- [ ] A click opens that room of that account on a second organization, through 555's path, also after the app came to the front in between; while locked it waits for the unlock.
- [ ] A notification for an account that is not the active one takes its text from that account's room section.
- [ ] The close rule hides only for a member's close with the preference on and a tray present; a programmatic close and the owner, application and system shutdown reasons close. Hiding leaves no photo viewer open.
- [ ] A headless test: the tray's icon and tooltip change when a badge appears and go back when it is read or the account signs out; its menu texts follow the language.
- [ ] The switch round-trips through the preferences store and is not shown without a tray.
- [ ] Single instance: the second holder is refused and its request reaches the first; after release the next one gets the lock.
- [ ] Each new test fails when its change is reverted.
- [ ] `app/Nx.Desktop` builds with 0 warnings. Try `dotnet publish app/Nx.Desktop/Nx.Desktop.csproj -c Release -r linux-x64` and report its IL warnings, or why it could not run. CI publishes no client head, and a Linux publish trims the Windows and macOS code away, so it proves nothing about them.
- [ ] The PR text lists as **not tried, needs a real computer**: the tray icon, its two states and menu (Windows, macOS menu bar, light and dark); close, reopen, quit and shutdown; the Dock icon; a toast appearing, its sound, Focus Assist and macOS Focus holding it back, the permission question, the macOS notification being silent, the Windows sound playing even with the app's sound switch off, a second notification of a conversation alerting again, and a click bringing the window to the front (Windows may only flash the taskbar); a click with the window hidden; content protection after hide and show; a Native AOT build on Windows and macOS; macOS notifications from an app bundle.

## Constraints

- D17: a notification and the tray hold no message text and no personal data.
- D3: the second-start signal is a local pipe; add no listener on the network.
- D11: rules stay out of the desktop head; both resx files together.
- Do-not-disturb is the operating system's. Add no setting or timer for it, and no other new setting than close-to-tray.
- No packet, server or phone-head change.
- The plausible wrong fixes: cancelling every close (the app then blocks a system shutdown), showing toast and notification together, registering notifications on Linux, and reusing the toast's sender and room texts.
- Shared files with 560 (PR 731) and 565 (PR 734): the resx files, `LocalizationService.Strings.cs` and `ui/Nx.UI.ViewModels/Shell/`. 565 adds `ShellToastRouter.NotifyDueReminder` with its fixed title `ToastReminderDueTitle`: when it is in `master` at your last merge, a due reminder follows task 5 too, with that text as its fixed text and outside the limit of one per minute, with a test. When it is not, leave it; the coordinator tells you. Keep edits there to the hooks, put new logic in new files, and after a merge of `master` keep both sides.

## Verification

`Nx.UI.Tests`, then `Nx.Architecture.Tests` as `AGENTS.md` says, then build `app/Nx.Desktop/Nx.Desktop.csproj`.

## Out of scope

Linux tray and notifications; packaging or signing a macOS app bundle (until there is one, macOS has the tray and the in-app toast only); taskbar flash, Dock badge and a count on the icon; reply from a notification; notifications for announcements or assignments that raise no message candidate; starting hidden at login; a sound switch for the operating system's own notification sound.
