# 851 — The customer section of the app: one fault, three shared helpers

> **Type:** refactor
> **Scope:** `client`
> **Depends on:** nothing. 845 to 850 run at the same time. The split of the large view model comes later and builds on this.
> **Declared paths:**
> - `ui/Nx.UI.ViewModels/Workspace/**`
> - `ui/Nx.UI.Components/Views/Customers/**` and the folder of the inbox filter, `ui/Nx.UI.Components/Views/**/CustomerBookFilterView.axaml`
> - `tests/app/Nx.UI.Tests/**`, `tests/architecture/Nx.Architecture.Tests/**`

**Skills:** `avalonia-client`, `omnichannel`, `testing`, `csharp-conventions`.

## Context

The owner asked on 2027-01-02 for a second round of refactoring: clear names, one place for one thing, a project that is easy to extend. Seven readers went through the repository at `27fb6de8a`, and a second reader checked every proposal in the code. The customer view models hold the same code several times, and one copy already lost a part that people see.

## Work

Lines and numbers are those of `27fb6de8a`; find a member by its name. Where "What is wrong" and "Do" differ, "Do" holds. One commit for each part.

### 1. One filter block (assignee, date range, chips) for the inbox and the customer book (CU1)

**What is wrong.** ui/Nx.UI.ViewModels/Workspace/Conversations/InboxFilterViewModel.cs (Bounds 478-493, ChooseCharge 505, ChooseColleague 515, OpenColleaguesAsync 551, ShowColleagues 569, private enums Charge/Dates ~981) and Workspace/Customers/CustomerBookViewModel.Filters.cs (DateBounds 247-261, ChooseCharge 407, OpenColleagues 419, ChooseColleague 431, ShowColleagues 440) each hold the same code. They already behave differently: the inbox swaps a backwards range silently, the book refuses it with BookRangeBackwards. In ui/Nx.UI.Components, InboxFilterPanelView.axaml:86,98 has ScrollEndBehavior LoadMore and MemberSearchStatusView; Customers/Book/CustomerBookFilterView.axaml:97-112 has neither, so by reading the code only the first page of members is reachable there unless one types, and loading, failure and no match are not shown. CustomerBookChoiceViewModel derives from InboxChoiceViewModel across features.

**Checked by a second reader.** True: Bounds and DateBounds, ChooseCharge, ChooseColleague and ShowColleagues are the same code, and CustomerBookFilterView.axaml has neither ScrollEndBehavior nor MemberSearchStatusView. The user-visible fault deserves its own small PR first. FilterChoiceViewModel is a free name.

**Do.** Only the fault, first and in its own commit: the list of members in `CustomerBookFilterView.axaml` gets the loading at its end and `MemberSearchStatusView`, as `InboxFilterPanelView.axaml` has them, with a headless test that reaches the second page of members without typing, and one for loading, failure and no match. Joining the two filter blocks is a later prompt.

**Mind.** One of the two range behaviours changes visibly. About five test files touch these filters (CustomerBookViewModelTests, InboxFilterViewModelTests, InboxFilterHeadlessTests, InboxFilterPictureTests, BackHeadlessTests). File count partly estimated.

### 2. One ThrottledCall instead of six hand-written delay, cancel and post loops (CU2)

**What is wrong.** The same CancellationTokenSource + Task.Delay + dispatcher post + stop/dispose is written in CustomerListViewModel.cs 1990-2037 (totals) and 2045-2106 (next due), CustomerBookViewModel.cs 628-660 (typing) and 1056-1101 (reread), InboxFilterViewModel.cs 816-930 (AskReread/AskTotals/AfterAsync), and CustomerDueBadge.cs 90-130.

**Checked by a second reader.** The six loops are real, but the rules around them differ: first call at once with a minimum gap, debounce while typing, a fixed gap after each push, a gap that grows with the pages. An Ask(gap) that hides this needs options for each. Only the delay, cancel and post part is the same.

**Do.** Add internal sealed class DelayedCall(TimeProvider time, Action<Action> post) : IDisposable beside DeadlineTimer.cs with IsWaiting, Start(TimeSpan, Action), which replaces a waiting call, and Cancel(). It clears IsWaiting before it runs the action. Each caller keeps its own condition and its own 'last asked' time. Use it in CustomerListViewModel (2), CustomerBookViewModel (2), InboxFilterViewModel (2) and CustomerDueBadge (1).

**Mind.** The copies differ: first call immediate or delayed, and the book's variable _rereadWait. These must be options, not averaged away. Tests use a fake TimeProvider.

### 3. One MemberNameLookup for assignee names in rows (CU3)

**What is wrong.** CustomerListViewModel.cs AskNames/ReadNamesAsync 1897-1946 and CustomerBookViewModel.cs 858-920 hold the same logic with _names and _namesGeneration; the book adds _asking/DropPendingNames.

**Checked by a second reader.** Both copies read as the same logic (CustomerListViewModel.cs:1897-1946, CustomerBookViewModel.cs:858-920). The book additionally drops names still under way. The name is free.

**Do.** Internal class MemberNameLookup in Workspace/Customers: Ask(ids), NameOf(id), DropPending(), Forget(), event Changed. It keeps the two generation rules: Forget drops all names and late answers, DropPending only those asked and not answered. Both view models use it; add unit tests for a late answer after Forget.

**Mind.** Low. The book's guard against asking twice would then apply to the list too.

### 4. One CustomerWrites for deal and task writes instead of a shared bare HashSet (CU5)

**What is wrong.** WorkspaceViewModel creates a HashSet<Guid> customerWrites and hands it to CustomerCareViewModel, CustomerListViewModel and CustomerCloseDealViewModel. Each pairs Add/Remove by hand around SessionCallGuard.RunAsync(..., new CustomerDealWriteOutcome(OpStatus.Unavailable, null)): CustomerListViewModel 823, 915, 1015, 1052; CustomerCareViewModel 821, 874; CustomerCloseDealViewModel 234-247, 292-305. The status-to-text mapping RefusalKey is repeated in CustomerListViewModel:1006 and CustomerCareViewModel:786, and again inline in CustomerCloseDealViewModel:278.

**Checked by a second reader.** True: one HashSet made in WorkspaceViewModel.cs:243 is shared, each holder pairs Add and Remove by hand, and RefusalKey stands twice with the same result. In practice SessionCallGuard swallows the exception today, so this is prevention and not a live fault.

**Do.** CustomerWrites in Workspace/Customers with TryDealAsync(contactId, write) and TryTaskAsync(contactId, write): it takes the mark, runs the call through SessionCallGuard and releases in finally; the answer says Busy or carries the outcome. Plus static RefusalKey(OpStatus). The mark is released before the answer is handled, as now. CustomerCloseDealViewModel keeps its own decision to close on NotFound.

**Mind.** Low to medium: the order of release and answer handling must stay (a dropped answer after the dialog closed still releases).

## Constraints

- Behaviour stays as it is, except where a part says that a fault is repaired. A repaired fault gets a test that fails without the repair.
- No packet, opcode, stored value, text a person reads, environment variable or applied migration changes unless a part says so.
- Wrong: a wrapper, alias or second name that keeps the old form alive beside the new one.
- Wrong: widening a part because more could be improved. Write further ideas in the pull request.
- A part whose evidence no longer holds is left out, and the pull request says why.
- No test is deleted or weakened unless a part says so. Instructions in `.agents/skills` that become wrong are corrected in the same pull request.
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue, not an ad-hoc change.

## Definition of done

- [ ] Each part is done as written, or the pull request names what was left out and why
- [ ] Pictures of the filter of the customer book with the list of members loading, failed and empty, at the width of a desktop and of a phone, with invented names
- [ ] The test projects of every changed project and the architecture tests pass on the final code; the pull request names what only CI can run
- [ ] No new member, type or file is unused, and no old name is left: `git grep` for each name that went finds nothing outside `docs/execution/`

## Verification

Build each changed project and run its test project with `-c Release`, one command at a time, then `tests/architecture/Nx.Architecture.Tests`. Without Docker add `--filter "Category!=Integration"` and say so.

## Out of scope

- The other parts of this round; they have prompts of their own. Everything under `wasm/` and `tests/wasm/` unless a part names a file there.
