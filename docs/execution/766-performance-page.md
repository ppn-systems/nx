# 766 — A page in the settings that measures how smooth the app runs

> **Type:** feat
> **Scope:** `ui`
> **Depends on:** 763, 765 and 767 (merged). In parallel: 810 (`ui/Nx.UI.Storage/LocalStore`, `StoredMessage`, send and reaction services) and 809 (`ChannelFriendInviteSessionService`); keep out of their files and tests. 768 also adds texts to the resx files and `LocalizationService.Strings.cs`: whichever merges second merges master first. 771 owns `RoomOpener`, the timeline and `WorkspaceLoader`
> **Declared paths:**
> - `ui/Nx.UI.Core/Models/SettingsSection.cs`, `ui/Nx.UI.Core/Resources/Strings*.resx`, `ui/Nx.UI.Core/Localization/LocalizationService.Strings.cs`
> - `ui/Nx.UI.ViewModels/Settings/**`, `ui/Nx.UI.ViewModels/Performance/**` (new), `ui/Nx.UI.ViewModels/Shell/AppShellViewModel*.cs`
> - `ui/Nx.UI.Components/Performance/**` (new), `ui/Nx.UI.Components/Views/Settings/**`, `ui/Nx.UI.Components/Views/SettingsModalView.axaml`, `ui/Nx.UI.Components/Views/AppShellView.axaml.cs`, `ui/Nx.UI.Components/Themes/Icons.axaml`
> - `app/Nx.Shell/ShellApplication.cs`
> - `tests/app/Nx.UI.Tests/**`

## Context

The owner finds the app not smooth on some phones. All numbers so far come from a headless run with software drawing, so nobody knows which phone lags, or where. A member starts a measurement, uses the app as usual, comes back and copies the numbers for the owner. D17 applies: numbers only, and nothing is sent.

## Findings

Read at `649e92f9`.

- The settings cover the workspace (`AppShellView.axaml:32`). A measurement must go on after the page is closed, or it would measure only itself.
- A list needs no hook. `ScrollViewer.ScrollChangedEvent` is a routed event, so one handler on the root view hears every list. The source tells which: `TimelineListBox` (`MessageListView.axaml:15`), `ConversationsListBox` (`ConversationListView.axaml:811`), or a view above it. `RowStackPanel` and `RowListBox` stay as they are.
- `TopLevel.RequestAnimationFrame` calls back once per frame. Asking for the next one in each callback gives the gap between frames on the UI thread. It also keeps the frame loop running, so it may only run during a measurement.
- Suspected: the callback runs before the layout of its own frame. Then the time a room needs ends at the callback after the one that follows its rows. Check it.
- An opened room is visible from outside `RoomOpener`: `ActiveRoomViewModel.ActiveRoomId` changes, or on a phone, for the room left last, only `Navigation.IsMobileConversationOpen` (`SectionSwitcher.OnConversationPicked`). `SelectAsync` changes both, one after the other: that is one opening. With `onScreen: false` (a customer's panels) only the room changes and no message list shows: that is none.
- `Room.MessagesLoading.IsShown` says that a room waits for the server. That time measures the network, not the phone.
- `PhoneDeviceNameHost.Name` holds maker and model on Android, and "iPhone (iOS 18.1)" on an iPhone: no name a person typed. It lives in `app/Nx.Shell`, so the shell hands it in. On a computer it is null, and the sign-in then uses `Environment.MachineName` (`ServerConnectionGateway.cs:200`), which can hold a person's name.
- On a computer the app counts as in front only while its main window is active (`AppForegroundBinder.IsInFront`), so the photo window or a file dialog ends a run there. Accepted: the page is for phones.
- `SplitViewsHeadlessTests` compares its table with every `SettingsSection`. `PhoneShellHeadlessTests` measures a list of sections written by hand; add the new one there.

## Tasks

1. A section "Hiệu năng" ("Performance" in English) in both settings menus, as the last section, for every member. Its page is a `KeptPart` like its neighbours. One sentence says what it does and that nothing is sent. Buttons: start, stop, copy.
2. Start empties the old numbers, closes the settings and measures. It stops by itself after 5 minutes, when the app leaves the front, and by the button. The numbers then stay in memory. They are dropped, and a running measurement stops, when the shown account changes, signs out or closes.
3. What is measured, from one clock (`TimeProvider`):
   - Gaps between frames, for `chats`, `messages`, `contacts` and `customers`, only where that list moved vertically since the frame before. A still screen would fill the median with frames that say nothing.
   - `other`: all other gaps, without median and percentile. This catches typing and changes of screen. Frames while the settings are open count nowhere.
   - `room`: from the opening until its messages are laid out. Its gaps count under `other`, in no list. An opening that showed the placeholder counts under `room_waited` instead. A room left before, without messages or without an answer is not counted.
4. For each list: number of frames, median, 95th and 99th percentile, worst, and how many over 25, 50, 100 and 700 ms. Not over 16.7: at 60 frames a second, half of all good frames pass that. For `other`: the worst and the last three counts. For `room` and `room_waited`: how many, median, worst. A median or percentile may be off by 1 ms up to 200 ms and by 5 % above; the worst and the counts are exact.
5. The page shows the numbers as they are when it opens and when the measurement stops. No live counter.
6. Copy puts plain text on the clipboard, one `key=value` per line, with the keys from one fixed list in the code, the same in both languages: the numbers above, `seconds`, `app` (`ClientBrand.BuildVersion`), `device`, `os` (`RuntimeInformation.OSDescription`) and `cores`. On a computer `device` is left out. The numbers do not depend on the language of the system.

## Constraints

- While nothing is measured there is no timer, no frame request, no scroll handler, no subscription to a workspace and no buffer. What is left is one check where the shell already runs.
- While it measures, our code allocates nothing for a frame: a fixed histogram for each list, one callback kept. The memory does not grow with the time.
- The recorder takes a closed set of names and numbers, never a string from the app. No text, name, id, address, file name or time of day reaches it, a log or a file (D17). Nothing is written to the preferences.
- Avalonia types stay in `ui/Nx.UI.Components`; the recorder and the view model are tested without a window.
- Plausible wrong results: `Environment.MachineName` as the device; a run that ends when the settings close; a workspace held after sign-out by a handler that was never removed.

## Definition of done

- [ ] Recorder, with given times: the median and percentiles are right within the limit of task 4, the worst and the counts exactly, also for gaps on a limit and over the end of the histogram; a still list adds nothing to its own numbers; after a warm-up, 40,000 frames allocate 0 bytes (`GC.GetAllocatedBytesForCurrentThread`).
- [ ] Headless: scrolling the message list, the chats, the contacts and the customers each counts under its own key and no other; an opened room counts once, also the same room again on a phone; a room that waits past the placeholder's delay counts only under `room_waited`; one opened for its panels, left early or failed counts nowhere.
- [ ] Headless: before the first start, and after each way of stopping (5 minutes with a fake clock, button, app not in front, account changed, sign-out, closed account), further render ticks and scrolls reach nothing of the measurement, and its timer and handlers are gone. The tests fail if one handler is left.
- [ ] The numbers are empty after a sign-out, a change of account and a closed account; they stay after the 5 minutes, the button and the app leaving the front. Frames while the settings are open add nothing.
- [ ] The copied text of a run in the Showcase, with rooms opened, has only keys of the fixed list. Every value is a number except `app`, `device` and `os`, and these equal `ClientBrand.BuildVersion` and what the test put in. The text is the same in both languages. On a computer the machine name is not in it.
- [ ] The page passes the tests of the settings on a phone (sizes, names for a screen reader); pictures at 360 and 1320 in both themes are in the PR.
- [ ] `Nx.UI.Tests` (in parts) and the architecture tests pass; a draft pull request with a green `CI gate`.

## Out of scope

- The steps of a start and the time to reconnect. Any change to `RoomOpener`, `WorkspaceLoader`, the lists or the mobile heads. Making anything faster.
