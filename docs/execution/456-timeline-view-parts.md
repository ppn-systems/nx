# 456 — Split the conversation timeline view by responsibility

> **Type:** refactor
> **Scope:** app
> **Depends on:** nothing (PR #590 is on `master`). Prompt 457 splits `ConversationDetailsView` at the same time; do not touch that view.
> **Declared paths:**
> - `ui/Nx.UI.Components/Views/ConversationTimelineView.axaml`, `ui/Nx.UI.Components/Views/ConversationTimelineView.axaml.cs`
> - new files under `ui/Nx.UI.Components/Views/Timeline/` and `ui/Nx.UI.Components/Views/Composer/`
> - `ui/Nx.UI.Components/Views/WorkspaceView.axaml.cs`, `ui/Nx.UI.Components/Services/VisualScreenCaptureService.cs`, only where they reach into the view
> - `tests/app/Nx.UI.Tests/**`

## Findings

`ConversationTimelineView.axaml` has 2657 lines (the largest file of the client) and holds unrelated screens: the header, the pinned banner, the banners above the timeline, the message list with its three message templates, the inbox error strip, the composer from its suggestions to the compact tools grid, and the dialogs for edit and recall. Its code-behind (470 lines) mixes the scrolling of the list with the text input of the composer.

The desktop and the compact composer repeat whole blocks (tool buttons, quick replies, sticker and emoji pickers), and the message templates repeat the action buttons of a message.

## Tasks

1. Give each responsibility its own `UserControl` with its own code-behind: at least the header, the banners, the message list, the composer, and the message dialogs. What is left in `ConversationTimelineView` places them.
2. Where a part is still large, split it once more along the view models that exist since PR #590 (`Attachments`, `Autocomplete`, `Formatting`, `Panels`, `QuickReplyLibrary`, …).
3. A block that is really the same twice exists once. Blocks that only look alike stay apart; say which ones in the PR.
4. The code-behind moves with the control it serves. The parts do not reach into each other's named elements; what one needs from another goes through the view model or an event of the parent.

## Constraints

- Nothing changes for the member: layout, order of focus, keyboard, automation names, texts, styles and compact layout stay.
- Vietnamese IME handling (preedit, composing state, Enter while composing) moves unchanged; it was tuned by hand.
- The list stays virtualized: no wrapper that measures it without a height, no template that builds more controls per message than today.
- Compiled bindings with `x:DataType` everywhere, no reflection binding. No view model changes.
- Styles that several parts need move to one shared place, not into copies.
- A test that names the file of a moved binding follows the move. A test that only pins the text of an `.axaml` file and proves no behaviour may be deleted; list each one in the PR.

## Definition of done

- [ ] No `.axaml` file of the result has more than about 600 lines; name and justify any that has.
- [ ] Headless tests for sending, mentions, history strip, banners and dialogs pass with changes to how a control is found only.
- [ ] The rendered view is compared before and after at desktop and compact width, in light and dark, with messages of each kind and an open quick-reply panel. Say how it was compared and list every difference.
- [ ] The number of controls created for one message row is not higher than before.
- [ ] Every `Verification` command exits `0`.

## Verification

```bash
dotnet build app/Nx.Desktop/Nx.Desktop.csproj -c Release
dotnet test tests/app/Nx.UI.Tests/Nx.UI.Tests.csproj -c Release --verbosity minimal
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
```

## Out of scope

- New looks, new features, the view models, `ConversationDetailsView`. Report a fault you find; do not fix it here.
