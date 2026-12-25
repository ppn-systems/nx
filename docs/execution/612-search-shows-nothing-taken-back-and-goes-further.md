# 612 — search shows nothing that was taken back, says why a hit did not open, and goes further back

- **Type:** fix
- **Scope:** client (chat search)
- **Depends on:** none
- **Declared paths:**
  - `ui/Nx.UI.ViewModels/Workspace/Conversations/SidebarMessageSearchViewModel.cs`
  - `ui/Nx.UI.ViewModels/Workspace/Conversations/SidebarMessageHitViewModel.cs`
  - `ui/Nx.UI.ViewModels/Workspace/Rooms/RoomInChatSearchViewModel.cs`
  - `ui/Nx.UI.ViewModels/Workspace/Rooms/RoomCloser.cs`
  - `ui/Nx.UI.ViewModels/Workspace/SessionEvents/RoomSessionEvents.cs`
  - `ui/Nx.UI.ViewModels/Workspace/State/**`
  - `ui/Nx.UI.ViewModels/Workspace/Timeline/**`
  - `ui/Nx.UI.ViewModels/Workspace/WorkspaceViewModel.cs`
  - `ui/Nx.UI.Components/Views/ConversationListView.axaml`
  - `ui/Nx.UI.Core/Resources/Strings.resx`, `Strings.en.resx`, `ui/Nx.UI.Core/Localization/LocalizationService.Strings.cs` (only if no existing text fits)
  - `tests/app/Nx.UI.Tests/**`

## Findings (read on `origin/master` 81dfa9df; nothing was reproduced)

1. **A recalled message stays readable in the results.** Both searches copy the text into their hits. Hits leave only when a disappearing message ends (`MessageTimelineViewModel.DropEnded` → `InChatSearch.Remove`, `MessagesEnded` → `messageSearch.Remove`). Nothing removes a hit when its message is recalled, hidden "for me", when the member clears the history of that room, leaves it, is removed from it, or it is deleted; only customer conversations have such a rule (`CustomerAccessSessionEvents`). The server leaves these messages out of a new search, so only results already on screen are wrong.
2. **A hit that cannot be opened gives no answer or an untrue one.** `TimelineRowIntake.LoadMessageWindowAsync` turns every status into `false`, and both searches then say "this message is no longer available", also for a rate limit or a server fault. A lost connection or a timeout throws instead, and `OnJump` discards the task: nothing happens on screen. The jump to a quoted message already does this right (`JumpToReferencedMessageAsync`).
3. **The search over all rooms ends at the newest 30 hits.** `SidebarMessageSearchViewModel` always asks for the first page, and the list neither offers more nor says that there is more. The server and the in-room search already page by `MessageSearchCursor`.

## Decided

- One rule for both searches: a hit leaves as soon as the client learns that its message was recalled, was hidden for this member, or that its room's history was cleared or the room is no longer theirs. It holds for rooms that are not open or not loaded, for the member's own recall and one made by somebody else, and for a recall learned by the catch-up after a reconnect. Hook in where these changes already come together instead of at each button; reuse the two `Remove` methods.
- An answer of a search that was under way may not bring back a message the client already knows as recalled.
- When the last hit leaves, the panel says that nothing was found, unless more pages can be asked for.
- A jump answers with what happened: shown (or overtaken by a newer jump), gone, or failed with a status or an exception. "No longer available" is said only when the server answered and the message is not there. A refusal, a rate limit, a timeout and a lost connection use the texts the quoted-message jump uses, in the notice line of the search. A failed jump keeps the results, and clicking the hit again tries again and clears the old notice. A jump that was overtaken says nothing, also when it fails.
- The sidebar gets "load more" like the in-room search, with the same button text and look. The cursor is the last message the server returned, not the last one shown, because hits of another section are left out: a page of which nothing is shown must still allow the next one. A further page that fails keeps what is shown and allows another try. A newer query overtakes a page under way. Customer sections stay not searched.
- Edited messages keep the text the search found; that is accepted.

## Definition of done

- [ ] For both searches: recall by push of a room that is not open, own recall, recall learned by catch-up, hide for me, history cleared, room left, member removed, room deleted. Each has a test that goes through the workspace and its session events, not only through `Remove`.
- [ ] A search answer that arrives after the recall does not show the message.
- [ ] Jump: gone, forbidden, rate-limited, fault, timeout, disconnected and overtaken, for both searches, each with the text shown.
- [ ] Load more in the sidebar: next page appended, cursor from the last returned message when the page was partly or wholly filtered out, end of the results, failure and retry, a new query meanwhile; and a headless test that the button shows and works, reachable by keyboard and named for a screen reader.
- [ ] Each test fails when its production line is reverted.

## Constraints

- No message text in logs. No wire or server change. In-room search keeps its behaviour otherwise, and an overseen room is still never read by a jump.
- New texts, if any, in both languages.

## Verification

`Nx.UI.Tests` and `Nx.Architecture.Tests`, plus a build of `app/Nx.Desktop`.

## Out of scope

Searching customer messages, the "only with files" filter, ranking, server cost of a long history.
