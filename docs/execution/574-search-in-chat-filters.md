# 574 — Search in a conversation can be narrowed by sender and time

> **Type:** feat (chat app)
> **Scope:** the "search in chat" pane of an internal room
> **Depends on:** may start now. PR 742 (prompt 566) edits `MessageTimelineViewModel.cs`, both resx files and `LocalizationService.Strings.cs`; PR 741 (568) and prompts 572 and 573 edit the resx files. Keep edits there additive and merge `origin/master` when asked.
> **Declared paths:**
> - `ui/Nx.UI.ViewModels/Workspace/Rooms/`
> - `ui/Nx.UI.ViewModels/Workspace/SharedMedia/`
> - `ui/Nx.UI.ViewModels/Workspace/Timeline/MessageTimelineViewModel.cs`
> - `ui/Nx.UI.Components/Views/Details/`
> - `ui/Nx.UI.Core/Resources/Strings.resx`, `ui/Nx.UI.Core/Resources/Strings.en.resx`
> - `ui/Nx.UI.Core/Localization/LocalizationService.Strings.cs`
> - `ui/Nx.UI.Showcase/`
> - `tests/app/Nx.UI.Tests/`
> - `docs/execution/574-search-in-chat-filters.md`

## Findings (origin/master b7a881ab)

1. In a busy room one often remembers who wrote something and roughly when, but the pane offers only words. The packet, the server and the session port already take a sender and a time range (`IRoomManagementWorkspaceSession.SearchRoomMessagesAsync`), and in one room an empty query is allowed. The pane passes `null, null, null` (`RoomInChatSearchViewModel.cs`, `RunAsync`).
2. The media storage panel already has the choices: `SharedMediaSenderOption`, `SharedMediaTimeOption` and `SharedMediaTimeRange` (all, 7 days, 30 days, 3 months, custom) with their texts, and the handling of local days in `SharedMediaTabViewModel.Apply`.
3. The members of the open room are held in `RoomStateCache.ActiveMembers` after `RoomOpener` has loaded them. No new load is needed.
4. A hit without text, for example a picture found by its file name, shows an empty second line. With a search by sender alone this becomes common.
5. The search button is also shown in customer conversations (`OmnichannelQuickActionsView.axaml:45`), but the server searches internal messages only, so there it never finds anything.

## Tasks

1. Sender (all, me, the members of the room, with a filter that ignores Vietnamese accents as elsewhere) and time (the five choices; custom from and to) in the search view model and the pane. Share the code of finding 2 where it is the same rule; do not copy it.
2. A search runs when the text has at least two characters or a filter is set; a shorter text beside a filter is left out of the search, and the hint says so in plain words. Changing a filter alone does not search: Enter and the button do, as today.
3. Local days become instants: from the start of the first day to the end of the last one, in the zone of `TimeProvider`, and reversed days are swapped. "Load more" uses the filters of the search it continues, whatever the controls say now.
4. `Reset()` clears the filters too. A member id chosen in one room is never sent for another.
5. A hit without text shows its file name, or the word for its kind (picture, video, file) with the texts the conversation list already uses.
6. The button of finding 5 is not shown in a customer conversation, and nothing else opens the pane there. Check every way to it: buttons, menus, keys.
7. The controls fit the compact (phone) layout.

## Definition of done

- View-model tests: filter without text; one character without a filter; both filters with text; custom days in a zone that is not UTC, across a change of the clock if the zone has one; reversed days; "load more" after the controls changed; a room change clears filters and members.
- Headless tests: the controls exist and act in wide and compact layout, through the real pane; a file-only hit shows its name; a customer conversation has no search button.
- Each test fails without the line it covers.

## Constraints

No server, contract, socket or session-port change. Colours only from theme resources. Vietnamese is the default text, English follows.

## Verification

Build and test `tests/app/Nx.UI.Tests`, build `app/Nx.Desktop`, then `tests/architecture/Nx.Architecture.Tests`.

## Out of scope

"Only messages with files" (it needs a wire change; the media panel covers what is loaded), filters in the sidebar search, search in customer conversations, former members in the sender list.
