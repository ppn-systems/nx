# 837 — The portal redesigned: the list of people

> **Type:** feat
> **Scope:** `wasm`
> **Depends on:** 831, 832 and 833, 834 merged. May run beside 838, 839, 840, 841, 842, 843.
> **Declared paths:**
> - `wasm/Nx.Web/Pages/People/Members.razor`
> - `wasm/Nx.Web/Components/People/{PeopleList,PersonAddDialog}.razor`
> - `wasm/Nx.Web/Components/People/{Bulk,Dialogs}/*`
> - `wasm/Nx.Web/Components/StaffRecords/StaffRetentionLine.razor`
> - `wasm/Nx.Web.ViewModels/Screens/People/{MembersScreen,PeopleListScreen,PersonAddForm,PersonInput,AccountCheck,AccountCheckRules,GiveSignInRequest}.cs`
> - `wasm/Nx.Web.ViewModels/Screens/People/{Bulk,Dialogs}/*`
> - `wasm/Nx.Web.ViewModels/Screens/StaffRecords/{StaffRetention,StaffListFilter,StaffMarks}.cs`
> - `wasm/Nx.Web/wwwroot/css/`: people.css; `wasm/Nx.Web/wwwroot/js/**` only for what these pages need
> - `wasm/Nx.Web/Resources/Strings*.resx`: Members_* and Bulk_*; `wasm/Nx.Web/e2e/smoke.mjs`: the flows and table lines of these pages
> - `wasm/Nx.Web/README.md` and `.agents/skills/admin-portal/**`: only the paragraphs about these pages
> - `wasm/Nx.Web/Components/Pager.razor`, `wasm/Nx.Web/wwwroot/js/menu.js`, `tests/wasm/**/Components/PagerTests.cs`: only decision 6
> - Tests: tests/wasm/**/People/**; guards under `tests/wasm` where these pages are named
> - `tests/architecture/Nx.Architecture.Tests/DeadCode/DeadMemberAllowList.cs`

**Skills:** `admin-portal`, `testing`, `csharp-conventions`, `identity-and-privacy`.

## Context

The owner asked for a portal that is beautiful, easy to use and good enough for a large company. 831 made the shared parts, 832 the frame, 834 the foot of the lists. This prompt redoes one group of pages with them.

## Reference (read first, never merge)

- Branch `pictures/831-portal-redesign` (an unrelated history): `design.md` is the standard: §1 to §4 in full, of §5 the parts "People (`members-*`)", and in §8 the findings (A…, B…) those parts name. `mock/css` holds the finished style sheets, `mock/*.html` the markup. Pictures: `members-*`, `members-filter-*`, `members-selection-*`, `pair-members`; of the paging branch `people-*` and `people-selected-*`.
- Branch `pictures/834-portal-paging`: its `design.md` rules wherever the first one says that there are no totals, no order or no page numbers.
- Take files out with `git show FETCH_HEAD:<path>`; commit none of them but style rules. All names in them are invented. Words in the pictures are proposals: where the skill `admin-portal` or the README fixes a word, that word stands.

## Decided

1. Every finding that §5 settles for these pages is settled, each named in the pull request with what was done. One that turns out to be wrong is said there and left.
2. columns and order of §5; the total stands beside the title; the time staff records are kept is an entry of the "…" of the page, readable for every reader of staff records, its field only for who may change it today; the box in the head is half set while some are chosen (`indeterminate` can only be set by script: one line in `wwwroot/js/menu.js` or a new small file, allowed here); the highest role comes from `Priority`; never the phone in the list; adding with the switch first. Email column gone below 1400 px: the flows of `smoke.mjs` at 1366 that read the email in the row must look elsewhere.
3. Lists: The list is numbered with `Pager` and `PageState` (834) and reads `ListPeople` by `Page` (833), for readers of staff records and for readers of accounts alike; `ListMembersForAdmin` no longer fills this page. Heads name, start date and sign-in order the list through `SortHead`, department through the panel; the bar holds working, department and role, the rest goes into the panel. Ticks, 'all who match' (at most 500, five reads of 100 by cursor, ids frozen) and the typed number for locking more than 50 follow section 3 of the paging design. `MemberBulk` keeps the rows it ticked itself and reads them again by `AccountIds`, before the run and where it does so during it, not by `ListMembersForAdmin`. What the screen takes from the whole list today needs its own source: one's own roles (`RoleAuthority`), the number of active owners, and the accounts a file is compared with. Remove the entries of 833 in `DeadMemberAllowList` that name page R3 (this prompt).
4. Forms use `FieldError`: the error stands under its field, the focus goes to the first one. Questions, empty lists, folds and bars are `ConfirmDialog`, `ListState`, `Fold` and `ListToolbar`, never written again.
5. Where the design needs something the server does not send, it is left out and named in the pull request. No packet, migration or server change.
6. Three small faults of `Pager`, found in the review of 834, are repaired here in a commit of their own, pushed first, so that the other groups can merge it: a change of size from the keyboard keeps the focus on the size control, also when the page number changes with it; a page past the end in the address is corrected on loading without moving the focus or the scroll; a number too long for an `int` in the jump field goes to the last page. Each gets a test. The other groups leave `Pager` alone.

## Tasks

1. Before changing a page, take its picture at 1366 and 390 px. A page described only in words gets a first picture of the new form; compare it with a picture of the reference that is closest and repair what does not match before going on.
2. Redo the pages.
3. Tests for each rule under "Decided", with the cases of "Definition of done".
4. Remove the `tall` and `pending` entries of these pages from the table in `smoke.mjs`, or say there why one stays.

## Constraints

- D12: no message text, no name of a file of a private channel or a 1-1 message, no name, phone number or search text in an address, a title, a log or the browser's store.
- What a member may not see or do today stays so. Rights are asked with the same rules as now; a part without the right is not drawn.
- Ids, `act-*` classes and keywords in addresses stay. No inline style, no package, no font. Both languages.
- Other groups work at the same time. Nobody edits tokens, base, controls, lists, dialogs, layout or a shared part. Something missing there: put the rule in the own sheet and say so. Resource keys go directly after the last key with the same prefix, never at the end of the file.
- Wrong: making a page look right at 1366 px only. A phone, a dark theme, English and very long names are part of it.
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue, not an ad-hoc change.

## Definition of done

- [ ] rows are 56 px with the longest names of the seed; "+2" tells all roles to a screen reader; adding without sign-in asks neither email nor password.
- [ ] `Nx.Web.Tests`, the architecture tests and `smoke.mjs` with its layout check pass on the final code
- [ ] Everything on these pages can be reached and used by keyboard; focus is never lost after an act
- [ ] Pictures of every page of this group, before and after, at 1366 and 390 px, light and dark, with invented data, beside those of the reference

## Verification

```bash
dotnet build wasm/Nx.Web/Nx.Web.csproj -c Release
dotnet test tests/wasm/Nx.Web.Tests/Nx.Web.Tests.csproj -c Release --verbosity minimal
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
node wasm/Nx.Web/e2e/smoke.mjs
```

## Out of scope

- Pages of the other groups, and what §6 of the design leaves out.
