# 267 — Align message attachment cards to the bubble's leading edge

> **Type:** fix
> **Scope:** `ui/timeline` (`AttachmentPreviewControl`)
> **Depends on:** none
> **Declared paths:**
> - `ui/Nx.UI.Components/Controls/AttachmentPreviewControl.axaml`
> - `tests/app/Nx.UI.Tests/AttachmentAlignmentHeadlessTests.cs` (new)

## Context

Owner bug report (screenshot): in the chat timeline, a message's attachment (image preview card, or file card with name, size, "Trên Cloud", folder and download buttons) is centered horizontally inside the message bubble whenever the bubble is wider than the attachment, for example when a long text line or a quote-reply block sits above it. It must hug the bubble's leading (left) edge, flush with the text, as in ordinary chat apps. Both the incoming and own-message bubbles embed the same control, so one fix in the control covers both. This is a pure layout fix: no contract, DB, localization or ViewModel change.

## Findings

- Verified: the control's root content is a `StackPanel` with `MinWidth="260" MaxWidth="344"` and no `HorizontalAlignment` — `ui/Nx.UI.Components/Controls/AttachmentPreviewControl.axaml:8-11`. A `Stretch` child with a `MaxWidth` smaller than the available width is centered by Avalonia, which is the bug. The `UserControl` root itself (`:1-7`) sets no alignment, so it stretches to the bubble content width.
- Verified: the incoming bubble (`Grid MaxWidth="620"` > `Border Padding="13,9"` > vertical `StackPanel Spacing="5"`) holds `QuoteReplyCardControl`, `RichMessageTextControl`, then `AttachmentPreviewControl` — `ui/Nx.UI.Components/Views/ConversationTimelineView.axaml:568-599`. The own-message bubble has the identical structure — `ConversationTimelineView.axaml:971-986`. Neither wrapper sets alignment on the attachment control.
- Verified: the text is already left-aligned: `RichMessageTextControl` is a `UserControl` wrapping a `SelectableTextBlock` with `TextWrapping="Wrap"` and no alignment overrides — `ui/Nx.UI.Components/Controls/RichMessageTextControl.axaml:1-7`. `QuoteReplyCardControl` stretches with `HorizontalContentAlignment="Left"` — `ui/Nx.UI.Components/Controls/QuoteReplyCardControl.axaml:11-12`. So "leading edge" is the left edge in both bubble templates (own-message text is left-aligned inside the bubble too; only the bubble itself is right-aligned in the row).
- Verified: inside the card, the preview `Border` (`:13-17`) and the info `Grid` (`:62`) stretch to the `StackPanel` width, and the preview image/video buttons stretch within that `Border`; they only need the card itself aligned. Image/video content is centered inside the 344-wide card, which is intended and unchanged.
- Verified: headless tests host this control directly in a `Window` — `tests/app/Nx.UI.Tests/AttachmentSingleActionTests.cs:30-45` (`[Collection("Headless")]`, `SharedHeadlessSession.Instance.Dispatch`, `HeadlessWindows.Track`, `Pump()` at `:374`), and build a `MessageEntryViewModel` with an attachment via `CreateEntry` (`:335-352`, private). The existing `AttachmentCardStructureTests` (`tests/architecture/Nx.Architecture.Tests/AttachmentCardStructureTests.cs`) already inspects this control; it must keep passing unedited.
- Suspected: none of the other containers in the two bubble templates (reaction row, `msg-meta` row) show the same defect; the report concerns only the attachment card. The executor confirms by checking the screenshot-relevant children in the two templates are not wrapped in a centering container, and reports (does not fix) anything else found.

## Tasks

1. In `ui/Nx.UI.Components/Controls/AttachmentPreviewControl.axaml`, give the root `StackPanel` (`:8`) `x:Name="AttachmentCard"` and `HorizontalAlignment="Left"`. Do not edit `ConversationTimelineView.axaml` (it is not needed and is shared by other prompts).
2. Create `tests/app/Nx.UI.Tests/AttachmentAlignmentHeadlessTests.cs` (namespace `Nx.UI.Tests`, standard 2-line header, `[Collection("Headless")]`, `public sealed class AttachmentAlignmentHeadlessTests`). Each test runs inside `SharedHeadlessSession.Instance.Dispatch(...)`, tracks its window with `HeadlessWindows.Track`, calls `window.Show()`, pumps like `AttachmentSingleActionTests.Pump`, and closes the window in `finally`. Build the entry with a small private helper copying the `MessageEntryViewModel` construction from `AttachmentSingleActionTests.CreateEntry` (`:335-352`; do not edit that file). Host: a vertical `StackPanel { Width = 620 }` containing, in order, a `TextBlock` with a long wrapped line (stands in for the text row) and `new AttachmentPreviewControl { DataContext = entry }`, simulating a bubble much wider than the 344 px card.
   - `FileAttachment_InWideBubble_LeftEdgeEqualsTextLeftEdge`: PDF attachment (`ChatAttachmentPreview.Create(Guid.NewGuid(), "Ke_Hoach.pdf", "application/pdf", 655360)`, preloaded). Find the visual descendant `StackPanel` named `AttachmentCard`; compute its left via `TranslatePoint(new Point(0, 0), host)` and assert it equals the `TextBlock`'s left (0) within 0.5 px, and that `AttachmentCard.Bounds.Width` is less than 620 (proves the bubble really is wider, so the test would fail under centering: left would be about 138).
   - `ImageAttachment_InWideBubble_LeftEdgeEqualsTextLeftEdge`: same assertions with an image attachment (`"a.png"`, `"image/png"`, 2048, preloaded) so the preview-area variant is covered.
3. No other edits. Confirm the existing `AttachmentCardStructureTests` and `AttachmentSingleActionTests` still pass.

## Constraints

- Follow `avalonia-client`, `csharp-aot`, `testing`, `do-not-do`, `review-gates`: 2-line PPN Systems Apache-2.0 header, explicit types (no `var`), `this.` on instance members, no `Nx`-prefixed type names.
- Plausible wrong fix: setting `HorizontalAlignment` in each of the two `ConversationTimelineView.axaml` templates, or `HorizontalContentAlignment` on the `UserControl`. The first duplicates the fix and edits a hot shared file; the second does nothing because the centering happens on the inner `StackPanel` (`MaxWidth` + `Stretch`). Another wrong fix: removing `MaxWidth="344"`, which would stretch cards to the full 620 px bubble.
- Do not add line-count tests or any per-file size assertion. The behaviour lock is the headless layout test above; no structural XAML-string test is needed because a layout test is possible.
- Never weaken or skip existing tests. Executors have no Docker; this prompt needs none.
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue, not an ad-hoc change.

## Definition of done

- [ ] `AttachmentPreviewControl.axaml` root `StackPanel` has `x:Name="AttachmentCard"` and `HorizontalAlignment="Left"`; `MinWidth="260"` and `MaxWidth="344"` are unchanged.
- [ ] `AttachmentAlignmentHeadlessTests.FileAttachment_InWideBubble_LeftEdgeEqualsTextLeftEdge` passes: in a 620 px wide host, `AttachmentCard` left equals the text left (0, tolerance 0.5 px) and its width is under 620; it fails if `HorizontalAlignment="Left"` is removed (left would be about 138).
- [ ] `AttachmentAlignmentHeadlessTests.ImageAttachment_InWideBubble_LeftEdgeEqualsTextLeftEdge` passes with the same assertions.
- [ ] `AttachmentSingleActionTests`, `VideoAttachmentTests` and `AttachmentCardStructureTests` still pass; all verification commands exit `0` with `0 Warning(s), 0 Error(s)`.

## Verification

```pwsh
# Run sequentially, never in parallel; target .csproj directly:
dotnet build ui/Nx.UI.Components/Nx.UI.Components.csproj -c Release
dotnet test tests/app/Nx.UI.Tests/Nx.UI.Tests.csproj -c Release --verbosity minimal
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
```

## Out of scope

- `ConversationTimelineView.axaml`, bubble sizing, `MaxWidth="620"`, the reaction row, the metadata row, quote-reply card layout.
- Right-aligning attachments in own messages (text is left-aligned in both bubbles, so the attachment stays left).
- Any ViewModel, localization, contract or DB change.
