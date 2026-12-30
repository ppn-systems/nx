# 711 — Several pipelines in the admin portal

> **Type:** feat
> **Scope:** `wasm`, the page of steps and the CRM pages
> **Depends on:** 709 merged. In parallel: 710 (pipelines in the app) and 715 (employees in the portal).
> - With 715 you share `Strings.resx`, `Strings.en.resx`, `wasm/Nx.Web/e2e/smoke.mjs`, `wasm/Nx.Web/README.md`, `MainLayout.razor`, `NavItem.cs`, `AdminPermissions.cs`, the style sheets in `wasm/Nx.Web/wwwroot/css/` and `PageBusyTests.cs`. Add your lines beside; when 715 lands first, merge `master`, keep both sides and run the smoke script again.
> - With 710 and 715 you share `DeadMemberAllowList.cs`: each removes its own entries, and the merge keeps every removal.
> **Declared paths:**
> - `wasm/`
> - `tests/wasm/`
> - `docs/deploy/admin-portal.md` (section "CRM trên cổng" only)
> - `tests/architecture/Nx.Architecture.Tests/DeadMemberAllowList.cs` (only to remove entries your callers make needless)

## Context

The owner on 2026-12-30: one list of steps for everybody is wrong, because each person works with another life cycle. 709 gives an organization several pipelines ("quy trình"), each with its own steps. This prompt brings them to the portal: one page where managers administer them, and a chooser in the CRM whose board always ends in "Có đơn" and "Không mua". D12 and D14 apply. Members who are not managers make their own pipelines in the app (710), not here.

## Findings

Verified on `master` with 709 (2ac0370f), 712 and 713.

**What 709 delivers** (`IDealSocketClient`, `ICustomerSocketClient`):

- `ListDealPipelinesAsync(includeArchived)` (`0x4100`): active ones in display order, then the latest 100 archived ones, each with its steps, `CanUse` and `CanChange`. It lists what the caller may use, and pipelines on which a deal stands. A holder of `omnichannel.conversation.assign` gets, uses and changes every one.
- `UpsertDealPipelineAsync(DealPipelineDraft)` (`0x4102`) replaces name and members as a whole and carries no version. `Personal` counts on creation only. `MemberIds` is empty for a caller who may not change the pipeline.
- `ArchiveDealPipelineAsync` (`0x4104`), `SetDefaultDealPipelineAsync` (`0x4106`), `ReorderDealPipelinesAsync` (`0x4107`). The order names **every** active shared pipeline, or every active one of the caller; a list that is not complete is `Invalid`, somebody else's are `Forbidden`. Both groups count from 0, so sort inside a group only.
- `ListClosedDealsAsync(ClosedDealQuery, after)` (`0x40D4`), 50 a page, newest first; the row's `Deal` is the closed one. `CustomerTotalsOutcome.Won` and `Lost` are its numbers. Deals closed by a merge are in neither.
- Statuses of a pipeline write:

  | Status | Means |
  |:--|:--|
  | `Conflict` | an active pipeline of the same owner has the name (create, rename, restore), or open deals need a target (archive) |
  | `Invalid` | limit reached (50 active, 5 of one member, also on restore); default archived or restricted; made default without being active, shared and for everybody; a member unknown or erased; target archived or of the same pipeline; order not complete |
  | `Forbidden` | the right is missing. Archiving a pipeline or step that holds a customer the caller cannot see is `Forbidden` too, but only for a caller without `assign`, so never on this page |
  | `NotFound` | no such pipeline |

- Moving a deal: `Forbidden` when it goes into a pipeline the caller may not use, `Invalid` when the step or its pipeline is archived. Opening: `Forbidden` likewise, `NotFound` when the pipeline is archived. Reopening puts the deal on the first step of its pipeline, or of the default when that one is archived.
- **An archived pipeline does not mark its steps archived**, and every change of its steps is `Invalid`. Archiving moves its open deals with no push for each: only the steps event comes. `CustomerRecordScreen` reads again only when the step itself is archived.
- An erased member leaves every member list, and their pipelines become shared ones for nobody. Those keep their name, and the server goes on comparing it apart from the shared ones until they are renamed or restored, so two active shared ones can have the same. The list does not show which one that is.

**What the portal does today:**

- `SubscribeDealStagesChanged` and `ListDealStagesAsync` give the steps of the **default** pipeline only. `CustomerListScreen`, `CustomerRecordScreen`, `CustomerBookScreen` and `DealStagesScreen` put the pushed list in place of theirs.
- The page of tasks (`Tasks.razor`) runs on `CustomerListScreen` too, with `CrmQuery(Mine: true)`, and keeps the rows whose task is the member's own.
- The pipeline is an optional parameter of `UpsertDealStageAsync`, `OpenDealAsync` and `GetCustomerTotalsAsync`, and empty means the default one or any. Forgetting it compiles.
- With a pipeline given, `ListCustomers` and the numbers of the filters leave out customers who have only a task. `CustomerTotalsOutcome.WithoutDeal` counts them, whatever pipeline is asked for. Totals asked without a pipeline cover all of them, so the difference to those of the shown pipeline says how many customers the choice leaves out. Today the page counts them from its rows, under every filter.
- A customer may have several closed deals beside an open one. The board keys cards, focus and duplicates by contact.
- Board or list is held in `CrmViewState.ShowsList`, not in the address, so a reload opens the board. `view=all` in the address already means the table of all customers.
- The customers page (`Customers.razor`) has no `BusyKey`, so an update may reload it at any time. `PageBusyTests` lists every page that has one.
- A member who has `organization.member.read` but may not administer members, such as the system role Supervisor, gets the first 200 names, and `MemberReading.NameMissingAsync` looks up at most 10 more a call. A pipeline may have 200 members.
- `CustomerListScreen.MoveAsync` does nothing, without a word, for a step it does not hold.
- The smoke script writes deals by joining steps on their name, and one seed takes the organization's first step by order. A second pipeline with the same step names gives a customer two open deals, which the database refuses. The steps of the organization's first pipeline have `pipeline_id` NULL: join them with `s.pipeline_id = p.id OR (s.pipeline_id IS NULL AND p.is_first)`. It also counts three columns on the board.
- 709 changes the shape of packets this portal already uses, while `WireProtocol.Version` stays 1. So a portal and a Host of different shapes pass the version check and then misread each other. The portal is deployed by hand.

## Decided

### The page of pipelines

1. **It stays at `deal-stages`**, now called "Quy trình". It lists the pipelines and shows the steps of the chosen one, which is in the address as an id. The parts and element ids of the steps stay; adding a step names the pipeline; all their rules (8 steps, names, last step, target) count inside that pipeline. The steps of an archived pipeline are shown without controls.
2. **Who comes in:** holders of `omnichannel.conversation.assign`, as today, and nobody else. Controls follow `CanChange` of each pipeline.
3. **A manager** sees shared ones first, then those of members, and may do everything with both. Creating makes a shared one; a manager who also has `omnichannel.pipeline.own` (add it to `AdminPermissions`, not to `AccessNodes`) and `omnichannel.conversation.handle` is asked "dùng chung" or "của riêng tôi". This cannot be changed later. A new pipeline is opened at once and already has its three steps.
4. **Order:** up and down as for steps, for the shared ones and for the manager's own, each group for itself. Other members' pipelines stand in the server's order without buttons. After a refusal read again.
5. **Who uses a shared one:** everybody, or chosen members (at most 200), picked with `MemberSearchBox`. Nobody chosen is allowed and means managers only: a pipeline of an erased member comes in that state and must be savable. Say that customers already there stay.
   - Without `organization.member.read` show the number and no picker; saving keeps the members.
   - Names beyond the first page come in further rounds while the dialog is open, within the server's rate limit (30 profiles in 10 seconds, shared with other pages).
   - A member whose name is not read yet says "Chưa đọc được tên", cannot be taken out, stays and is sent on saving.
   - When saving is refused because a member was erased meanwhile, read again: the fresh list lacks them, and decision 8 applies.
6. **The default** carries a badge. It offers no archive and no restriction, with the reason in words. Only an active shared one for everybody can become it.
7. **Archive** asks for the target only after the server's `Conflict`, as for a step, but of another active pipeline: pipeline, then step. Restore explains a name in use and a full list. `Invalid` does not say which rule was hit: check the limits and the default before sending, and after a refusal read again and choose the text from what the list then shows. Leave the name to the server: its `Conflict` on creating, renaming and restoring means nothing else, while a check against the list would refuse a name that only a pipeline of an erased member has.
8. **Changed by somebody else while the dialog is open:** the choice "Lấy bản mới" or "Giữ bản của tôi" as for steps, and members count as a change too; their order does not.

### Names, in the whole portal

9. **One way to name a pipeline**, in the chooser, the grouped step filter, targets, the move dialog, record, list, table and saved file:
   - a shared one by its name; somebody else's with its owner, "Bán hàng (tên chủ)", or "(của một thành viên)" when that name is not known, never a dash; one's own with "(của tôi)" when another listed one has the same name; an archived one marked as such;
   - where several pipelines exist, a step in list, table and file stands with its pipeline: "Bán hàng · Mới". The columns of the file stay.

### The CRM pages

10. **Chooser** on the customers page: every active pipeline the server lists; shared ones, own, then others. With one pipeline there is no chooser. The choice is in the address as an id and, inside the tab, in `CrmViewState`; never in browser storage.
    - An address without a pipeline means "Mọi quy trình" in the list and the default one on the board, which has no "Mọi quy trình". A reload opens the board, as today. Switching the view asks the server again.
    - Under "Mọi quy trình" the step filter is grouped by pipeline, and choosing a step stays there. On the board an address with only a step opens the pipeline of that step.
    - Another pipeline drops the step filter; a step of another pipeline than the one in the address is ignored. An unknown or archived pipeline counts as none.
    - Rows, filter numbers and totals always ask for the same pipeline; only the line of decision 12 reads the totals once more without one.
11. **The page of tasks never has a pipeline:** no chooser, no default, no last choice, no closed deals. So an empty pipeline in `CrmQuery` and `CustomerListScreen` means every one, and only the customers page puts the default in for its board.
12. **Nobody is silently lost** behind the choice of a pipeline. Under the board and under the list of one pipeline a line leads to the list under "Mọi quy trình" with the same filter and the same "Chỉ của tôi". It gives the customers of all pipelines minus those of the shown one, under each filter, from two reads of the totals with the same "Chỉ của tôi", as the app does (710, decision 3): "3 khách khác ở quy trình khác hoặc chưa vào quy trình". At 0 and with a step chosen it is absent; when the second read failed it stands there without a number. With one pipeline the words of today stay.
13. **Two closing columns**, always last, also in the phone's column buttons and in the "…" menu of a card. They show deals closed in the last 30 days in this pipeline, newest first, under the "Chỉ của tôi" choice, each with its own "Tải thêm"; the head says "30 ngày" and takes the server's number (`Won`, `Lost`). Filters and the step choice do not apply to them, as in the app, and they do not decide whether "nothing matches" is said. A pushed deal or steps event has their first page and numbers read again, gathered with the list; a push alone never adds a card, because it carries no name. The list and the table show closed deals no more than today.
    - A closed card shows name, day and, when lost, the reason; no amount. It cannot be dragged. Reopening stays on the record.
14. **Dropping there** opens a dialog: order value (needed, 0 allowed, filled with the expected one) or reason. The card stays in its column until the server says yes; cancelling sends nothing. The write names the version from when the dialog opened. The task offered after "Chưa cần" stays on the record.
15. **Moving to another pipeline:** "Chuyển quy trình" on the card and on the record, with pipeline and step, the first step chosen. Only pipelines with `CanUse` are offered, and no entry when there is no other. Moving **inside** the present one needs no `CanUse`: a customer who was handed over must not get stuck. Afterwards the card leaves the board, a toast says so, and no card that arrives later takes the focus. A target that was archived or is no longer the member's to use has a text of its own, and the pipelines are read again.
16. **Record:** shows pipeline and step; the step list holds that pipeline's steps only. "Bắt đầu chăm sóc" asks for the pipeline when there are several with `CanUse`: the one last seen on the board if usable, else the default. Reopening asks nothing; the record then shows the pipeline and step of the answer.
17. **Table of all customers:** the step filter is grouped by pipeline. The server cannot filter it by a whole pipeline; do not imitate that on the pages already read.
18. **Changes from outside:** the steps event is only a signal. Read the pipelines again, gathered as other changes are, and once more when a signal came during the read. A step id the page does not know has them read again too, once: a colleague's pipeline appears without an event when its first customer is moved there. When the pipeline of a held deal is archived, the deal is read again. A customer pushed onto a step of another pipeline leaves the board at once.

## Constraints

- The plausible wrong result: everything works with one pipeline. With two, the event empties the board, a new step lands in the default pipeline, the step on a record reads "—", and the page of tasks quietly shows only those of the default pipeline.
- The other plausible wrong result: a card dropped on "Có đơn" that already counts, or looks closed, before the amount is confirmed; or steps named "Win" and "Lost" treated as outcomes.
- Two won deals of one customer in one column must not break the page: key closed cards by deal.
- Lock, sign-out, leaving and losing the read right drop dialogs, closed cards and names too. While a dialog of the customers page is open, the page reports unfinished work.
- No name of a pipeline, member or customer in an address, title, console or browser store. `CrmAccessTests` picks the files it scans by name (`^(Crm|Customer|Tasks)`): every new file that holds a customer or a closed deal begins that way.
- Words: "quy trình", "bước", never "pipeline" or "stage", in Vietnamese. Without `omnichannel.conversation.handle` the CRM shows the chooser and both closing columns, and nothing to change.
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue, not an ad-hoc change.

## Definition of done

- [ ] Tests with **two pipelines that have the same step names**, for list, record, table and page of pipelines: the event of the default pipeline changes nothing of the other; step names, columns and totals belong to the chosen one, and adding a step, starting a deal and asking for totals name it in the request.
- [ ] `TasksPageTests`: the member's task on a customer in the second pipeline and one on a customer without a deal are both listed, also after another pipeline was chosen on the board. The requests carry an empty pipeline, and closed deals are not read.
- [ ] From the board under "Quá hẹn", the line counts, and leads to, a customer with only an overdue task and one overdue in another pipeline; closing columns keep cards and numbers under every filter.
- [ ] A shared pipeline and a member's with the same name can be told apart in every place of decision 9, also without the member directory.
- [ ] A table of caller (manager with and without the member directory, member with only the node for own pipelines, other agent, reader) against page entry, list and every control.
- [ ] Pipeline dialog: create both kinds, rename, everybody to members and back, nobody, 200 and 201, an unread member kept on saving, more than 10 members beyond the first page, a member erased while the dialog is open, a change from outside to the name and to the members, a dropped connection that keeps the text.
- [ ] Order of both groups, with every active id of the group and none of another in the request; default, archive with and without target, a target that was archived meanwhile, restore, a name two shared ones already have, and each refusal with its own text.
- [ ] Addresses: none, pipeline, step only (board and list), step of another pipeline, unknown; reload, back, and board to list and back.
- [ ] Closing: drag, menu, cancel, empty amount, 0, each reason, stale, lost connection; before the confirmation no request is sent and the card has not moved. One customer with an open and two won deals is shown without an error.
- [ ] Moving inside a pipeline without `CanUse` is offered; moving into one is not. A record whose pipeline is archived elsewhere shows the new pipeline and step.
- [ ] `PageBusyTests`, `CrmAccessTests` and `DialogBehaviorTests` cover the new parts.
- [ ] `smoke.mjs`: a second pipeline is made, gets a step, is given to one member and then to everybody, becomes default and gives that back; a customer moves there by the card and that customer's task is finished on the page of tasks; one is dropped on "Có đơn" and one on "Không mua", with the outcome, amount and reason read from the database, and nothing written after a cancel; archiving with a target; the reader changes nothing; no sideways scrolling at 360 px; `customerFound` stays empty, with the name of the second pipeline among `CRM_SECRETS`. Its seeds name the pipeline and it cleans up after itself. The run ends with `SMOKE PASSED`.
- [ ] Pictures in one PR comment, light and dark, wide and phone: pipelines, member choice, board with both closing columns, closing dialog, record.
- [ ] The portal's README describes the board and the page. "CRM trên cổng" in `docs/deploy/admin-portal.md` names "Quy trình" and who may enter it, and no longer says that deploying the portal alone is enough.
- [ ] That section and the PR give the rollout: Host and portal come from commits with the same wire shapes and are deployed one right after the other, Host first; members then reload open tabs. The order is that of 710: a portal that contains 709 goes with the Host, this one only when the members have the app of 710, because an older app loses sight of customers in a second pipeline. A portal from before 709 must not stay live, or be rolled back to, beside a Host with 709: the version check does not stop it.
- [ ] The builds end with 0 warnings and 0 errors, and no test of the two test projects fails.

## Verification

```bash
dotnet build wasm/Nx.Web/Nx.Web.csproj -c Release
dotnet build tests/wasm/Nx.Web.Tests/Nx.Web.Tests.csproj -c Release
dotnet test tests/wasm/Nx.Web.Tests/Nx.Web.Tests.csproj -c Release --no-build --verbosity minimal
dotnet build tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --no-build --verbosity minimal
node wasm/Nx.Web/e2e/smoke.mjs
```

If the smoke script cannot run in your session, the PR says that it is outstanding.

## Out of scope

- The app (710), contracts, server and socket client, a filter of the table by a whole pipeline, figures per pipeline, changing the owner of a pipeline, a default per channel or member, dragging pipelines or steps, starting care for a customer without a conversation, which the portal does not offer today.
