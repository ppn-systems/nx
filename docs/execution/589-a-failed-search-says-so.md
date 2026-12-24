# 589: a search that failed does not say "nothing found"

**Type:** fix (client)
**Scope:** message search in the app, in the sidebar and in a room, when the server refuses or does not answer.
**Depends on:** prompt 582 (PR 756). Start from an `origin/master` that contains `[exec/582]`.
**Declared paths:**
- `ui/Nx.UI.Core/Abstractions/IRoomManagementWorkspaceSession.cs` and a result type next to the models it uses in `ui/Nx.UI.Core/Models/`
- `app/Nx.Shell/Services/Conversations/MessageSearchSessionService.cs`, `app/Nx.Shell/Services/Rooms/RoomManagementSessionService.cs`, `app/Nx.Shell/Services/Session/SocketWorkspaceSession.Management.cs`
- `ui/Nx.UI.ViewModels/Workspace/Conversations/SidebarMessageSearchViewModel.cs`, `ui/Nx.UI.ViewModels/Workspace/Rooms/RoomInChatSearchViewModel.cs`
- `ui/Nx.UI.ViewModels/Workspace/Sections/SectionSwitcher.cs` (finding 4 only)
- `ui/Nx.UI.Components/Views/ConversationListView.axaml`, `ui/Nx.UI.Components/Views/Details/SearchInChatPaneView.axaml`
- `ui/Nx.UI.Showcase/ShowcaseWorkspaceSession.Management.cs`
- `ui/Nx.UI.Core/Resources/`, `ui/Nx.UI.Core/Localization/LocalizationService.Strings.cs`
- `tests/app/Nx.UI.Tests/`
- `docs/execution/589-a-failed-search-says-so.md`

## Findings

1. `MessageSearchSessionService.SearchRoomMessagesAsync` returns an empty list for every status that is not `Ok` (`:60`). A refusal, a rate limit and a server fault all read "no messages found".
2. A search that gets no answer (offline, timeout) or is rejected by the server's middleware throws. `SidebarMessageSearchViewModel.RunAsync` and `RoomInChatSearchViewModel.RunAsync` catch cancellation only. In the sidebar the task is not awaited: the spinner stops, and the member sees an empty place or the hits of the earlier query under the new one. In a room, check what `ExecuteCommand` and `LoadMoreCommand` do with the exception and say it in the PR.
3. The member search of the app already has the wanted behaviour: `MemberSearchStatusView.axaml` with `MemberSearchFailed`.
4. From the review of PR 756: `SectionSwitcher` now runs the query again on every change of the section, also on the move to the Me tab of a phone, where every hit is dropped. One request is wasted each time.

## Decided

- The session answers with a status and the hits, not with a bare list. `SocketCallGuard.AnsweredAsync` turns a rejection and a missing answer into a status; only the caller's own cancellation throws.
- Not `Ok`: no "nothing found". One short line says that the search did not work and to try again (vi and en, plain words). `RateLimited` may say to wait a moment if a fitting text exists already; no other text per status.
- A failed new search shows none of the earlier query's hits. A failed next page in a room keeps the hits on screen, shows the line and leaves "load more" usable.
- Try again: Enter or the search button in a room already does it. In the sidebar offer one button on the line, which runs the same query without the typing delay.
- A failed search is not repeated by itself.
- The Me tab sends no message search; leaving it runs the query of the section that is shown then.
- The names of senders must still be filled in as today (`NamedAsync`), for a page that is `Ok`.

## Definition of done

- [ ] Through the real session with the fake socket: `Forbidden`, `RateLimited`, `Fault`, a rejection and a timeout each reach the view model as a failure, in the sidebar and in a room; `Ok` with no hit still says "nothing found".
- [ ] A failure after a success shows no old hit in the sidebar; a failed page in a room keeps its hits and the next try loads the page.
- [ ] A search replaced by a newer one never shows the failure of the older one, in either order of the answers.
- [ ] The line, and the button in the sidebar, are tested through the views; the button runs the search.
- [ ] The customer section still sends nothing (prompt 582), nor does the Me tab.
- [ ] Each rule fails a test when it is taken out; list the breaks you tried.

## Constraints

- `AGENTS.md` D11. Skills `avalonia-client`, `chat-rules`, `testing`.
- No server and no wire change. No empty catch: a failure that is not cancellation reaches the screen.

## Verification

`tests/app/Nx.UI.Tests`, `tests/architecture/Nx.Architecture.Tests`, build of `app/Nx.Desktop`.

## Out of scope

- The history and media calls in the same classes; search in the admin portal.
