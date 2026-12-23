# 479 — Older messages can be read in every room, and a jump leaves no hidden gap

> **Type:** feat
> **Scope:** ui
> **Depends on:** 475 (on `master`)
> **Declared paths:**
> - `ui/Nx.UI.ViewModels/Workspace/Timeline/**`, `ui/Nx.UI.ViewModels/Workspace/State/**`, `ui/Nx.UI.ViewModels/Workspace/RoomStateCache.cs`, `ui/Nx.UI.ViewModels/Workspace/WorkspaceViewModel.cs`, `ui/Nx.UI.ViewModels/Workspace/Rooms/RoomOpener.cs`
> - `ui/Nx.UI.Components/Views/Timeline/**`
> - `ui/Nx.UI.Core/Abstractions/**`, `ui/Nx.UI.Core/Channels/**`, `ui/Nx.UI.Core/Models/**`
> - `ui/Nx.UI.Core/Resources/Strings*.resx`, `ui/Nx.UI.Core/Localization/LocalizationService.Strings.cs`
> - `ui/Nx.UI.Showcase/**`
> - `app/Nx.Shell/Services/**`
> - `tests/app/**`

Read the `avalonia-client`, `chat-rules` and `omnichannel` skills first.

## Findings

Read on `master`; reproduce 3, 4 and 5 with tests first.

1. **Internal rooms end at the newest 200 messages.** `RoomSyncSessionService.LoadMessagesAsync` brings `CachedMessageLimit` (200) rows. The history strip exists only for channel conversations (`ChannelHistoryPagingPolicy.Allows`), and nothing else in the client asks for older rows. The server and the socket client already serve them: `GetRoomHistory`, used only by the search jump, answers up to 200 rows before a sequence with a flag that older ones exist.
2. **So do Messenger conversations.** The strip is hidden where the platform cannot be asked for history, although `ConversationHistoryService.LoadOlderAsync` returns older rows stored in Nx before it looks at the platform.
3. **A jump leaves a hidden gap.** `TimelineRowIntake.LoadMessageWindowAsync` merges the 40 rows around a found message with the rows held. What lies between them is missing, nothing shows that, and "load older" goes on from the oldest row, so the gap is never filled.
4. **A late jump replaces another room.** The same method rebuilds the timeline without checking that its room is still the open one. The executor of 475 confirmed this with a temporary test.
5. **So does a late pin or unpin.** `MessageOperations.TogglePinAsync` ends in `rebuild(room)` without the room check it makes for the banner; the review of 475 confirmed with a temporary test that room B then shows room A's rows.

## Tasks

1. Older messages load in every room the member can read: internal rooms through `GetRoomHistory`, channel conversations as now. For a platform without history paging the rows stored in Nx still load, and the end is shown as the end, not as an error.
2. They load by themselves when the reader comes near the top, one page at a time; the reader's place on screen does not move. The button stays for retry after a failure. A platform fetch (`Fetching`) still starts only from the button: it is a call on the member's Zalo account (D16) and must never be triggered by scrolling.
3. The start of a room says so once, quietly. A room that fits in the first page shows no strip.
4. After a jump the timeline knows that rows are missing between the window and what it held, shows a row there, and loads them page by page from it, by scrolling or by a press, until both sides meet. Sequences have holes by design, so whether two parts meet is decided from what the server answered, never from `seq + 1`.
5. A jump, pin or unpin answered for a room that is no longer open changes nothing on screen; the room list and the held rows still take a pin or unpin. Go through every other caller of the rebuild and make a rebuild for a room that is not open impossible in one place rather than at each caller.
6. Older pages are held in memory for the open room and are not written over the newest 200 of the local store; a sync, a reload after reconnecting, a push, a recall, an expiry and "delete for me" keep working on them. Where a room's held rows are dropped today they are still dropped.

## Constraints

- No server, wire or stored-data change. If one seems needed, stop and open a `blocked` issue.
- Overseen rooms keep their own audited read: they get no new request here.
- One request per room at a time; a room change cancels it; a rate-limit answer waits as the strip does now.
- No message text in logs. New texts in `vi-VN` and `en-US`, short and plain.
- With 5,000 held rows, one more page must not rebuild row objects that did not change.

## Definition of done

- [ ] Tests on the view models: 450 messages in an internal room are all reachable, in order, once each; the end is shown; a failure can be retried; a room change during a load changes nothing in the other room
- [ ] Tests: Messenger loads stored rows and then ends; scrolling in a Zalo conversation never starts a platform fetch
- [ ] Tests: a jump far back shows the gap row, filling it from there gives the complete room; a jump next to the held rows shows none; a push during a jump is kept
- [ ] Tests: the late jump of finding 4, the late pin and the late unpin of finding 5
- [ ] A headless test: coming near the top asks for a page and the first visible message stays where it was
- [ ] The showcase has a room with more than one page
- [ ] The PR names which tests fail on `master`
- [ ] Every command below exits `0`

## Verification

Build and test `tests/app/Nx.UI.Tests`, the other test projects under `tests/app/` that cover a changed file, and `tests/architecture/Nx.Architecture.Tests`; build `app/Nx.Desktop`; as `AGENTS.md` describes.

## Out of scope

- Raising the first page or the local store beyond 200, the photo viewer's own paging, and the server.
