# 639 — The receive status is one row of the customer list

- **Type:** feat (client)
- **Scope:** `ui/Nx.UI.Components`, `ui/Nx.UI.ViewModels`, `ui/Nx.UI.Core` (texts)
- **Depends on:** nothing open
- **Declared paths:** `ui/Nx.UI.Components/Views/AgentAvailabilityPanelView.axaml(.cs)` (renamed or replaced), new views under `ui/Nx.UI.Components/Views/` for the row and the dialog, `ui/Nx.UI.Components/Views/ConversationListView.axaml`, `ui/Nx.UI.Components/Views/WorkspaceView.axaml`, `ui/Nx.UI.Components/Views/AppShellView.Back.cs`, `ui/Nx.UI.Components/Themes/ThemeResources.axaml` (an icon only), `ui/Nx.UI.ViewModels/Workspace/Omnichannel/AgentAvailabilityViewModel.cs`, `ui/Nx.UI.ViewModels/Workspace/Omnichannel/AgentAvailabilityRowViewModel.cs`, `ui/Nx.UI.ViewModels/Workspace/WorkspaceViewModel.cs` (wiring only), `ui/Nx.UI.Core/Resources/Strings*.resx`, `ui/Nx.UI.Core/Localization/LocalizationService.Strings.cs`, `ui/Nx.UI.Showcase/` (only if the demo needs data), `tests/app/`

## Findings

- `ConversationListView.axaml` puts `AgentAvailabilityPanelView` above the customer list, always open: a title, the own status, two choices, three counts and up to 160 px of team members. It pushes the customers down, and "Sẵn sàng" stands there four times or more.
- The same list already has a row of the kind the owner wants: `StrangersSummaryRow` (44 px circle with an icon, title, second line, badge), shaped like a conversation.
- The panel starts the feature: its `OnAttachedToVisualTree` executes `AgentStatus.StartCommand`. Without that nothing loads and no push is heard.
- `AgentStatus.CanUse` (permission to read) decides whether the panel shows, `CanViewTeam` (permission to assign) whether the team does.

## Decided

The owner asked (2026-12-25) for a row like any other message in the list, that shows the details when it is pressed.

1. **Row.** In the customer section only, above `StrangersSummaryRow` and with its measures, hover and corner radius. A circle with an icon, the title "Trạng thái nhận khách", and a second line with the own status. A small dot on the circle has the status colour. For a member who may see the team the right side says how many are available of how many, for example "2/3 sẵn sàng". While the own status is Away or Locked the second line is set apart from the muted colour, so that nobody forgets it. Colour is never the only sign: the word is always there.
2. The row does not show where the strangers row would not either for reasons of the list (a typed search, the open strangers folder). It shows with any filter tab, also when the list is empty, and only with `CanUse`.
3. **Details.** Pressing the row opens a dialog of the app's usual kind (`DialogBehavior`: Escape, focus, Android Back, press outside, a close button; the full width on a phone). It holds the two choices, the texts for a lock by the manager, a refusal and a failure, and, with `CanViewTeam`, the counts and the team, which scrolls inside the dialog. A dialog and not the message pane: a room that is open behind it keeps its state, and is not marked as read by a page that covers it.
4. A team member takes one line: dot, name, the status word, "Ngoại tuyến" only when offline, and the unreplied count when there is one. The own row is marked by the text the app already uses for the member, if there is one.
5. The dialog closes when `CanUse` is lost. Nothing else about the feature changes: same calls, same optimistic change with its revert, same order of the team. A failure of the own change stays readable in the dialog and is cleared by the next try.
6. The start moves with the row so that it happens once, also when the row is hidden at first because the permission comes later.
7. The old panel view and texts nothing uses any more are deleted.

## Definition of done

- In the customer section the list begins with one row for the status; no panel is left. Not in the internal section, not without the permission.
- A push, or a change made in the dialog, changes the row's words, dot and count without opening anything.
- Pressing the row, by mouse, touch and keyboard, opens the dialog; Escape, Back, the close button and a press outside close it, and the focus returns to the row.
- With 30 team members and a window 360 wide, the dialog fits the screen and its team scrolls; long names are cut with an ellipsis and never push the status word out.
- The row has a name for screen readers that includes the own status.
- Texts in `vi-VN` and `en-US`; colours only from `ThemeResources` keys, readable in the light and the dark theme (`ThemeContrastTests` for a new pair).
- Screenshots of the headless views, light and dark, wide and 360 px, are looked at by the executor and attached to nothing; the PR says what they show.

## Constraints

- D11: the app's own blue look. D9 and D10 are untouched: no server change, no new packet.
- `LayerDependencyTests`, `ClientColorGuardTests`, `DeadCodeGuardTests` and the resx parity tests stay green without new exceptions.
- Tests go through the real `ConversationListView` and `WorkspaceView`, not only the view model: the start, the opening, the closing and the permission loss each have one that fails without its line.

## Verification

`Nx.UI.Tests` and `Nx.Architecture.Tests` in full.

## Out of scope

The portal's availability page, a duty schedule, the meaning of "online", the notice about channel accounts.
