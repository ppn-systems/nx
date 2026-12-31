# 768 — The contacts say whether they load, failed or are empty

> **Type:** feat
> **Scope:** `ui`
> **Depends on:** 763, 765, 767 and 769 (merged). In parallel: 809 (`ChannelFriendInviteSessionService`) and 810 (`LocalStore`, `StoredMessage`, services in `app/Nx.Shell/Services/`); keep out of their files; 807 changes `SectionScene` and `PictureScene` in the test fixtures. One after the other, in any order: 766 (both resx files, `LocalizationService.Strings.cs`) and 771 (`WorkspaceViewModel.cs`, the redraws after a contacts read). 770 changes the list control of these views later
> **Declared paths:**
> - `ui/Nx.UI.ViewModels/Workspace/Contacts/`, `ui/Nx.UI.ViewModels/Workspace/Sections/SectionSwitcher.cs`, `ui/Nx.UI.ViewModels/Workspace/WorkspaceViewModel.cs` (building and closing the contacts only)
> - `ui/Nx.UI.Components/Views/Contacts/`, `ui/Nx.UI.Components/Views/ContactsView.axaml`, `ui/Nx.UI.Components/Controls/SkeletonRows.cs` (one new kind)
> - `ui/Nx.UI.Core/Resources/Strings*.resx`, `ui/Nx.UI.Core/Localization/LocalizationService.Strings.cs`
> - `tests/app/Nx.UI.Tests/**`

## Context

The owner asked on 2026-12-31 for better loading states. Chats, messages and the CRM have them (765, 769). The contacts still say "Chưa có bạn bè." while nobody has answered yet, and also when the read failed.

## Findings

Read at `649e92f9`.

- **Done by 763, do not build again:** a refused read gives `ContactsSnapshot.Empty` with `IsAnswered` false, and `ContactsViewModel.RefreshAsync` (:181) then keeps friends, requests and badge. `ContactConversations.SyncStrangerFlags` (:50) and `GetRelationship` wait for `IsKnown`. `UnansweredContactsTests` proves the refused read, also after a restart.
- The store keeps the stranger flag of a room, not the friends. There are no stored rows to show first, so the first read of a session always has a wait.
- `IsKnown` (:176) tells no view that it changed, and nothing says whether a read runs or failed.
- `FriendsListViewModel.HasNoFriends` (:115) is only `TotalFriendsCount == 0`; the text at `FriendsTabView.axaml:158` hangs on it, and the heading (:53) says "Bạn bè · 0". The same for `HasNoIncomingRequests` and `HasNoOutgoingRequests` (`FriendRequestsTabView.axaml:60-66`, `:162-169`) and `HasNoGroupInvitations` (`GroupInvitationsTabView.axaml:61-68`).
- `SectionSwitcher.SwitchAsync` (:248) reads the contacts each time they are opened. When that read throws (no connection, no answer in time), the exception leaves the command and `UIFaultBoundary` shows its notice. The page behind still says that there are no friends.
- `RefreshAsync` has several callers and its reads overlap. They are applied in the order of their answers, so an older answer that comes last can bring back a friend who was just removed.
- `LoadingPlaceholder` has the timing (200 ms, then at least 300 ms; `Stop` takes it away at once). In the chat list rows and a failure take it away at once; only a "none" text waits for its minimum. `ConversationListViewModel.Empty.cs` and `ConversationListEmptyView.axaml` show the use, the retry button and the polite announcement.
- A friend's row is 64 high on a phone and about 56 on desktop, with a margin of 2 above and below and a picture of 40. No `SkeletonKind` has that size.

## Tasks

1. One state for the contacts, in `ContactsViewModel`, for as long as no read of the session was answered: **loading** while a read runs, **failed** when the last running read ended without an answer (refused, thrown or cancelled). After the first answer the contacts are **known** and stay so. "None" is said only then. Before the first read has started nothing is said.
2. The tabs friends, friend requests and group invitations show that state, from one shared piece of view:
   - loading: after the delay a skeleton of friend rows in the friends tab, and the line "Đang tải…" in the two tabs of cards. One polite announcement, only when it is really shown.
   - failed: "Không tải được danh bạ." and "Thử lại" (reuse the text of the chat list's button). The button is at least 44 high on a phone.
   - known: rows show at once in their tab. The skeleton's minimum time holds only in front of a "none" text, for each tab by itself: friends must not wait because there are no requests.
   - not known: no text "none" and no count of 0. The headings of the friends and of the invitations stay without a number (`ContactsTabFriends`, `ContactsNavGroupInvitations`): the friends heading stands above the search line, which would jump without it. The two headings of the requests are not shown.
   - The tab of joined groups comes from the rooms and stays as it is.
3. "Thử lại" reads the contacts again, once however often it is pressed. A reconnect and opening the contacts read them too, as today, and an answer ends the failure without a press.
4. A read that fails while the contacts are not known is told by the state alone: opening the contacts or pressing "Thử lại" lets no failure out, so no second notice covers the page. `SaveCall.RunAsync` is the house way: it still hands a defect to the fault boundary to be recorded. It lets a real cancellation through, which the boundary keeps silent; the state must still say failed.
5. Once known, a failed read changes nothing on the page: rows, badge and flags stay, no skeleton and no failure over them. The notice of today stays.
6. Of overlapping reads, an answer older than the one already applied is dropped. A newer read that fails does not keep the older answer out. A dropped answer still redraws the views and the list, as a refused one does today: the rooms may be new.
7. The placeholder is closed with the workspace; no timer shows anything afterwards.

## Constraints

- `RefreshAsync` goes on throwing to its callers. `WorkspaceLoader` decides by it whether a first load with nothing stored failed; do not change that and do not edit the loader.
- No friend, request or invitation is written to the device, and no new question goes to the server.
- The search, sort and filter line of the friends tab stays in place in every state, so that nothing jumps when the rows come.
- Not `IsAnswered = true` on an empty snapshot, and no second timing beside `LoadingPlaceholder`.

## Definition of done

- [ ] On a fake clock, at phone and desktop width: an answer within 200 ms never shows the skeleton; a slow one shows it, and its rows at once; a slow empty answer shows "Chưa có bạn bè." only after the skeleton has had its time; a failure shows at once.
- [ ] While held and after a failure, none of the three tabs shows a "none" text or a 0. Never two of loading, failed, empty and rows are visible in a tab, and after the delay exactly one is (once known, each section of the requests tab counts by itself). With friends and no requests, the friends show at once.
- [ ] Refused, thrown and cancelled first reads each show the failure; "Thử lại" pressed twice during one read asks once; its answer shows the rows. A reconnect with an answer ends the failure too.
- [ ] `SwitchSectionCommand` to the contacts, with a read that times out and nothing known, ends without an exception. With contacts known it still throws, as today.
- [ ] With 6 friends known, a refused and a thrown read leave the 6 rows (the same row objects), the badge, the main list and the stranger banner as they were, with no skeleton.
- [ ] Two overlapping reads answered in the wrong order show the newer one; with the newer one refused, the older answer is shown.
- [ ] The new skeleton kind has the pitch of two real friend rows of one letter, at most 1 px apart, at both widths. On desktop the search line does not move between the states.
- [ ] Closing the workspace during a held read shows nothing later.
- [ ] `UnansweredContactsTests`, `WorkspaceRefreshOrderTests` and `ContactsFriendsProjectionTests` pass with their expectations unchanged; a changed constructor call is fine.
- [ ] Both resx files have the new text. Pictures of loading, failed and empty at 360 and 1320 in both themes, with invented names, looked at by you.
- [ ] All parts of `Nx.UI.Tests` (one after another) and `tests/architecture/Nx.Architecture.Tests` pass; a draft pull request with a green `CI gate`.

## Out of scope

- Replacing only the changed rows of the friends list, and the reuse of rows: 770. Fewer reads of the contacts.
- `ContactSessionService` also stores the stranger flags in the order of the answers. The next read corrects them.
