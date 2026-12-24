# 562 — A message that arrives in the room on screen is reported as read

> **Type:** fix (client)
> **Scope:** `ui/Nx.UI.ViewModels`
> **Depends on:** 553, 555, 563 and 564 (all merged). Prompts 556 and 560 run at the same time and also change `ui/Nx.UI.ViewModels/Shell/`: keep edits in shared files to the hooks and, after a merge of `master`, keep both sides. A jump of 563 leaves the reader "not at the end" until the view reports back: a push that arrives meanwhile must stay unread.
> **Declared paths:**
> - `ui/Nx.UI.ViewModels/Workspace/Timeline/RoomReadMarker.cs`
> - `ui/Nx.UI.ViewModels/Workspace/Timeline/TimelineRowIntake.cs`
> - `ui/Nx.UI.ViewModels/Workspace/Timeline/MessageTimelineViewModel.cs`
> - `ui/Nx.UI.ViewModels/Workspace/WorkspaceNavigationViewModel.cs`
> - `ui/Nx.UI.ViewModels/Workspace/SessionEvents/OmnichannelSessionEvents.cs`
> - `ui/Nx.UI.ViewModels/Shell/AppShellViewModel.cs`
> - `ui/Nx.UI.ViewModels/Shell/ShellToastRouter.cs`, and new files in `ui/Nx.UI.ViewModels/Shell/`
> - `ui/Nx.UI.ViewModels/Workspace/State/RoomList.cs`, `ui/Nx.UI.ViewModels/Workspace/Rooms/` (only for task 7)
> - `tests/app/Nx.UI.Tests/`
> - `docs/execution/562-live-read-of-seen-room.md`

## Findings (line numbers of f8f5dc6a; 3 and 5 are as of master 099fb09c)

1. A live message into the room on screen sends nothing. `TimelineRowIntake.AppendOrReplaceMessage` (`TimelineRowIntake.cs:134-187`) never calls the marker, and `MarkRoomReadIfNeededAsync` returns at zero unread (`RoomReadMarker.cs:71`).
2. The local row cannot say what the server was told: for a seen room `RoomList.ApplyMessage` adds no unread and moves `LastReadSeq` to the message itself (`State/RoomList.cs:582`, `:619`, `:630`). "Above `LastReadSeq`" is therefore never true; the marker needs its own record.
3. A customer conversation differs. Since 564 the session's `ChannelRoomStore` alone owns its unread count: it counts each pushed customer message until a mark is answered, and does not know what is on screen. A conversation push replaces the row with that count (`OmnichannelSessionEvents.OnSessionOmnichannelConversationChanged`, `RoomList.UpsertRoom`), so the open conversation shows as unread while it is watched.
4. It also matters beyond the badge. Escalation treats a conversation as unread until an assignee's stored position reaches the last customer message (`RoutingSql.cs:235-246`), so one that an assignee is watching can be escalated.
5. The session side of a mark is right since 564 (`ChannelRoomStore.MarkRead`: never lowers the position, keeps what lies above it) and needs no change. The row is not: the reply zeroes it although a message above the position may have arrived.
6. `IsSeen` (`RoomReadMarker.cs:61-66`) does not know that the app lock, Settings, the choose-server screen or the privacy gate cover the workspace (`AppShellView.axaml:18,22,83,158`; the gate can return after a reconnect, `PrivacyGateCoordinator.cs:138`), or that another account's workspace is the one shown. A push into the open room of a hidden workspace is counted as read and raises no rail badge. The toast router has its own copy of part of this (`ShellToastRouter.cs:64-69`).
7. Cost of one mark. Internal: authorisation, a locked row update with a mention recount (`PostgresRoomTimelineStore.cs:135-171`), a read-state push to the member's devices and a receipt to a small room (`RoomMessagingService.MarkRoomReadAsync`); limit 30 per second, burst 15 (`ChatHandlers.cs:94`). Customer: permission and visibility checks, an upsert and sometimes a "seen" command to the platform (`MessageActionService.cs:229-305`); limit 60, burst 10 (`OmnichannelHandlers.cs:352`). That "seen" is **dropped**, not delayed, within 5 s of the previous one of the conversation (`MessageActionService.cs:28`, `:301`).
8. The reply to a mark clears the row's mention count (`RoomReadMarker.cs:98`, `RoomList.cs:545`), whatever arrived after the position that was sent. A request that waits makes this likely: the member has left the room and been mentioned again.

## Tasks

1. **One place decides "covered".** The shell gives every attached workspace one value, "in view": the app is in front, the workspace is the active one, and no lock, Settings, choose-server screen or blocking privacy gate is over it. It replaces `Navigation.IsAppInFront` and follows every change of those inputs, also for a workspace attached later. `IsSeen` requires it. The router drops the checks this makes redundant and keeps "no toast while locked".
2. When the app comes back to the front, apply the idle lock (`EvaluateIdleLock`) before any workspace is told it is in view.
3. **Live messages.** A new message of somebody else, not a system message, that lands in a seen room whose messages are on screen (not still loading) makes its sequence owed to the server, for internal rooms and customer conversations alike. An owed position is forgotten only when the server answers `Ok` for it or above, or reports the room read that far.
4. **Coalescing.** The first request of a room goes at once; after it, at most one per 6 seconds per room, carrying the newest owed sequence (6 is above the server's 5 s "seen" throttle, Finding 7). The sequence is the one that was seen, never the room's `LastSeq` at send time, which may include messages nobody saw. The interval covers every request of the room, also one from opening it or uncovering it. A position that waits is sent whether or not the row shows unread. The reply to a position below the row's `LastSeq` leaves the row's mention count alone, and its unread count keeps what arrived unseen above the position. Timer callbacks reach the marker through the UI dispatcher. A wait that is running is sent even if the member has since opened another room. When the workspace goes out of view, send what is owed at once: a phone may suspend the timer. Use the `TimeProvider`.
5. **Failure.** No retry timer. A refused or unanswered request stays owed and goes with the next trigger: another message seen, the room coming into view again, the workspace going out of view, or the reload after a reconnect (each within the interval of task 4).
6. An oversee room is never marked. Disposal drops the timer and what is owed.
7. **The row of a watched conversation.** In a seen customer conversation, a conversation push leaves no unread on the row or the rail for what is on screen: messages that arrived while it was watched (their position may still wait) and the member's own replies. This holds whether the message or the conversation push arrives first. A room that was opened with unread and whose mark failed stays unread, as today.

## Definition of done

Each in `Nx.UI.Tests`, with `FakeTimeProvider`, no sleep.

- [ ] A push into the seen room calls `MarkReadAsync` once with its sequence, in an internal room and in a customer conversation; in a customer conversation the row ends with `UnreadCount` 0 when the conversation push arrives before the reply.
- [ ] In a seen customer conversation the row has `UnreadCount` 0 after a second message and its conversation push while the position still waits, in both push orders, and after an own reply and its conversation push.
- [ ] The member leaves the room with a request waiting and is mentioned there: after the reply the row still counts the mention.
- [ ] A push into an open room whose messages are still loading owes nothing.
- [ ] Ten pushes within one interval give one immediate call and one more, with the tenth sequence, when the interval ends.
- [ ] An own message, a system message, an edit of an older message, a message while scrolled up, on the compact list, or in an oversee room causes no call. Opening a room with nothing unread and nothing owed causes none.
- [ ] A message that arrives after the member left the room is not covered by the pending request, which still sends the sequence seen before.
- [ ] After a failed call, the next seen message, and in another test the reload after a reconnect, sends the position again once the interval has passed; time alone does not.
- [ ] Going to the background with a request waiting sends it at once.
- [ ] Through `AppShellViewModel`: with the lock, Settings, the choose-server screen, the blocking privacy gate, or another account's workspace on screen, a push into the open room raises `UnreadCount` and calls nothing; uncovering it calls once. With lock-on-idle on, coming to the front after the idle timeout, without a tick, locks and calls nothing.
- [ ] The reply to a mark for a position below the row's `LastSeq` leaves the row with the unread messages above that position that were not seen, in an internal room and in a customer conversation.
- [ ] Each new test fails when its change is reverted.

## Constraints

- No packet, server, setting, string or rate-limit change.
- Keep one rule: nothing but `IsSeen` and the shell's "in view" value looks at covering screens.
- The plausible wrong fix is to remove the zero-unread return and send on every push: it breaks the limit in task 4 and sends a mark on every room opened.
- "In view" must not change section, scroll position or open room.
- Do not flush on a scroll position change: the list leaves the bottom for a moment when a row is added.

## Verification

`Nx.UI.Tests`, then `Nx.Architecture.Tests`, as `AGENTS.md` says. The PR says that no desktop window or phone was tried, in particular whether a phone still sends while going to the background.

## Out of scope

- Telling the member's other devices that a customer conversation was read: the server publishes nothing for it.
- A platform "seen" that the server drops because the send on leaving view came within 5 s of the one before; the read position itself is stored.
- A screen left unattended with the app in front and lock-on-idle off: what arrives there counts as seen, as on 553, and now the sender or the customer learns it.
- The photo viewer, the profile dialog and other dialogs as covers.
- A position still waiting when the account is signed out or the app is closed.
- The server's "seen" throttle and rules.
