# 869 — The inbox and the customer book share their filter of colleague and dates

> **Type:** refactor
> **Scope:** `client`
> **Depends on:** 861 merged. 868, 870, 871 and 872 run at the same time in other parts of the app.
> **Declared paths:**
> - `ui/Nx.UI.ViewModels/Workspace/{Filters,Conversations,Customers}/**`
> - `ui/Nx.UI.Components/Views/**`: the two filter panels, the new view and bindings whose type moved
> - `ui/Nx.UI.Core/Localization/**`: only keys that become one
> - `tests/app/Nx.UI.Tests/**`, `tests/architecture/Nx.Architecture.Tests/**`
> - `.agents/skills/avalonia-client/**`

**Skills:** `avalonia-client`, `omnichannel`, `testing`, `csharp-conventions`.

## Context

The owner asked on 2027-01-02 for a second round of refactoring: clear names, one place for one thing, a project that is easy to extend. Seven readers went through the repository at `27fb6de8a`, and a second reader checked every proposal in the code. The same filter is written twice and has drifted; the next list with a filter would be the third.

## Work

Lines and numbers are those of `27fb6de8a`; find a member by its name. Where "What is wrong" and "Do" differ, "Do" holds. One commit for each part.

### 1. One filter block (assignee, date range, chips) for the inbox and the customer book (CU1)

**What is wrong.** ui/Nx.UI.ViewModels/Workspace/Conversations/InboxFilterViewModel.cs (Bounds 478-493, ChooseCharge 505, ChooseColleague 515, OpenColleaguesAsync 551, ShowColleagues 569, private enums Charge/Dates ~981) and Workspace/Customers/CustomerBookViewModel.Filters.cs (DateBounds 247-261, ChooseCharge 407, OpenColleagues 419, ChooseColleague 431, ShowColleagues 440) each hold the same code. They already behave differently: the inbox swaps a backwards range silently, the book refuses it with BookRangeBackwards. In ui/Nx.UI.Components, InboxFilterPanelView.axaml:86,98 has ScrollEndBehavior LoadMore and MemberSearchStatusView; Customers/Book/CustomerBookFilterView.axaml:97-112 has neither, so by reading the code only the first page of members is reachable there unless one types, and loading, failure and no match are not shown. CustomerBookChoiceViewModel derives from InboxChoiceViewModel across features.

**Checked by a second reader.** True: Bounds and DateBounds, ChooseCharge, ChooseColleague and ShowColleagues are the same code, and CustomerBookFilterView.axaml has neither ScrollEndBehavior nor MemberSearchStatusView. The user-visible fault deserves its own small PR first. FilterChoiceViewModel is a free name.

**Do.** The fault of the member picker (PR 1) is repaired on `master` (prompt 851); check that and keep its test. Now: in `Workspace/Filters` `AssigneeFilterViewModel`, `DateRangeFilter` and `FilterChoiceViewModel` (from `InboxChoiceViewModel`), with the words Assignee and Member instead of Charge and Colleague, used by both view models, and one `AssigneeFilterView`. `DateRangeFilter` reports a backwards range and leaves the reaction to its owner: the inbox swaps, the book refuses, as today.

**Mind.** One of the two range behaviours changes visibly. About five test files touch these filters (CustomerBookViewModelTests, InboxFilterViewModelTests, InboxFilterHeadlessTests, InboxFilterPictureTests, BackHeadlessTests). File count partly estimated.

## Constraints

- Behaviour stays as it is, except where a part says that a fault is repaired. A repaired fault gets a test that fails without the repair.
- No packet, opcode, stored value, text a person reads, environment variable or applied migration changes unless a part says so.
- Wrong: a wrapper, alias or second name that keeps the old form alive beside the new one.
- Wrong: widening a part because more could be improved. Write further ideas in the pull request.
- A part whose evidence no longer holds is left out, and the pull request says why.
- No test is deleted or weakened unless a part says so. Instructions in `.agents/skills` that become wrong are corrected in the same pull request.
- What is stored of a filter between two starts is read as before.
- The chips look the same: pictures of both panels, light and dark, desktop and phone, before and after, with invented names.
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue, not an ad-hoc change.

## Definition of done

- [ ] Each part is done as written, or the pull request names what was left out and why
- [ ] One set of tests runs the shared filter for both owners, and one test for each owner shows its own answer to a backwards range
- [ ] A test takes the right to assign away while a colleague is chosen, in both panels
- [ ] The test projects of every changed project and the architecture tests pass on the final code; the pull request names what only CI can run
- [ ] No new member, type or file is unused, and no old name is left: `git grep` for each name that went finds nothing outside `docs/execution/`

## Verification

Build each changed project and run its test project with `-c Release`, one command at a time, then `tests/architecture/Nx.Architecture.Tests`. Without Docker add `--filter "Category!=Integration"` and say so.

## Out of scope

- The other parts of this round; they have prompts of their own. Everything under `wasm/` and `tests/wasm/` unless a part names a file there.
