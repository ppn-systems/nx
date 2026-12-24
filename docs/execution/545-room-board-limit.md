# 545 — A room's board holds at most 200 items

> **Type:** fix
> **Scope:** chat
> **Depends on:** none; start from a `master` that holds 541 (PR #709)
> **Declared paths:**
> - `docs/execution/545-room-board-limit.md`
> - `server/Nx.Domain/Chat/**`, `server/Nx.Abstractions/Chat/IRoomBoardService.cs`, `server/Nx.Abstractions/Persistence/Chat/IRoomBoardStore.cs`, `server/Nx.Application/Chat/RoomBoardService.cs`
> - `server/Nx.Infrastructure/Persistence/Chat/RoomBoardSql.cs`, `server/Nx.Infrastructure/Persistence/Chat/PostgresRoomBoardStore.cs`
> - `server/Nx.Handlers/Chat/ChatBoardHandlers.cs`
> - `ui/Nx.UI.ViewModels/Workspace/Composer/**`, `ui/Nx.UI.ViewModels/Workspace/Rooms/**`, `ui/Nx.UI.Core/Resources/Strings*.resx`
> - `tests/server/**`, `tests/app/Nx.UI.Tests/**`

## Findings

1. `RoomBoardService.UpsertRoomBoardItemAsync` never counts, and `RoomBoardSql.ListRoomBoardItems` has no `LIMIT`. Every member who may manage board items can add notes and reminders without end, and opening the board loads all of them in one reply, up to 6.4 KB each.
2. PR #712 raises the size of a reply that a client accepts to 8 MiB. A board of about 1,300 full items passes even that, and then opening the board ends the connection of every member who tries.
3. Other lists that people fill have a limit already: `QuickReplyService.MaxPersonalQuickReplies`, `EgressProxyRules.MaxPerOrganization`, the tags. The board was left out.
4. The board has no reply for "full": `OpStatus.Conflict` is not returned by the upsert today, so it can carry that meaning without a new value.

## Tasks

1. `ChatDomainPolicy` gets the limit of a room's board, 200 items, notes and reminders together.
2. Creating an item in a room that holds that many answers `Conflict` and stores nothing. Changing or deleting an existing item always works, also in a room that is at or above the limit. The order of the other refusals stays: a caller without the right still gets `Forbidden`, an id of another room still `NotFound`.
3. The check and the insert are one round trip. Two members who add at the same moment may pass the limit by the number of writes in flight; that is accepted and stated in a comment, no lock is taken on the room for it.
4. The list stays complete. No item that exists today is hidden or deleted.
5. Both places in the app that add an item (the quick board dialog and the board panel) show a text of their own for a full board, in Vietnamese and English, naming the limit. What the person typed stays in the form.

## Definition of done

- [ ] PostgreSQL integration tests: item 200 is stored and item 201 refused; at the limit an update and a delete work and after the delete a new item is stored; another room and another organization are not counted
- [ ] A service or handler test for the order of the refusals
- [ ] View-model tests for both places: the text is shown and the input kept
- [ ] The in-memory store double follows the same rule

## Constraints

- No wire change, no new opcode, no new `OpStatus` value, no migration. If the count does not use `ix_room_board_item_room`, say so in the PR text with the plan.
- The limit exists once in server code. If the app needs the number for its text, take it the way `ComposerLimits` takes its other server limits, with the test that ties them.

## Verification

- `tests/server/Nx.Application.Tests`, `tests/server/Nx.Host.Tests`, `tests/app/Nx.UI.Tests`, `tests/architecture/Nx.Architecture.Tests`

## Out of scope

- Paging or searching the board
- Limits for custom roles, rooms or friends
