# 457 — Split the conversation details view by section

> **Type:** refactor
> **Scope:** app
> **Depends on:** nothing. Prompt 456 splits `ConversationTimelineView` at the same time; do not touch that view.
> **Declared paths:**
> - `ui/Nx.UI.Components/Views/ConversationDetailsView.axaml`, `ui/Nx.UI.Components/Views/ConversationDetailsView.axaml.cs`
> - new files under `ui/Nx.UI.Components/Views/Details/`
> - `tests/app/Nx.UI.Tests/**`

## Findings

`ConversationDetailsView.axaml` has 1718 lines for one drawer with several panes: the overview of an internal room, the customer card of an omnichannel conversation (contact, merge, assignment, participants), members, board, media storage and search in the chat.

The three lists of the media storage pane (photos and videos, files, links) repeat the item menu, the selection toggle and the grouping by date. The overview repeats a section header with an expand button six times.

## Tasks

1. One `UserControl` per pane, and one per section of the overview and the customer card where the section has its own view model. What is left in `ConversationDetailsView` is the header and the choice of the pane.
2. The menu and the selection toggle of a media item exist once. The expandable section header exists once.
3. Blocks that only look alike stay apart; say which ones in the PR.

## Constraints

- Nothing changes for the member: layout, order of focus, automation names, texts, styles, scroll position when a pane opens.
- Compiled bindings with `x:DataType` everywhere, no reflection binding. No view model changes.
- A pane that is not shown costs no more than today; lists that are virtualized stay so.
- Personal data stays masked where it is masked today (phone numbers, group participants).
- Styles that several parts need move to one shared place, not into copies.
- A test that names the file of a moved binding follows the move. A test that only pins the text of an `.axaml` file and proves no behaviour may be deleted; list each one in the PR.

## Definition of done

- [ ] No `.axaml` file of the result has more than about 400 lines; name and justify any that has.
- [ ] Headless tests of the drawer pass with changes to how a control is found only.
- [ ] The rendered drawer is compared before and after for an internal group, a direct chat and a customer conversation, each pane, in light and dark. Say how it was compared and list every difference.
- [ ] A test that each action of the media item menu reaches its command in all three lists, unless one exists.
- [ ] Every `Verification` command exits `0`.

## Verification

```bash
dotnet build app/Nx.Desktop/Nx.Desktop.csproj -c Release
dotnet test tests/app/Nx.UI.Tests/Nx.UI.Tests.csproj -c Release --verbosity minimal
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
```

## Out of scope

- New looks, new features, the view models, `ConversationTimelineView`. Report a fault you find; do not fix it here.
