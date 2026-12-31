# 765 — Quiet placeholders while chats and messages load, and photos that do not jump

> **Type:** feat
> **Scope:** `ui`
> **Depends on:** none. 764 and 767 build on the same views later; 751 edits the timeline's view models
> **Declared paths:**
> - new `ui/Nx.UI.Components/Controls/SkeletonRows.cs`, a new timing helper in `ui/Nx.UI.ViewModels/Common/` or beside its users
> - `ui/Nx.UI.Components/Themes/ThemeResources.axaml` (its colour keys), `Views/ConversationListEmptyView.axaml`, `Views/ConversationTimelineView.axaml(.cs)`, `Views/ConversationListView.axaml` (at most the filter tabs' visibility; 761 owns the rest)
> - `ui/Nx.UI.ViewModels/Workspace/Conversations/ConversationListViewModel*.cs`, `Workspace/Rooms/RoomOpener.cs` and the room's loading state
> - `ui/Nx.UI.Components/Controls/AttachmentPreviewControl.axaml(.cs)`, `ThumbnailImage.cs`
> - `ui/Nx.UI.Showcase/`, `ui/Nx.UI.Core/Resources/`, `ui/Nx.UI.Core/Localization/` (only if a text is missing)
> - `tests/app/`

## Context

The owner asked on 2026-12-31 for better skeleton loading. The app has none today: a wait is blank, one grey line in the middle, or a wrong empty text. This prompt makes the shared control and uses it in the two places everybody sees. Contacts and CRM follow in their own prompts.

## Findings (master 08b46034)

- First load of the chat list: one grey line, and the filter tabs are missing until the data comes (`ConversationListEmptyView.axaml:9`).
- A conversation with nothing stored: an empty area, no sign of loading (`RoomOpener.cs:153`).
- A customer's photo has no size on the wire (`OmnichannelModelMapper.cs:176`, 0 by 0). It stands 44 high while it loads and 204 after, so the messages jump for every photo. Internal photos carry their size and do not jump.
- Cost per frame of 11 placeholder rows, measured: static 0.00 ms; one opacity pulse 3.8 to 4.0; a pulse per block 4.4 to 4.6; a moving band 6.0 to 6.4. Anything endless keeps the frame loop running and costs battery.
- Contrast: `Nx.SurfacePill` is invisible on the light chat background (1.01). `Nx.Border` on the list background gives 1.29 light and 1.20 dark, `SurfaceRaised` in a chat 1.17 and 1.13.
- Real phone chat row: 72 high, 74 pitch, avatar 48. Desktop: avatar 44.

## Tasks

1. `SkeletonRows`: one control that draws its blocks in `Render`. No child controls, no animation, no transition, no hit test, hidden from screen readers. Two kinds now: chat row (phone and desktop sizes) and message bubbles aligned to the bottom. No kind without a use.
2. Timing on `TimeProvider`, in one helper: nothing new for 200 ms and what was there stays; then the placeholder, for at least 300 ms once shown; a failure shows at once.
3. Chat list and customer inbox: the placeholder stands where the rows will stand. The filter tabs are there from the start and do not move when rows come.
4. A conversation with nothing stored shows the bubbles after the delay. Never with stored messages, never on a reconnect or a refresh. The first real rows replace them at the bottom without a scroll jump.
5. A photo of unknown size gets a fixed 4:3 tile, and the picture is fitted inside it (whole picture, no crop). Its height does not change when the picture arrives, fails or is loaded again. A photo of known size is unchanged. Check the grouped and the quoted form too.
6. Loading, empty and failed exclude each other. One polite announcement "Đang tải…", only when the placeholder is really shown.

## Definition of done

- Tests: the control adds one visual and nothing that animates; its pitch equals the real row's height within 1 px for each kind and size; an answer within 200 ms of fake time never shows it; shown, it stays 300 ms; a failure is not delayed; each pair of loading, empty and failed; no placeholder over stored rows or on a reconnect.
- Tests: a photo row of unknown size keeps its height through waiting, picture and failure, and the reader's place in the list stays.
- Colours come from theme keys, light and dark. Pictures (invented data) at 360 and 1320: list, conversation, photo waiting and shown, portrait and landscape.
- UI tests and `tests/architecture/Nx.Architecture.Tests` pass, in parts by filter if one run ends the test host; list every part. A draft pull request with green `CI gate`.
