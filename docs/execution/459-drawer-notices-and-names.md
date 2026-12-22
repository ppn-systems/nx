# 459 — One save-failed notice, and a name for every icon button

> **Type:** fix
> **Scope:** ui
> **Depends on:** prompt 456 (`ConversationTimelineView.axaml` is being split) for the timeline and composer files only. Do everything else first; touch those files only after 456 is on `master` and merged into this branch.
> **Declared paths:**
> - `ui/Nx.UI.Components/**/*.axaml`, and the code-behind of a view only where a name cannot be bound
> - `ui/Nx.UI.Core/Localization/**`, `ui/Nx.UI.Core/Resources/**` (or where the `.resx` files and the localized text class are)
> - `tests/app/Nx.UI.Tests/**`, `tests/architecture/Nx.Architecture.Tests/**`

## Findings

- `Views/Details/IdentityCardView.axaml` shows the save-failed notice of mute and of pin twice: one pair after the customer action bar and one after the internal one. Only the bars depend on the kind of room, the notices do not. `PrivacySectionView.axaml` shows the notice of `Room.RoomActions.SaveFailed` a third time.
- `Room.RoomActions.SaveFailed` is one flag for pin and hide, so the notice does not appear only beside the switch that failed.
- `Views/CustomerChannelsCardView.axaml` keeps its own copy of the expandable section header that `Views/Details/SectionHeaderButton` now provides.
- The button that removes an assignee (`Views/Details/AssigneeSectionView.axaml`) holds only an icon. It has a tooltip and no automation name, so a screen reader reads nothing useful. Nothing checks this for the rest of the views.
- The section header does not tell a screen reader whether the section is open.

## Tasks

1. A failed save shows one notice, near the control the member used, for customer and internal rooms.
2. `CustomerChannelsCardView` uses `SectionHeaderButton`. Move the control out of `Details/` if it then has users outside it.
3. Every button without visible text has an automation name in the member's language, in all views of `ui/Nx.UI.Components`. Use the text of its tooltip where it has one; a name says the action, and for a row also its object where the view model already has it.
4. The section header exposes its open or closed state to assistive technology, if Avalonia 12 offers a way without a custom peer of more than a few lines; otherwise leave it and say so.
5. A test over all views that fails for a button with neither text nor automation name, and names the file and line.

## Constraints

- Nothing looks different apart from the removed duplicate notices.
- No phone number, customer name or message text goes into an automation name that is not already visible in the same row.
- The guard has no list of exempt files. A button it cannot judge (content from a template) is resolved in the markup, not exempted.
- New text goes into both languages.

## Definition of done

- [ ] A test per kind of room: a failed mute, a failed pin and a failed hide each show exactly one visible notice in the open drawer; it fails on `master`.
- [ ] The guard of task 5 passes, and fails when one name is removed.
- [ ] The section header exists once in the tree.
- [ ] Every `Verification` command exits `0`.

## Verification

```bash
dotnet build app/Nx.Desktop/Nx.Desktop.csproj -c Release
dotnet test tests/app/Nx.UI.Tests/Nx.UI.Tests.csproj -c Release --verbosity minimal
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
```

## Out of scope

- The admin portal, colours and contrast, keyboard order, view model changes beyond what task 1 needs (list them as a follow-up).
