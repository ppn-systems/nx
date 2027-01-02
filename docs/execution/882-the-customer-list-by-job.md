# 882 — Totals and columns of the customer list stand apart from it

> **Type:** refactor
> **Scope:** `client`
> **Depends on:** 869 merged. 872, 873, 878 and 881 run at the same time in the app; 881 edits `WorkspaceViewModel` and the lock of `CustomerBookViewModel`.
> **Declared paths:**
> - `ui/Nx.UI.ViewModels/Workspace/Customers/**`, without `Book/`
> - `tests/app/Nx.UI.Tests/**`, `tests/architecture/Nx.Architecture.Tests/**`
> - `.agents/skills/{avalonia-client,omnichannel}/**`

**Skills:** `avalonia-client`, `omnichannel`, `testing`, `csharp-conventions`.

## Context

The owner asked on 2027-01-02 for a second round of refactoring: clear names, one place for one thing, a project that is easy to extend. Seven readers went through the repository at `27fb6de8a`, and a second reader checked every proposal in the code. One class of 2,400 lines holds the totals, the columns of the board, the pushes and the acts of a deal, so every change of the customers section edits it.

## Work

Lines and numbers are those of `27fb6de8a`; find a member by its name. Where "What is wrong" and "Do" differ, "Do" holds. One commit for each part.

### 1. Divide CustomerListViewModel by job and name it for what it is (CU4)

**What is wrong.** Workspace/Customers/CustomerListViewModel.cs: 2433 lines, about 60 fields, 11 commits. Separate jobs: writes of deals and tasks (MoveAsync 823, CloseCard 903, ReopenCardAsync 915, FinishAsync 1015, RescheduleToAsync 1052), totals and clock (1949-2160), view and filter choice (515-720, 2280-2340), rows and their columns (1447-1895: Take, Fits, HomeOf, Refit), pushes (1134-1265). It hosts board, list and book, so 'List' names only one of its views.

**Checked by a second reader.** The split is right after the three helpers. The rename is not: contracts, server and portal call it the customer list (ListCustomers, CustomerListService, CustomerListScreen). Renaming only the client class makes two words for one thing.

**Do.** After CU2, CU3 and CU5: extract CustomerTotalsReader (totals, next due, clock) and CustomerBuckets (rows, fit, home column, pushed changes), code moved unchanged. CustomerListViewModel keeps its name and its bound properties. Measure after the first extraction and stop if the second only moves fields back and forth.

**Mind.** Ordering between pushes, in-flight moves (_moving) and page reads is subtle; move code unchanged first. Four CustomerListViewModelTests files cover it. File count estimated.

## Constraints

- Behaviour stays as it is, except where a part says that a fault is repaired. A repaired fault gets a test that fails without the repair.
- No packet, opcode, stored value, text a person reads, environment variable or applied migration changes unless a part says so.
- Wrong: a wrapper, alias or second name that keeps the old form alive beside the new one.
- Wrong: widening a part because more could be improved. Write further ideas in the pull request.
- A part whose evidence no longer holds is left out, and the pull request says why.
- No test is deleted or weakened unless a part says so. Instructions in `.agents/skills` that become wrong are corrected in the same pull request.
- Move code unchanged first, in a commit of its own, and only then tidy.
- The order between a push, a move that is under way and a page that arrives stays; the tests for it are named in the pull request.
- Rows and pictures are built as often as today: no more objects for a scroll or a push.
- If the second class only moves fields back and forth, stop after the first and say so with the numbers.
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue, not an ad-hoc change.

## Definition of done

- [ ] Each part is done as written, or the pull request names what was left out and why
- [ ] `CustomerTotalsReader` and, if it is made, `CustomerBuckets` have tests of their own that run without a view model
- [ ] The test projects of every changed project and the architecture tests pass on the final code; the pull request names what only CI can run
- [ ] No new member, type or file is unused, and no old name is left: `git grep` for each name that went finds nothing outside `docs/execution/`

## Verification

Build each changed project and run its test project with `-c Release`, one command at a time, then `tests/architecture/Nx.Architecture.Tests`. Without Docker add `--filter "Category!=Integration"` and say so.

## Out of scope

- The other parts of this round; they have prompts of their own. Everything under `wasm/` and `tests/wasm/` unless a part names a file there.
