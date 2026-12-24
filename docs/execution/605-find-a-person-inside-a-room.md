# 605 — Find a person inside a room in the portal

> **Type:** feature (admin portal)
> **Scope:** a search over the members of one room, and a member list whose order does not change while more is loaded
> **Depends on:** nothing. Start from `origin/master`.
> **Declared paths:**
> - `contracts/Nx.Contracts.Chat/Administration/`
> - `server/Nx.Handlers/Chat/ChatRoomAdministrationHandlers.cs`, `server/Nx.Application/Chat/RoomAdministrationService.cs`
> - `server/Nx.Abstractions/` (the interfaces of these two)
> - `server/Nx.Infrastructure/Persistence/Chat/` (`RoomAdministrationSql.cs`, `PostgresRoomAdministrationStore.cs`)
> - `socket/Nx.Socket/` (the room administration client)
> - `wasm/Nx.Web.ViewModels/Screens/`, `wasm/Nx.Web/Pages/Rooms.razor`, `wasm/Nx.Web/Components/`, `wasm/Nx.Web/Resources/`, `wasm/Nx.Web/Strings.cs`, `wasm/Nx.Web/e2e/`
> - `tests/contracts/`, `tests/server/`, `tests/socket/`, `tests/wasm/`
> - `docs/execution/605-find-a-person-inside-a-room.md`

## Findings (by reading)

- `RoomAdministrationSql.ListMembers` pages by member id, and `RoomsScreen.Members` sorts what has been loaded by role and name. Each "load more" therefore puts new rows between the ones on screen, and to remove or appoint one person in a room of hundreds an administrator loads page after page.

## Decided

- `ListAdministeredRoomMembers` gets a bounded search text. It matches the display name as the room search beside it does: without accents or case, wildcards escaped. It does not search e-mail addresses.
- The server's order becomes the shown order: owner first, then moderators, then by folded name, then id. The page key is the last row's id, looked up as `ListRooms` does; a last row that has left the room in the meantime must neither end the list early nor repeat it from the start. Say how.
- The portal shows the rows as they come and no longer sorts. The search waits for a pause in typing, an older answer never replaces a newer one, and the text is cleared when another room is opened.
- "Nobody matches" differs from "no members" and from a failed load.
- After a removal or a change of role the list stays at the search and shows the new state.

## Definition of done

- PostgreSQL tests: order, paging over equal names, accents (`Đặng`, `dang`), `%` and `_` in the text, the last row gone, a second organization. The plan for a room of 5,000 members reads that room's rows only.
- Host test of the text's bound and of a caller without the right. Portal view-model tests for the pause, crossing answers, change of room, empty and failed states. The browser script gets one step.
- Each rule fails a test when taken out.

## Constraints

- D9, D12, D17: the search text is in no log and no audit row. No migration; if the plan needs an index, stop that part and raise it.

## Verification

- `tests/contracts/Nx.Contracts.Tests`, `tests/server/Nx.Application.Tests`, `tests/server/Nx.Host.Tests`, `tests/socket/Nx.Socket.Tests`, the test projects under `tests/wasm/`, `tests/architecture/Nx.Architecture.Tests`; the browser script if a browser is present; say what needs Docker.

## Out of scope

- The member list in the app. Bulk removal. Which rooms an administrator may see.
