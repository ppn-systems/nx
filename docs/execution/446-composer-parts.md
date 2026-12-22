# 446 — The composer view model is split by responsibility

> **Type:** refactor
> **Scope:** ui
> **Depends on:** PR #585 (merged)
> **Declared paths:**
> - `ui/Nx.UI.ViewModels/Workspace/Composer/**`
> - `ui/Nx.UI.ViewModels/Workspace/WorkspaceViewModel.cs`, and other view models only at a call to a moved member
> - `ui/Nx.UI.Components/**`, only where a binding or a handler names a moved member
> - `ui/Nx.UI.Showcase/**`, `app/**`, only at a call to a moved member
> - `tests/app/Nx.UI.Tests/**`

## Findings

`MessageComposerViewModel` has 1414 lines and holds several things that change for different reasons: the text, its draft and the sending; the tray of pending attachments with picking, pasting, screenshots and folders, kept per room; text formatting; the panels of the mobile layout; the suggested clipboard link; the suggestions and mentions; the typing signal. `ComposerMentionTracker`, `RoomDraftStore` and `ComposerAutocompleteEngine` were taken out before; the rest was not.

## Tasks

1. Take out the parts that have state of their own and a clear edge. The attachment tray is the largest: pending items per room, the pickers, paste, screenshot, the limits and the refusals. Then judge formatting, the mobile panels, the clipboard link and the typing signal by the same test. A part that would only forward calls stays where it is.
2. Views bind to the part itself. No forwarding properties and no second name for the same thing.
3. What remains in `MessageComposerViewModel` is the text, the draft, the mode, the quote and the sending, with members ordered as elsewhere: fields, constructor, properties, methods.
4. Delete what nothing uses. Keep behaviour the same; a fault you find goes into the PR body, not into this diff.
5. Tests follow the code: a test of a part constructs the part, not a whole workspace, where that makes it simpler. Delete tests that only repeat another.

## Definition of done

- [ ] No type in the folder holds two of the responsibilities above, and none of the new ones needs the whole `MessageComposerViewModel`.
- [ ] Draft and tray stay with their room when the member switches rooms while a file is being picked or a message is being sent. The existing tests for this still pass, unchanged except for names.
- [ ] Vietnamese input: `ComposerPreeditText` still enables sending before the word is committed.
- [ ] Every changed binding is compiled (`x:DataType`), and a headless test opens the composer in the desktop and the compact layout.
- [ ] The PR body lists each new type with its reason to change in one line, and the line counts before and after.
- [ ] Every `Verification` command exits `0`.

## Verification

```bash
dotnet build app/Nx.Desktop/Nx.Desktop.csproj -c Release
dotnet test tests/app/Nx.UI.Tests/Nx.UI.Tests.csproj -c Release --verbosity minimal
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
```

## Out of scope

- Any change a member can see, the message timeline, contacts and the omnichannel panels (prompt 445 changes them at the same time).
