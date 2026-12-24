# 563 — Tapping a quote or the pinned banner reaches a message older than the timeline

> **Type:** fix (chat)
> **Scope:** `GetRoomHistory` around a message, the jump in the app, a way back to the newest message
> **Depends on:** 553 (merged). Prompts 554, 555, 556, 557, 559 and 560 may run at the same time. Shared with them: both client resx files, `LocalizationService.Strings.cs`, `WorkspaceViewModel.cs`, the Showcase session, `ui/Nx.UI.ViewModels/Workspace/Timeline/`, `SocketWorkspaceSession*.cs`, `socket/Nx.Socket/Chat/`, `server/Nx.Abstractions/`, the wire golden files and the test projects. Keep edits there additive and, after a merge of `master`, keep both sides.
> **Declared paths:**
> - `contracts/Nx.Contracts.Chat/Messages/C2S/GetRoomHistory.cs`
> - `contracts/Nx.Contracts.Chat/Messages/S2C/GetRoomHistoryReply.cs`
> - `server/Nx.Abstractions/Chat/IRoomSyncService.cs`
> - `server/Nx.Abstractions/Chat/GetRoomHistoryResult.cs`
> - `server/Nx.Abstractions/Persistence/Chat/IRoomTimelineStore.cs`
> - `server/Nx.Application/Chat/RoomSyncService.cs`
> - `server/Nx.Infrastructure/Persistence/Chat/RoomTimelineSql.cs`
> - `server/Nx.Infrastructure/Persistence/Chat/PostgresRoomTimelineStore.cs`
> - `server/Nx.Handlers/Chat/ChatHandlers.cs`
> - `socket/Nx.Socket/Abstractions/IChatMessageSocketClient.cs`
> - `socket/Nx.Socket/Chat/ChatMessageSocketClient.cs`
> - `socket/Nx.Socket/Chat/RoomHistoryOutcome.cs`
> - `app/Nx.Shell/Services/Conversations/MessageSearchSessionService.cs`
> - `app/Nx.Shell/Services/Rooms/RoomManagementSessionService.cs`
> - `app/Nx.Shell/Services/Session/SocketWorkspaceSession.Management.cs`
> - `ui/Nx.UI.Core/Abstractions/IRoomManagementWorkspaceSession.cs`
> - `ui/Nx.UI.Core/Models/RoomHistoryPage.cs`
> - `ui/Nx.UI.Core/Resources/Strings.resx`
> - `ui/Nx.UI.Core/Resources/Strings.en.resx`
> - `ui/Nx.UI.Core/Localization/LocalizationService.Strings.cs`
> - `ui/Nx.UI.Showcase/ShowcaseWorkspaceSession.Management.cs`
> - `ui/Nx.UI.ViewModels/Workspace/Timeline/`
> - `ui/Nx.UI.ViewModels/Workspace/WorkspaceViewModel.cs`
> - `ui/Nx.UI.Components/Views/Timeline/`
> - `tests/contracts/Nx.Contracts.Tests/`
> - `tests/server/Nx.Server.TestDoubles/`
> - `tests/server/Nx.Application.Tests/`
> - `tests/server/Nx.Host.Tests/`
> - `tests/socket/Nx.Socket.Tests/`
> - `tests/app/Nx.UI.Tests/`
> - `docs/execution/563-jump-to-older-message.md`

## Findings (master; line numbers before 553)

1. The quote tap (`MessageRowActions.cs:38`) and the pinned banner (`MessageTimelineViewModel.cs:243-249`) call `JumpToMessage` (`:389`), which only looks at the rows on screen and drops the `false`.
2. Neither has the target's sequence: `QuoteReplyPreview` carries `TargetMessageId` only, and so does `ConversationRoomItem.PinnedMessageId`. `GetRoomHistory` takes only `BeforeRoomSeq`. So the client cannot ask for the right page.
3. The rest exists since 479 and serves the search jump: `MessageJumpCoordinator.JumpAsync` (`:58-67`) calls `TimelineRowIntake.LoadMessageWindowAsync` (`:47-75`), which reads 40 rows below `seq + 20`, merges them into the held rows, records coverage, and shows a gap row that loads by scrolling. The newest rows stay held, so there is no separate "old window" mode to leave.
4. The history read (`RoomTimelineSql.cs:212-227`) already leaves out what the member cleared (the history floor included), hid for themselves, or what expired. A recalled message is returned as a tombstone (`RoomSyncService.cs:172-175`). Retention only tombstones rows that are expired or cleared by every member, so it needs no case of its own.
5. Customer conversations have neither tap on server rows: `OmnichannelModelMapper` sets no `QuoteReply`, and only `WorkspaceModelMapper` (line 185) sets `PinnedMessageId`. A reply sent from this device can still show a quote card there (`OutgoingMessageSending.cs:51`). `GetRoomHistory` requires room membership, so it does not serve a conversation id.
6. After a tap at the end of the timeline, `IsAtBottom` stays true until the view reports the scroll. Until then `OnTimelineEntriesChanged` (`MessageListView.axaml.cs:225-229`) asks to scroll to the bottom on every row change, and `RoomReadMarker.IsSeen` counts a push as seen.
7. The only way back is the floating pill (`MessageListView.axaml:237-245`), shown when new messages arrived. A reader taken far back in a quiet room has none.
8. A rebuild clears the jump highlight on a reused row (`TimelineEntryProjector.cs:319-323`), so a push, or a picture of the loaded window arriving, can remove it at once. A row that changed is a new object and loses it too.
9. A rate limit or a refusal of this read is thrown, not returned as a status (`SocketSession.SendAsync`; only a `MutationResult` gets a status). `LoadMessageWindowAsync` catches nothing and the tap is fire-and-forget. The rate limit has its own workspace banner.

## Tasks

1. `GetRoomHistory` can be asked around a message: a new `AroundMessageId` (empty for the paging of today). When set, `BeforeRoomSeq` is ignored; the server takes the target's sequence in that room of that organization and reads the page below `target + max(1, limit / 2)`, so the target is in it. The reply also carries the bound it read below. A target the member cannot read (unknown, another room, cleared, hidden, expired) answers `Ok` with no rows and bound 0, all the same, so nothing tells them apart. Same handler, same access check, same attributes. Ordinary paging keeps its number of database round trips.
2. Pass it through the socket client, the session and the Showcase.
3. A quote tap or banner tap whose target is not on screen asks for that page and takes it in through the same path as the search jump (coverage from the returned bound, the room checks, `RoomLoad` filtering, no request for an overseen room), then scrolls to the target and highlights it. A recalled target is shown as its tombstone. A customer conversation makes no request either.
4. Say what happened instead of doing nothing, in the timeline's existing action banner: `SearchMessageUnavailable` when the server answered that there is no such message; `RateLimitedNotice` for that status and the usual `ActionNotice` text for any other failure, a thrown call included. Where no request is made (overseen room, customer conversation) nothing is said. An answer that arrives after the room was left (also if it was opened again), or after a newer jump of any kind, scrolls, highlights and says nothing.
5. The reader is not "at the end" (finding 6) from before the rows of a loaded window go in (the entries change is what asks for the scroll to the bottom), until they really are. A layout report made between that and the scroll to the target must not put them back. This holds for the search jump too, since it uses the same path.
6. After a jump has left the reader away from the end, the floating pill is there with a "newest messages" label (one new key, both resx files) even when nothing new arrived; with arrivals it shows the count as today. Pressing it goes to the newest message as today.
7. The highlight stays through rebuilds of the same room, also when the row itself changed, until the next jump or a room change. Only one row is highlighted at a time.

## Definition of done

- [ ] Server tests: around a message 500 rows back, the page holds it and the bound is above it. A message of another room, of another organization, cleared (also by the history floor), hidden for the member, or expired gives no rows and bound 0. A recalled one is returned without a body. A non-member gets the status of today.
- [ ] A PostgreSQL store test (`Category=Integration`) shows the same visibility cases against the real SQL; the in-memory double does not prove them. The PR says whether it ran here or only in CI.
- [ ] View-model tests, for the quote and for the banner: a target 500 rows back is on screen and highlighted, with a gap row between it and the newest rows; a target next to the held rows shows no gap; a target already on screen makes no request.
- [ ] Tests: each notice of task 4, one with the call throwing; leaving the room and coming back, or a second tap, during the request gives no scroll, highlight or notice for the first.
- [ ] A test with the app in front and the room open at the end: after the jump, and before any scroll report, a push for this room is not marked read (`MarkReadAsync` not received), raises the pill's count, asks for no scroll to the bottom, and the highlight stays. Going to the end then marks the room once.
- [ ] A test shows the pill after a jump with no new message, and that it is gone at the end.
- [ ] A headless test: tapping the quote brings the older target into the viewport; with no further input the reader is not at the end and the pill is visible; the target stays in view after a push; pressing the pill shows the newest message.
- [ ] A test shows the highlight on the target after an edit or reaction of that row, and gone from it after a jump elsewhere.
- [ ] A test in a customer conversation and one in an overseen room show no around request and no notice.
- [ ] Each new test fails when its change is reverted.
- [ ] The golden diff is the two new fields only.

## Constraints

- D5: no version bump. No new opcode, no new endpoint, no migration, no local-store change.
- D9: the target lookup is scoped by organization, room and member in SQL; never resolve a message by id alone and check afterwards.
- Do not find the target by paging backwards from the client until it turns up.
- Do not replace the held rows with the window, and do not write it over the local store.
- D17: no message text in logs or in the notices.

## Verification

`Nx.Contracts.Tests`, `Nx.Application.Tests`, `Nx.Host.Tests`, `Nx.Socket.Tests`, `Nx.UI.Tests`, then `Nx.Architecture.Tests`, as `AGENTS.md` says. The screens cannot be looked at in a cloud session, and the PR says so.

## Out of scope

- Quote cards and pinned messages in customer conversations: server rows have neither today.
- The snippet and author shown on a quote card whose target is not held.
- A request of its own for overseen rooms; a target missing there stays without effect.
- The notices of the search jump, which stay as today.
- A reconnect that brings more than a page of new messages still drops older held rows, a loaded window included, as it does for paged history.
