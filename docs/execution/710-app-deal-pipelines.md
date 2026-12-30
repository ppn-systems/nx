# 710 — Several pipelines in the app: board, closing columns, own pipelines

> **Type:** feat
> **Scope:** `ui`, CRM section and customer care of the Avalonia app
> **Depends on:** 709 merged. In parallel: 711 (the same for the portal) and the staff prompts 714 to 719. `ui/` and `app/` are yours alone; `wasm/`, `tests/wasm/` and `docs/deploy/` are not yours. With 711 you share one file, `DeadMemberAllowList.cs`: delete only the entries your callers make needless and add none beside them. When you merge `master`, keep the deletions of both sides; `AllowList_HoldsNoEntryThatIsNoLongerNeeded` names what is left over. The staff prompts may add lines to it and to `ClientGuardCoverageTests`; keep theirs.
> **Declared paths:**
> - `ui/Nx.UI.{Core,Storage,ViewModels,Components,Showcase}/`
> - `app/Nx.Shell/Services/{Omnichannel,Session}/`
> - `tests/app/Nx.UI.Tests/`
> - `tests/architecture/Nx.Architecture.Tests/DeadMemberAllowList.cs`, `ClientColorGuardTests.cs`

## Context

The owner on 2026-12-30: one set of steps for everybody is wrong, each person works with other statuses and another life cycle. 709 gave the server several pipelines ("quy trình"), each with its own steps. This prompt brings them into the app (D14). The board always ends with "Có đơn" and "Không mua"; dropping a card there asks for the amount or the reason, and only then does it count. Shared pipelines are changed in the portal (711), a member's own in the app.

## Findings

The app, verified (709 changed only what had to compile):

- Every step the app shows comes from one `CustomerStageCatalog`, ordered by `SortOrder` alone. It reads once; a step it does not know makes no read and leaves inbox row, card, care line and book without a step. After a failed read `Reload` (reconnect, changed rights) and the retry button do not ask it again, only the next thing that calls `EnsureLoaded`, and a board without columns shows "loading" for ever.
- `CustomerListViewModel` holds one row per contact (`_byContact`); `Fits` and `HomeOf` place it by its open deal or task. A closed deal is neither, and one customer can have two closed deals within 30 days and an open one besides. In `Fits` an empty `StageId` means "any step", because the list is such a column.
- A pushed deal carries no name, conversation, assignee or pipeline, and goes to everybody who may see the customer. `OnDealPush` changes only rows already held.
- `Forget` and `OnConversationGone` clear only the rows and forms of today; a second holder of cards would stay on screen.
- `MoveAsync` returns silently when the target step has no column on screen. In `CustomerColumnView`, dragging and the move menu need `HasStep`.
- A column is at least 264 wide (`SharedColumnsPanel`) and nothing scrolls the board during a drag: with 8 steps the closing columns are off the screen.
- Amount, suggestions, reasons and the 30-day reminder after "Chưa cần" live inside `CustomerCareViewModel`, tied to its customer. The `TaskForm` of the CRM list saves only for `_rescheduled`, a row that has a task; otherwise its save returns silently.
- The view is remembered per `ScopeKey` in `UserPreferences`, and forgotten from two places (`ForgetCustomerView`).
- Archiving moves deals without a push for each. `CustomerListViewModel`, `CustomerCareViewModel` and `ReadRowsOnArchivedStep` notice it by `IsArchived` of the step they hold.
- The number on the CRM tab is the member's own overdue tasks (`CustomerDueBadge`).
- The inbox filter of the app has no step choice (`InboxFilterViewModel`). 698 left it out on purpose.

The server and socket client of 709, merged as 2ac0370f, with the refusal of an archive because of an unseen customer:

- `ListDealStagesAsync` answers the default pipeline only, and so does the callback of `SubscribeDealStagesChanged`. When the event carries no steps (more than 1,000) the client reads them first, and if that read fails the callback never comes: a known limit, not yours to repair.
- `ListDealPipelinesAsync` lists the pipelines the caller may use or change and those any deal of the organization stands in, open or closed, also of a customer the caller cannot see; archived ones last, only the 100 latest. A colleague's empty pipeline is missing, and appears without any steps event when a first customer is moved there.
- The steps of an archived pipeline are **not** archived themselves; only `DealPipelineSnapshot.IsArchived` says so. `CanUse` is false for an archived one, `CanChange` is not. `CanUse` does not look at `omnichannel.conversation.handle`: a reader gets true for a pipeline shared with them.
- `SortOrder` of a step counts inside its pipeline, that of a pipeline inside its owner (the shared ones, or one member's).
- The pipeline is an optional argument of `OpenDealAsync`, `UpsertDealStageAsync`, `GetCustomerTotalsAsync`, `CustomerListQuery` and `ClosedDealQuery`; empty means the default one or any. Forgetting it compiles, and a new step then lands in the default pipeline when a manager makes it. Likewise a `DealPipelineDraft` made without `Personal` is a **shared** pipeline for a manager and `Forbidden` for everybody else; on a rename `Personal` is ignored.
- `OpenDealAsync`: `Forbidden` for a pipeline the caller may not use, `NotFound` for one archived meanwhile, the same answer as for a customer who is gone.
- With a pipeline, `ListCustomersAsync` and the totals leave out customers who have only a task. `Won` and `Lost` cover the last 30 days. `ListClosedDealsAsync` pages by deal, and its rows carry the name.
- `MoveDealStageAsync`: `Forbidden` for a step of another pipeline the caller may not use, `Invalid` for an archived step or pipeline. `ReopenDealAsync` never asks for `CanUse`; its `Conflict` carries the customer's **open** deal, not the one that was to be reopened.
- Writes of pipelines and steps:
  - `Conflict`: the name is in use (make, rename, restore), or open deals need a target (archive without one).
  - `Invalid`: a limit is reached (50 in the organization, 5 of one's own, 8 steps), a name that is empty or longer than 40 characters after trimming, the last active step, renaming, archiving or restoring a step of an archived pipeline, a target that is archived, or an order that does not name every active one once.
  - `NotFound`: a new step for an archived pipeline.
  - `Forbidden` on archiving: the right is gone, the caller may not use the target's pipeline, or, for a caller without `omnichannel.conversation.assign`, an open deal there belongs to a customer they cannot see.
- `ReorderDealPipelinesAsync` takes every active pipeline of the caller.
- The nodes are `omnichannel.pipeline.own` and `omnichannel.conversation.assign`. The app does not know the first: `OmnichannelPermissions` and `OmnichannelPermissionSet.All`, which the showcase uses, lack it.

## Decided

1. **The catalog holds pipelines**, read with `ListDealPipelinesAsync(includeArchived: true)`. It reads again on the push, which is only a signal (do not use the list it carries), and on a step id it does not know, whether from a deal push, a conversation row, a list or the totals. Many signals make one read under way and at most one after it; an id still unknown after a successful read does not ask again until the next push or reconnect.
   - Steps of an archived pipeline, or of one no longer listed, keep their last known name and make the rows that stand there read again once, as an archived step does today.
   - A failed read keeps what was known. With nothing known, board and list say so and offer the retry of today; never an endless "loading" or an empty board.
2. **Chooser** in a line of its own above the filters of board and list: name of the pipeline, then a menu. Usable ones first, then those under "Chỉ xem", in each group the shared ones, the member's own, then others'; a personal one of somebody else names its owner. With one pipeline there is no chooser, unless the member may make their own.
   - Each entry shows how many customers stand there under the current "Chỉ của tôi", from totals read without a pipeline.
   - The board always shows one pipeline, at first the default. The list offers "Tất cả quy trình" besides, and starts with it.
   - Remembered are one pipeline and whether the list shows all. Choosing a pipeline in either view sets it and ends "all"; choosing "all" leaves the board's pipeline as it was. A change of width counts as neither. Ids only, per `ScopeKey`, forgotten at the same two places.
   - A pipeline that is archived falls back to the default. One that is only no longer listed stays on the open board until the member leaves it, then is gone.
   - Another pipeline clears the step filter. In the list of one pipeline a row fits only while its **open deal** stands there.
   - On "Tất cả quy trình" the step filter is grouped by pipeline.
3. **Nobody is lost silently.** The quiet line now counts, under each chip, the customers of all pipelines minus those of the shown one, both from totals of the same "Chỉ của tôi": for example "3 khách khác ở quy trình khác hoặc chưa vào quy trình". It stands on the board and in the list of one pipeline, and opens the list on "Tất cả quy trình" with the same chip. "Nothing for this filter" is not said beside it, and a step filter hides it as today. With one pipeline the words of today stay. The number on the CRM tab stays across all pipelines.
4. **The two closing columns** stand last on every board, with the outcome's name, "30 ngày qua" and the totals' number. Their cards are deals: keyed by deal, newest first, in a holder of their own beside `_byContact`. "Chỉ của tôi" applies; chips and step filter do not. They do not decide whether the board is empty or nothing matches. A card shows the day, and for a lost one the reason; no amount, as decided in 700.
   - **A push never builds a card.** When it puts a deal that is not held into a column of this board, that column reads its first page again, gathered like the totals, and the pages below stay. This holds for the steps too: a customer moved here from another pipeline has no row yet. A push about a held closed deal updates its card, or takes it out when it is open again. Reason `Merged` never shows.
5. **Closing.** Dropping a card, the menu or Ctrl with an arrow opens a dialog: the amount, prefilled with the expected one, or the five reasons. Until it is confirmed the card stays where it was, nothing is sent and no number changes; Escape and "Hủy" leave it so. A deal changed by a colleague meanwhile closes the dialog with the word the care card uses. "Chưa cần" offers the reminder of the care card, with a save of its own, also for a customer without a task or a conversation. Move the shared part of amount and reasons out of `CustomerCareViewModel`; no second copy.
6. **Reopening**: drag back to a step, or menu "Mở lại". The server puts the deal on the **first** step of its pipeline, not where it was dropped, so a drop on another step is two writes, the second with the version of the first answer. If the second fails, the card stays on the first step and the notice says so. If the pipeline was archived, the deal stands in the default one: no second write, say where it went. A customer who has an open deal again answers `Conflict`: "Khách này đang được chăm sóc", not "Vừa có người đổi"; the deal in that answer never replaces the closed card. From one closing column to the other nothing moves: reopen first.
7. **Another pipeline**: "Chuyển quy trình" in the card's menu, in the care card, and beside a chat in a small menu at the end of the care line, which stays one line. One tap on a pipeline moves the deal to its first step with the existing move. Only usable pipelines are offered, and nothing when there is no other. On a board the card goes away and a quiet line names the new pipeline; it is not an error.
8. **Care card** (shown in the customer record): name of the pipeline above the steps, and the steps of **that** pipeline only. "Bắt đầu chăm sóc" names the pipeline it will use when there is more than one: the remembered one if usable, else the default, with a choice beside it. When the opening is refused because that pipeline was archived or withdrawn meanwhile, the pipelines are read again and the card says so; it does not say that the customer is gone.
9. **Rights.** Every change here needs `CanHandle`. A reader sees chooser and closing columns, without drag, menu entry, dialog or "Mở lại", and without the heading "Chỉ xem"; what is offered follows `CanHandle` first, then `CanUse`. For who may handle, a pipeline with `CanUse` false is not offered for opening or as a target, but its cards move, close and leave as today. Never hide or lock a card because of it.
10. **My pipelines**, from the chooser, with `omnichannel.pipeline.own` together with `CanHandle`: make (name, sent with `Personal`; the server adds three steps), rename, order, archive and restore; add, rename, colour, order, archive and restore steps. An archived pipeline offers only its restoring. Only pipelines whose owner is the member, also when a manager has `CanChange` on others. Order by drag and by buttons up and down; an order refused because the list changed is read again.
    - Colours are the eight stored values of `OmnichannelColorMapper`, not the shades of `Nx.LabelColor*`. View models cannot reach that class: move the values to `Nx.UI.Core` and let the mapper read them there. Each has a name for a screen reader; a stored colour outside them stays until changed.
    - The limits of 8 steps and 5 own pipelines are said before the request; the organization's 50 only when the server answers `Invalid` although the app's own checks passed, because the list is not complete.
    - Archiving is tried without a target first; the server's `Conflict` opens the question where the customers go. For a step: another active step of the same pipeline. For a pipeline: another active one with `CanUse`, the default proposed, then its step. A target refused meanwhile asks again with a word.
    - After `Forbidden` on archiving, with or without a target, read the pipelines again. Right gone: the form closes. Target no longer usable: ask again. Otherwise a customer the member cannot see stands there; say so and that a manager can do it: "Ở đây có khách bạn không xem được. Hãy nhờ quản lý chuyển khách đó đi hoặc lưu trữ giúp." Nothing was archived; never the bare "Bạn không có quyền này".
    - Never say "no customers" from the totals: they count only customers the member may see.
    - `Conflict` on making, renaming or restoring means that the name is taken.
    - A pipeline changed elsewhere, or the lost right, closes the form with a word.
11. **Equal step names.** Where several pipelines exist, rows of the book and of the list on "Tất cả quy trình" show "Bán hàng · Mới", on the phone too, whole in tooltip and accessible name. The step choices of the book stand under the name of their pipeline; the choice stays one step. The inbox filter gets no step choice.
12. **During a drag the board scrolls** when the pointer is near its left or right edge.
13. **Phone:** the closing columns are the last two in the line of steps; everything a drag does is in the long-press menu; my pipelines are a page with Back; touch height 44; the chooser fits 320 px in both languages with a name of 40 characters.
14. **Showcase**: two shared pipelines, one of the member's own, one that is only visible, deals in each, closed ones of the last 30 days, a customer with two closed deals; pushes work.

## Constraints

- No name of a pipeline, step or customer in a log or in the preferences.
- Closed cards and the closing dialog go when the rows go: read right lost, access withheld, sign-out, a conversation that is gone. An answer still under way is dropped. Losing `CanHandle` alone closes the dialog.
- The plausible wrong result: a closing column built as one more step column. An empty `StageId` takes every card, a repeat buyer appears once, and a second row takes the first one's place.
- The other plausible wrong result: everything looks right with the default pipeline, while inbox rows, care card and book lose the step of customers in any other one, because the old read or the old push is still used somewhere, or a call forgets its pipeline.
- Closed deals, closing dialog and "my pipelines" are classes of their own, not more of `CustomerListViewModel`.
- Order of release, to be said in the PR and the same as in 711: (1) the Host of 709 and, right after it, a portal and an app built from commits that contain 709, because it changed the shape of packets that both already use while `WireProtocol.Version` stays 1; (2) this app, for every member; (3) only then the portal of 711, which is where a second shared pipeline is made. An app that has 709 but not this prompt shows only the default steps: other customers are missing without a word, and one tap on a step in the care card takes them out of their pipeline.
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue, not an ad-hoc change.

## Definition of done

- [ ] Catalog: steps of three pipelines keep name and order everywhere after a push (one without steps too, when the client could read them) and after a reconnect; a pipeline archived elsewhere, its steps not marked archived, makes board, card and inbox rows read again.
- [ ] A customer moved into a pipeline that was not listed gets its step in inbox row, care line, card and book after one read; an id that stays unknown makes no second one. `ListDealPipelines` refused or unanswered with nothing known: a word, and the retry button and a reconnect read it again.
- [ ] Chooser: remembered per account, board to list and back in both directions, change of width, forgotten at sign-out, fallback, an old answer dropped; rows, chips and closing columns ask for the shown pipeline. With one pipeline no control, but one with "my pipelines" for who may make their own.
- [ ] List and board of one pipeline: a push that moves the deal away, and one that closes it while a task stays open, take the row out; a customer never loaded whom a colleague moves in appears with name.
- [ ] A customer handed over in a colleague's pipeline is announced on the receiver's board, in the line and in the chooser; an overdue one elsewhere under "Quá hẹn" too.
- [ ] Closing: nothing is sent before the confirmation; cancel, refusal, a push under the dialog; a customer with two closed deals and an open one has three cards; paging. A colleague closes a deal whose card was never loaded, with "Chỉ của tôi" on and off; a merge adds none.
- [ ] "Chưa cần" on the board: confirming the reminder writes a task about 30 days ahead, with and without an open task and a conversation.
- [ ] Read right lost, access withheld, sign-out, a conversation gone: no closed card, dialog or name stays. `CanHandle` lost: no dialog.
- [ ] Reopening on the first and on another step, second write refused, archived pipeline, open deal exists.
- [ ] Moving between pipelines from card, record and inbox; opening in a chosen one, also for a customer without a conversation, and in one archived meanwhile; a visible but not usable pipeline and a reader in each of these places and on the closing columns.
- [ ] My pipelines: each write with the pipeline it names in the request, a new one with `Personal` also when the member is a manager, order of pipelines and of steps, each limit, a name in use on making, renaming and restoring, archive with and without a target, right lost while the form is open.
- [ ] Archiving a pipeline and a step, each answered `Forbidden` because of an unseen customer, on the first try and after a target was chosen: the words that name the manager, and everything as it was. A target that became unusable and a lost right have words of their own.
- [ ] The reasons in `ClientGuardCoverageTests` for `ReorderDealStages.MaxStageIds`, `ReorderDealPipelines.MaxPipelineIds` and `UpsertDealPipeline.MaxMemberIds` (the app sends no members) are true with and without 711, which does not edit that file; `ThemeKeyTests` holds for the moved colours.
- [ ] Headless: drag into a closing column that was off the screen; each action by keyboard and by menu; Escape and Back; accessible names; 320 and 390 px; both languages.
- [ ] Pictures in one PR comment, light and dark, desktop 1440 and phone 390: board with chooser and closing columns, both dialogs, my pipelines, care card, care line, list of all pipelines.
- [ ] The entries of `DeadMemberAllowList` that the app now uses are gone; the others stay.
- [ ] Each production line of the rules above fails a test when taken out. Every Verification command ends with 0 warnings and 0 errors.

## Verification

Build `app/Nx.Desktop`; build and test `Nx.UI.Tests` and `Nx.Architecture.Tests`. Say in the PR that the mobile heads were not built if that is so.

## Out of scope

- Making or changing shared pipelines, who uses them and which is the default (711); any change of server, wire or socket client; figures; a step filter in the inbox; special care for steps the owner once named "Win" or "Lost"; bulk moves; order of the shared pipelines (711).
