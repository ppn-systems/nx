# 553 — A message is not counted as read while the app is not in front

> **Type:** fix (client)
> **Scope:** `ui/Nx.UI.ViewModels`, `app/Nx.Shell`, `app/Nx.Android`
> **Depends on:** none. Prompts 554 to 560 run at the same time. `AppShellViewModel` is also changed by 555, 558 and 560, `ShellApplication` and `MainActivity` by 555: add only the lines this prompt needs, and leave notification taps to 555. Whichever merges second rebases.
> **Declared paths:**
> - `ui/Nx.UI.ViewModels/Workspace/WorkspaceNavigationViewModel.cs`
> - `ui/Nx.UI.ViewModels/Workspace/Timeline/RoomReadMarker.cs`
> - `ui/Nx.UI.ViewModels/Shell/AppShellViewModel.cs`
> - `ui/Nx.UI.ViewModels/Shell/ShellToastRouter.cs`
> - `ui/Nx.UI.ViewModels/Shell/WorkspaceFactory.cs` (only if the value is set at creation, as the compact layout is)
> - `app/Nx.Shell/ShellApplication.cs`
> - `app/Nx.Shell/Platform/AppForegroundBinder.cs` (new)
> - `app/Nx.Android/MainActivity.cs`
> - `tests/app/Nx.UI.Tests/`
> - `docs/execution/553-desktop-window-state-and-read.md`

## Findings (master 9dffd7c5)

1. `RoomReadMarker.IsSeen` (`RoomReadMarker.cs:61-65`) asks for the open room, the end of the timeline, a chat section and, on a compact layout, the conversation screen. Nothing in `app/` or `ui/` reads whether the window is active, visible or minimised, or whether a phone app is in the background.
2. So a pushed message into the open room is counted as read on the device while nobody can see it: no unread (`TimelineRowIntake.cs:141-146`, `RoomList.cs:582` and `:619`). After a reconnect or a catch-up the same rule also tells the server, which can tell the sender (`RoomOpener.cs:204` and `:241`).
3. `ShellToastRouter.NotifyIncomingMessage` (`ShellToastRouter.cs:65-75`) has its own, weaker copy of the rule (open room and end of timeline). It also suppresses the toast while a phone shows the list or the details, or while Contacts or Me is shown, although `IsSeen` says the room is not seen there.
4. `RoomReadMarker` already re-evaluates on every `PropertyChanged` of `WorkspaceNavigationViewModel` (`RoomReadMarker.cs:44`), and `NoticeWhatIsSeen` marks a room that turns seen (`:111-125`).
5. A phone app in the background today keeps the rule true for as long as the OS lets the process and its connection run: `ShellApplication.cs:160-166` subscribes to no lifecycle event, and `MainActivity.OnResume`/`OnPause` (`MainActivity.cs:30-47`) only track the activity for file handoff.
6. Avalonia 12.1.6 (read in its source): `IActivatableLifetime`, from `Application.TryGetFeature`, reports `ActivationKind.Background` as `Deactivated` in Android `OnStop` and iOS `DidEnterBackground`, and as `Activated` on the way back. On Android it listens to an activity only from that activity's `OnResume`, so an activity that is created again (back and reopen, a font-size change) sends no `Activated` for its first start. Relying on the event alone would leave the app "in the background" for good.

## Decision: a visible window that is not active does not count as seen

The desktop app is in front only when its main window is visible, not minimised and active. Reasons: the client cannot tell whether an inactive window is covered; counting wrongly as read tells the sender something false and hides the message from its reader, while counting wrongly as unread costs one click, which marks it at once. The accepted cost: a window watched on a second screen while typing elsewhere keeps its messages unread until it is clicked. A focused photo viewer window or system file dialog also counts as not in front.

## Tasks

1. The shell holds "the app is in front" (true until a head says otherwise) and gives it to every attached workspace's `Navigation`, also to one attached later, as it does for the compact layout. `IsSeen` requires it. Coming back then marks the visible room through the existing transition; add no second path.
2. `ShellToastRouter` asks the workspace's `IsSeen` instead of its own copy. Its own checks for Settings, the choose-server screen and the scope stay.
3. Desktop: bind the main window in `ShellApplication` through the new binder. Follow all three of visible, minimised and active, and report again when the window has opened, so a window that opens without focus is not taken as in front.
4. Phones: the binder takes `IActivatableLifetime` and acts on `ActivationKind.Background` only. `MainActivity.OnResume` also reports "in front" to the running `ShellApplication` (finding 6). The window rule does not apply to phones.

Testing notes (Avalonia source): headless `Show`/`Activate` post `Activated` and `Hide` posts `Deactivated` (run the dispatcher jobs); setting `WindowState` raises the property change; a second window does not deactivate the first, so cover "visible but inactive" on the rule itself. Put the filter by kind where a test can call it with an `ActivatedEventArgs`, without a fake lifetime.

## Definition of done

- [ ] With the app not in front, a push into the open room (of a kind and level that notifies) at the end of the timeline raises `UnreadCount` to 1 and a notification candidate, and `MarkReadAsync` is not received; on coming back it is received exactly once with that room and sequence.
- [ ] The same holds after a reconnect that brings missed messages while not in front.
- [ ] On a compact layout: on the conversation screen, coming back marks the room; on the list, coming back marks nothing.
- [ ] A toast appears for the open room at the end of the timeline while not in front, and while Contacts is shown; none appears when in front and seen.
- [ ] A workspace attached while the app is not in front starts that way.
- [ ] Headless tests of the binder show: shown and active is in front; minimised, hidden and visible but inactive are not; restored and shown again are in front. A test shows that `Background` moves the state both ways and another kind does not.
- [ ] Each new test fails when its change is reverted.
- [ ] The PR's `Build Android head` job is green.
- [ ] The PR text states the decision on inactive windows, and that real focus and minimise behaviour (Windows, Linux window managers, macOS), Android and iOS lifecycle on a device, and whether the list still follows new messages in a minimised window were not checked.

## Constraints

- No new setting, string, timer, wire or storage change.
- Do not use `OnPause` or iOS resign-active for phones: a permission dialog or the notification shade would turn a visible conversation unread.
- Do not express "in front" as a change of section, scroll position or open room: coming back must find the screen as it was.
- Keep one rule: no second window-state check in the router or the timeline.

## Verification

`Nx.UI.Tests` and `Nx.Architecture.Tests` as `AGENTS.md` says. The Android head cannot be built in a cloud session; CI builds it. The iOS head does not change.

## Out of scope

- Tray, close to tray, taskbar flash, dock badge and native notifications (a later prompt).
- Removing a toast that is still shown when the app comes back.
- Found while reading, not fixed here: a push into a room that is seen is counted as read on the device, but no `MarkReadAsync` follows (`RoomReadMarker.cs:70` returns at zero unread).
- `IsSeen` still ignores the idle lock, the Settings and choose-server screens, and whether the workspace is the server being shown.
