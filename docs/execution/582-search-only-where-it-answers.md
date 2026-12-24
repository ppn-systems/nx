# 582: search is not offered where it cannot answer

**Type:** fix (client)
**Scope:** two places where a search always says "nothing found" although nothing was searched.
**Depends on:** nothing open. Prompt 581 changes the server side of search; no shared file.
**Declared paths:**
- `ui/Nx.UI.ViewModels/Workspace/Conversations/SidebarMessageSearchViewModel.cs`, `ui/Nx.UI.ViewModels/Workspace/Sections/SectionSwitcher.cs`
- `ui/Nx.UI.ViewModels/Workspace/Rooms/` (`DetailsDrawerViewModel.cs`, the in-chat search view model, and the class that announces a change of the room kind)
- `ui/Nx.UI.Components/Views/ConversationListView.axaml`, `ui/Nx.UI.Components/Views/Timeline/TimelineHeaderView.axaml`, `ui/Nx.UI.Components/Views/Details/RoomQuickActionsView.axaml`
- `ui/Nx.UI.Core/Resources/`, `ui/Nx.UI.Core/Localization/LocalizationService.Strings.cs`
- `tests/app/Nx.UI.Tests/`
- `docs/execution/582-search-only-where-it-answers.md`

## Findings

1. **Customer section.** The sidebar search asks the server for messages in every section (`SectionSwitcher.cs:116`, `ConversationListViewModel.cs:323`). The server searches internal messages only (`MessageSearchSql.cs`). `SidebarMessageSearchViewModel` then drops each hit of another section and sets `HasNoResults`, so an agent who looks for something a customer wrote reads that there is no such message (`ConversationListView.axaml:731-736`). The text is in the conversation; it was never searched.
2. **Oversee mode.** A reviewer who reads a room without being a member is offered the search in the room (`TimelineHeaderView.axaml:206-258`, `CanSearchInChat` in `DetailsDrawerViewModel.cs:210` looks only at customer rooms). The server refuses it, on purpose (`RoomPreferenceService.cs:289`, prompt 160: every oversee read needs an audited action of its own). `MessageSearchSessionService.cs:60` turns the refusal into an empty list, and the reviewer reads that nothing was found. For a compliance review that is a wrong statement.

## Decided

- Customer section: no request to the server, and in place of the message results one short line that says messages with customers cannot be searched and that names and titles are (vi and en, plain words). Matches by name or title stay as they are.
- Oversee mode: the search is not offered: both header buttons and the quick action are hidden, not greyed, and the command cannot run. An open search pane closes when the room shown becomes one that is overseen. The server is not changed.
- A search that the server refuses or that fails for another reason is not shown as "nothing found". If the present code cannot tell the two apart without a wider change, say so in the PR and leave it; do not widen the scope.

## Definition of done

- [ ] In the customer section a query sends no message search, shows the line and never "no messages found"; back in another section the search works again with the same text.
- [ ] A member of a room sees the search in it; the same room in oversee mode offers it in none of the three places, and the command refuses. Tested through the views for the visible part.
- [ ] Moving from a member room with an open search to an overseen room closes the search.
- [ ] Both languages have the text. Each rule fails a test when it is taken out; list the breaks you tried.

## Constraints

- `AGENTS.md` D11, D13. Skills `avalonia-client`, `chat-rules`, `testing`.

## Verification

`tests/app/Nx.UI.Tests`, `tests/architecture/Nx.Architecture.Tests`, build of `app/Nx.Desktop`.

## Out of scope

- A search over customer messages; an audited search for oversee mode; any server or wire change.
