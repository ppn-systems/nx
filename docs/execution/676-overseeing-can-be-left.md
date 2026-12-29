# 676 — Overseeing can be left, and a deleted channel says so

- **Type:** fix (client, one wire member)
- **Scope:** the oversee listing ("Tra cứu") in the conversation list
- **Depends on:** #885 and #888 are open and touch other parts of the client; `ConversationListView.axaml` is changed by #888 in the search row only.
- **Declared paths:** `contracts/Nx.Contracts.Chat/Oversee/`, the golden files of the wire, `server/Nx.Infrastructure/Persistence/Chat/RoomOverseeSql.cs` and `PostgresRoomOverseeStore.cs`, `server/Nx.Domain/Chat/OverseeRoomRecord.cs`, `server/Nx.Handlers/Internal/ChatWireMapper.cs`, `socket/Nx.Socket/Chat/`, `app/Nx.Shell/Services/Rooms/OverseeSessionService.cs`, `ui/Nx.UI.Core/` (models, both resx files), `ui/Nx.UI.ViewModels/Workspace/`, `ui/Nx.UI.Components/Views/ConversationListView.axaml*`, `ui/Nx.UI.Components/Views/Timeline/TimelineBannersView.axaml*`, the matching tests and `tests/server/Nx.Server.TestDoubles/`

## Findings

- `RoomOverseeSql.ListOverseeRooms` returns archived (deleted) channels like live ones, and nothing on the wire says which is which. The person who oversees cannot tell.
- `OverseeViewModel.OpenAsync` puts the rooms into the conversation list. There is no way back: they stay until the list is reloaded or the app restarts, with "Tải thêm phòng" below them.
- "Không có phòng nào để xem." stays below the list until it is dismissed by hand.

## Decided

1. A deleted channel stays readable for the overseer: the right is for compliance, and deleting a channel must not hide it from an audit. It is marked instead. `OverseeRoomWire` gets one flag at the end; the row in the list and the banner in the room say "Kênh đã xóa" / "Deleted channel". Read rights, audit entries and the order of the pages do not change.
2. The listing can be closed: while overseen rooms are in the list, the same button that opens it closes it, with its own name for screen readers and its tooltip ("Đóng tra cứu" / "Close oversight"). Closing takes the overseen rooms out of the list and out of memory, their messages too (`OverseeSessionService`), forgets the next page, and drops an answer that is still out. If an overseen room is open, the member goes back to no open room, as after leaving a room. Their own rooms are untouched.
3. The "nothing to oversee" line goes away by itself when the member opens a room, changes the tab or opens the listing again; the dismiss button stays.
4. Texts are short and without parentheses. The blue palette does not change.

## Definition of done

- Store test (integration) and test double: the flag is right for a live, a deleted and a closed channel. A closed (disbanded) group is not a deleted one: look at what `closed_at` means before you write the text.
- Wire golden files updated the way the `wire-and-handlers` skill says, the wire version included if that skill asks for it.
- View-model tests: open, close, close with an overseen room open, close while a page is being loaded, open again after closing; the member's own rooms, selection and unread counts stay.
- A test that no overseen message is left in `OverseeSessionService` after closing.
- Headless tests for the button's two states, the mark on the row and in the banner. The button is wired in both places where `Oversee.OpenCommand` is bound today.
- Pictures in a comment on the PR: listing open with one deleted channel, that channel open, wide and phone, light and dark.

## Verification

`Nx.Contracts.Tests`, `Nx.Socket.Tests`, `Nx.Application.Tests` and `Nx.Host.Tests` without integration, `Nx.UI.Tests` in parts, `Nx.Architecture.Tests`.
