# 711 — Several pipelines in the admin portal

> **Type:** feat
> **Scope:** `wasm`, the page of steps and the CRM pages
> **Depends on:** 709 merged. In parallel: 710 (pipelines in the app), 713 (settings page) and the staff prompts 714 to 718. You share the portal's resx files, `smoke.mjs`, `README.md`, `MainLayout.razor`, `NavItem`, the allow-list and, with 713 and 717, `docs/deploy/admin-portal.md` with them: add your lines beside, and merge `master` when told.
> **Declared paths:**
> - `wasm/`
> - `tests/wasm/`
> - `docs/deploy/admin-portal.md` (section "CRM trên cổng" only)
> - `tests/architecture/Nx.Architecture.Tests/DeadMemberAllowList.cs` (only to remove entries your callers make needless)

## Context

The owner on 2026-12-30: one list of steps for everybody is wrong, because each person works with another life cycle. 709 gives an organization several pipelines ("quy trình"), each with its own steps. This prompt brings them to the portal: one page where managers administer them, and a chooser in the CRM whose board always ends in "Có đơn" and "Không mua". D12 and D14 apply. Members who are not managers make their own pipelines in the app (710), not here.

## Findings

Read on `master` (a246ed65) and on the contract commit of 709 (d77e7318). The server of 709 was not finished: read its decisions and its merged code first.

- Verified: `SubscribeDealStagesChanged` hands over the steps of the **default** pipeline only. `CustomerListScreen`, `CustomerRecordScreen`, `CustomerBookScreen` and `DealStagesScreen` put that list in place of theirs.
- Verified: the page of tasks (`Tasks.razor`) runs on `CustomerListScreen` too, with `CrmQuery(Mine: true)`, and keeps the rows whose task is the member's own.
- Verified: the pipeline is an optional parameter of `UpsertDealStageAsync`, `OpenDealAsync` and `GetCustomerTotalsAsync`, and empty means the default one or any. Forgetting it compiles.
- Verified: `UpsertDealPipeline` replaces name and members as a whole and carries no version. `MemberIds` is empty for a caller who may not change the pipeline.
- Verified: with a pipeline given, `ListCustomers` and the numbers of the filters leave out customers who have only a task. `CustomerTotalsOutcome.WithoutDeal` counts them, whatever pipeline is asked for. Totals asked without a pipeline cover all of them, so the difference to those of the shown pipeline says how many customers the choice leaves out. Today the page counts them from its rows, under every filter.
- Verified: a customer may have several closed deals beside an open one. The board keys cards, focus and duplicates by contact.
- Verified: board or list is held in `CrmViewState.ShowsList`, not in the address, so a reload opens the board. `view=all` in the address already means the table of all customers.
- Verified: the customers page has no `BusyKey`, so an update may reload it at any time. `PageBusyTests` lists every page that has one.
- Verified: a member who has `organization.member.read` but may not administer members, such as the system role Supervisor, gets the first 200 names, and `MemberReading.NameMissingAsync` looks up at most 10 more a call. It does not remember an empty name (an erased member), so the next call spends its budget on the same ids. A pipeline may have 200 members.
- Verified: pipeline names are unique per owner only (709, decision 1), so a shared "Bán hàng" and a member's own "Bán hàng" can stand side by side.
- Verified: the smoke script writes deals by joining steps on their name. A second pipeline with the same three step names gives a customer two open deals, which the database refuses.
- Verified: 709 changes the shape of packets this portal already uses, while `WireProtocol.Version` stays 1. So a portal and a Host of different shapes pass the version check and then misread each other. The portal is deployed by hand.
- Verified gap: the contract commit has no request that changes the order of pipelines (decision 4).
- Suspected: which status the server gives for a full organization, a member's sixth pipeline and a name in use, and whether it accepts an erased member's id in `MemberIds`. Read `DealService` and give each refusal its own text.

## Decided

### The page of pipelines

1. **It stays at `deal-stages`**, now called "Quy trình". It lists the pipelines and shows the steps of the chosen one, which is in the address as an id. The parts and element ids of the steps stay; all their rules (8 steps, names, last step, target) count inside that pipeline.
2. **Who comes in:** holders of `omnichannel.conversation.assign`, as today, and nobody else. Controls follow `CanChange` of each pipeline.
3. **A manager** sees shared ones first, then those of members, and may do everything with both. Creating makes a shared one; a manager who also has `omnichannel.pipeline.own` (new in 709, not yet in its contract commit) and `omnichannel.conversation.handle` is asked "dùng chung" or "của riêng tôi". This cannot be changed later. A new pipeline is opened at once and already has its three steps.
4. **Order:** up and down as for steps, with the reorder request of 709's merged client and within the group it covers. If `master` has no such request, leave out this part alone: show the server's order, raise a `blocked` issue for it and go on with the rest. Do not add a contract, and do not keep an order in the browser.
5. **Who uses a shared one:** everybody, or chosen members (at most 200), picked with `MemberSearchBox`. Nobody chosen is allowed and means managers only: a pipeline of an erased member comes in that state and must be savable. Say that customers already there stay.
   - Without `organization.member.read` show the number and no picker; saving keeps the members.
   - Names beyond the first page come in further rounds while the dialog is open, within the server's rate limit and without asking again for ids already answered.
   - "Chưa đọc được tên" and "Đã xóa dữ liệu" are different states. Only a member with a name or an erased one can be taken out; an unread one stays and is sent on saving.
6. **The default** carries a badge. It offers no archive and no restriction, with the reason in words. Only an active shared one for everybody can become it.
7. **Archive** asks for the target only after the server's `Conflict`, as for a step, but of another active pipeline that the caller may use: pipeline, then step. Restore explains a name in use and a full list.
8. **Changed by somebody else while the dialog is open:** the choice "Lấy bản mới" or "Giữ bản của tôi" as for steps, and members count as a change too.

### Names, in the whole portal

9. **One way to name a pipeline**, in the chooser, the grouped step filter, targets, the move dialog, record, list, table and saved file:
   - a shared one by its name; somebody else's with its owner, "Bán hàng (tên chủ)", or "(của một thành viên)" when that name is not known, never a dash; one's own with "(của tôi)" when another listed one has the same name; an archived one marked as such;
   - where several pipelines exist, a step in list, table and file stands with its pipeline: "Bán hàng · Mới". The columns of the file stay.

### The CRM pages

10. **Chooser** on the customers page: active pipelines the member may use or that the server lists because a customer stands there; shared ones, own, then others. With one pipeline there is no chooser. The choice is in the address as an id and, inside the tab, in `CrmViewState`; never in browser storage.
    - An address without a pipeline means "Mọi quy trình" in the list and the default one on the board, which has no "Mọi quy trình". A reload opens the board, as today. Switching the view asks the server again.
    - Under "Mọi quy trình" the step filter is grouped by pipeline, and choosing a step stays there. On the board an address with only a step opens the pipeline of that step.
    - Another pipeline drops the step filter; a step of another pipeline than the one in the address is ignored. An unknown or archived pipeline counts as none.
    - Rows, filter numbers and totals always ask for the same pipeline; only the line of decision 12 reads the totals once more without one.
11. **The page of tasks never has a pipeline:** no chooser, no default, no last choice, no closed deals. So an empty pipeline in `CrmQuery` and `CustomerListScreen` means every one, and only the customers page puts the default in for its board.
12. **Nobody is silently lost** behind the choice of a pipeline. Under the board and under the list of one pipeline a line leads to the list under "Mọi quy trình" with the same filter and the same "Chỉ của tôi". It gives the customers of all pipelines minus those of the shown one, under each filter, from two reads of the totals with the same "Chỉ của tôi", as the app does (710, decision 3): "3 khách khác ở quy trình khác hoặc chưa vào quy trình". At 0 and with a step chosen it is absent; when the second read failed it stands there without a number.
13. **Two closing columns**, always last, also in the phone's column buttons and in the "…" menu of a card. They show deals closed in the last 30 days in this pipeline, newest first, under the "Chỉ của tôi" choice, each with its own "Tải thêm"; the head says "30 ngày" and takes the server's number. Filters and the step choice do not apply to them, as in the app, and they do not decide whether "nothing matches" is said. The list and the table show closed deals no more than today.
    - A closed card shows name, day and, when lost, the reason; no amount. It cannot be dragged. Reopening stays on the record.
14. **Dropping there** opens a dialog: order value (needed, 0 allowed, filled with the expected one) or reason. The card stays in its column until the server says yes; cancelling sends nothing. The write names the version from when the dialog opened. The task offered after "Chưa cần" stays on the record.
15. **Moving to another pipeline:** "Chuyển quy trình" on the card and on the record, with pipeline and step, the first step chosen. Only pipelines with `CanUse` are offered. Moving **inside** the present one needs no `CanUse`: a customer who was handed over must not get stuck. Afterwards the card leaves the board, a toast says so, and no card that arrives later takes the focus.
16. **Record:** shows pipeline and step; the step list holds that pipeline's steps only. "Bắt đầu chăm sóc" asks for the pipeline when there are several: the one last seen on the board if usable, else the default. Reopening asks nothing.
17. **Table of all customers:** the step filter is grouped by pipeline. The server cannot filter it by a whole pipeline; do not imitate that on the pages already read.
18. **Changes from outside:** the steps event is only a signal. Read the pipelines again, gathered as other changes are, and once more when a signal came during the read. A customer pushed onto a step of another pipeline leaves the board at once.

## Constraints

- The plausible wrong result: everything works with one pipeline. With two, the event empties the board, a new step lands in the default pipeline, the step on a record reads "—", and the page of tasks quietly shows only those of the default pipeline.
- The other plausible wrong result: a card dropped on "Có đơn" that already counts, or looks closed, before the amount is confirmed; or steps named "Win" and "Lost" treated as outcomes.
- Two won deals of one customer in one column must not break the page: key closed cards by deal.
- Lock, sign-out, leaving and losing the read right drop dialogs, closed cards and names too. While a dialog of the customers page is open, the page reports unfinished work.
- No name of a pipeline, member or customer in an address, title, console or browser store. `CrmAccessTests` picks the files it scans by name (`^(Crm|Customer|Tasks)`): every new file that holds a customer or a closed deal begins that way.
- Words: "quy trình", "bước", never "pipeline" or "stage", in Vietnamese. Without `omnichannel.conversation.handle` the CRM shows the chooser and both closing columns, and nothing to change.
- 710 removes entries from the same allow-list; whoever merges second removes what is left over.
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue, not an ad-hoc change.

## Definition of done

- [ ] Tests with **two pipelines that have the same step names**, for list, record, table and page of pipelines: the event of the default pipeline changes nothing of the other; step names, columns and totals belong to the chosen one, and adding a step, starting a deal and asking for totals name it in the request.
- [ ] `TasksPageTests`: the member's task on a customer in the second pipeline and one on a customer without a deal are both listed, also after another pipeline was chosen on the board. The requests carry an empty pipeline, and closed deals are not read.
- [ ] From the board under "Quá hẹn", the line counts, and leads to, a customer with only an overdue task and one overdue in another pipeline; closing columns keep cards and numbers under every filter.
- [ ] A shared pipeline and a member's with the same name can be told apart in every place of decision 9, also without the member directory.
- [ ] A table of caller (manager with and without the member directory, member with only the node for own pipelines, other agent, reader) against page entry, list and every control.
- [ ] Pipeline dialog: create both kinds, rename, everybody to members and back, nobody, 200 and 201, an unread member kept on saving, more than 10 members beyond the first page with an erased one among them, a change from outside to the name and to the members, a dropped connection that keeps the text.
- [ ] Order (or the number of the `blocked` issue), default, archive with and without target, a target that was archived meanwhile, restore, and each refusal with its own text.
- [ ] Addresses: none, pipeline, step only (board and list), step of another pipeline, unknown; reload, back, and board to list and back.
- [ ] Closing: drag, menu, cancel, empty amount, 0, each reason, stale, lost connection; before the confirmation no request is sent and the card has not moved. One customer with an open and two won deals is shown without an error.
- [ ] Moving inside a pipeline without `CanUse` is offered; moving into one is not.
- [ ] `PageBusyTests`, `CrmAccessTests` and `DialogBehaviorTests` cover the new parts.
- [ ] `smoke.mjs`: a second pipeline is made, gets a step, is given to one member and then to everybody, becomes default and gives that back; a customer moves there by the card and that customer's task is finished on the page of tasks; one is dropped on "Có đơn" and one on "Không mua", with the outcome, amount and reason read from the database, and nothing written after a cancel; archiving with a target; the reader changes nothing; no sideways scrolling at 360 px; `customerFound` stays empty. Its seeds name the pipeline and it cleans up after itself. The run ends with `SMOKE PASSED`.
- [ ] Pictures in one PR comment, light and dark, wide and phone: pipelines, member choice, board with both closing columns, closing dialog, record.
- [ ] The portal's README describes the board and the page. "CRM trên cổng" in `docs/deploy/admin-portal.md` names "Quy trình" and who may enter it, and no longer says that deploying the portal alone is enough.
- [ ] That section and the PR give the rollout: Host and portal come from commits with the same wire shapes and are deployed one right after the other, Host first; members then reload open tabs. The order is that of 710: a portal that contains 709 goes with the Host, this one only when the members have the app of 710, because an older app loses sight of customers in a second pipeline. A portal from before 709 must not stay live, or be rolled back to, beside a Host with 709: the version check does not stop it.
- [ ] Every Verification command ends with 0 warnings and 0 errors.

## Verification

Build and test `Nx.Web.Tests` and `Nx.Architecture.Tests`; build `wasm/Nx.Web`; one whole `node wasm/Nx.Web/e2e/smoke.mjs`. If the smoke script cannot run in your session, the PR says that it is outstanding.

## Out of scope

- The app (710), contracts, server and socket client, a filter of the table by a whole pipeline, figures per pipeline, changing the owner of a pipeline, a default per channel or member, dragging pipelines or steps, starting care for a customer without a conversation, which the portal does not offer today.
