# 769 — CRM screens keep their place while they load

> **Type:** feat
> **Scope:** `ui`
> **Depends on:** 764, 765, 781 (merged). In parallel: 763 (start of the app), 767 (reused rows; owns the chat and message lists and new files in `Controls/`), 786 (deletes client tests)
> **Declared paths:**
> - `ui/Nx.UI.ViewModels/Workspace/Customers/`, `ui/Nx.UI.ViewModels/Workspace/Omnichannel/CustomerCareViewModel.cs`
> - `ui/Nx.UI.Components/Views/Customers/`, `ui/Nx.UI.Components/Views/Details/CustomerCareCardView.axaml` and `.axaml.cs`
> - `ui/Nx.UI.Components/Controls/SkeletonRows.cs` (new kinds)
> - `ui/Nx.UI.Core/Localization/`, both `.resx`, only for a missing text; `tests/app/`

## Context

The owner finds the app not smooth on phones (2026-12-31). In the CRM every change of a filter empties the screen, the board has one loading state for all columns, and the care card grows when its data arrives.

## Findings (master 2d24ec66)

- `CustomerListViewModel.StartOver` (:1320) and `CustomerBookViewModel.StartOver` (:565) clear all rows before the read is sent. `_generation` already drops late answers.
- `CustomerListViewModel.ShowState` (:2232) has one `IsLoading` over all columns, true only while every column is empty.
- `CustomerCareViewModel.LoadAsync` (:413) reads the deals and then the tasks, one after the other.
- 765 brought `SkeletonRows` (drawn in one pass, no child, no animation) and `LoadingPlaceholder` (shown after 200 ms, then for at least 300 ms, gone at once on a failure). Use both; make no second timing.
- `ReadNamesAsync` of the customer book: an answer with colleagues' names that comes after the book was closed is still applied. The list already guards against it since 781.

## Tasks

1. After another filter, search or pipeline the old rows stay in place, dimmed and not usable by pointer, keyboard or screen reader, until the answer comes or the placeholder's delay has passed; then the skeleton stands there. After a failure the old rows are gone and the failure is shown: rows of the old question never stand under a new filter.
   - While they are old they are not part of the state: no push, move, drag, count or selection acts on them, and `_byContact` does not give them out.
   - An account that closes or locks drops them at once (D17).
2. The board has a loading state for each column. A column that answered shows its cards while another still loads; a failed column does not hide the others beyond what the failure line does today.
3. Skeleton kinds for a row of the book, a board card and the care card, each with the height of the real row (at most 1 px apart) on phone and desktop width.
4. The record opened from a row shows name, picture and step of that row at once. The lower part does not move when the care data arrives.
5. Deals and tasks are read at the same time. Each result is applied by the rules that are there now; a failure of one is still a failure of the card.
6. The book drops names that arrive after it was closed or asked again.
7. One polite announcement for a screen reader, only when a skeleton is really shown.

No change of wire, server or stored data; nothing of the CRM is written to the device.

## Definition of done

- Tests on a fake clock: a filter answered within 200 ms never shows an empty list or a skeleton; a slow one shows old rows, then the skeleton, then the new rows; a refused one shows the failure and no old row; old rows cannot be opened, dragged or focused, and a push for one of them neither brings it back nor counts; the answer of an old filter changes nothing; one slow column of three; both reads of the care card are sent before either answers; the parts of the record move 0 px; late names are dropped.
- The heights of the skeleton kinds are tested against the real rows.
- The existing CRM tests pass; one whose expectation was "rows go at once" is changed to the new rule and named in the PR.
- UI tests (in parts, one after another) and `tests/architecture/Nx.Architecture.Tests` pass. Pictures of the loading states at 360 and 1320 in both themes, with invented names.
- A draft pull request with green `CI gate`.
