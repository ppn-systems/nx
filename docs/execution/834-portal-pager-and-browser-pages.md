# 834 — One foot for every list of the portal, with page numbers

> **Type:** feat
> **Scope:** `wasm`
> **Depends on:** 831 and 832. Not on 833: this prompt pages only what the browser already holds. R3 to R9 start after it.
> **Declared paths:**
> - `wasm/Nx.Web/Components/{Pager,SortHead,ListState}.razor`
> - `wasm/Nx.Web.ViewModels/Screens/{PageState,PageItems}.cs`
> - `wasm/Nx.Web/wwwroot/css/{lists,crm,controls}.css`, `wasm/Nx.Web/wwwroot/img/icon-chevron.svg`, `wasm/Nx.Web/wwwroot/js/**`
> - `wasm/Nx.Web/Components/People/{PeopleList,PersonPickDialog,MemberSearchStatus}.razor`
> - `wasm/Nx.Web/Components/Crm/CustomerBookView.razor`, `wasm/Nx.Web/Components/FileLibrary/**`
> - `wasm/Nx.Web/Pages/People/{Members,StaffReminders}.razor`
> - `wasm/Nx.Web/Pages/Organization/{Announcements,Audit,DataRequests,Files,Rooms,Units,UnitMembers}.razor`
> - `wasm/Nx.Web/Pages/Crm/{Customers,Tasks,Statistics}.razor`, `wasm/Nx.Web/Pages/Omnichannel/QuickReplies.razor`
> - `wasm/Nx.Web.ViewModels/Screens/Organization/OrganizationUnit*.cs`, `wasm/Nx.Web.ViewModels/Screens/Omnichannel/QuickRepliesScreen*.cs`
> - `wasm/Nx.Web/Resources/Strings*.resx`, `wasm/Nx.Web/README.md`, `wasm/Nx.Web/e2e/smoke.mjs`
> - `tests/wasm/**`, `.agents/skills/admin-portal/**`

**Skills:** `admin-portal`, `testing`, `csharp-conventions`, `agent-instructions`.

## Context

The owner asked for pages in the lists of the portal. Ten places write the foot of a list by hand, and each says it differently. This prompt makes the one foot, puts it everywhere, and turns on page numbers where no server is needed. D12 holds: no name, no search text in an address.

## Reference (read first, never merge)

Branch `pictures/834-portal-paging` (an unrelated history): `design.md` is the standard, sections 2, 4 and 5; `mock/css/paging.css` the finished rules; `mock/pager-*.png` every state of the foot, `mock/people-*.png` and `people-selected-*.png` how it stands under a list (that list is R3, not this prompt); `mock/build.mjs`, function `items`, which numbers are shown. Take files out with `git show FETCH_HEAD:<path>`; commit none of it but the style rules and `icon-chevron.svg`. All names in it are invented.

## Findings

Read at `f3e202738`; 831 and 832 change these files, so look again.

- Verified: `class="pager"` is written in `PeopleList`, `PersonPickDialog`, `Announcements`, `Audit`, `DataRequests`, `Files`, `Members` and twice in `Rooms`. `Customers`, `CustomerBookView`, `Tasks`, `StaffReminders` and `MemberSearchStatus` have a foot without it.
- Verified: `UnitMembers.razor` draws every member and every candidate at once, up to 5,000 rows; `QuickReplies.razor` up to 500.
- Verified: two heads that order exist, made differently: `.book-sort` (arrows are letters in `crm.css`) and `btn--link` in `Statistics`.
- Verified: `Css_EveryClassIsUsedByMarkupOrScript` fails for a class no page uses, so `.select-all-bar` of the mock stays out; R3 brings it.
- Verified: `UnitMembers` has an unsaved draft (`IsDirty`) but no question on leaving; R5 brings it. People to add come from the whole account list only for who may read that (`_fromDirectory`); for others from `MemberSearch`, 200 at a time with its own "Tải thêm".
- Verified: `smoke.mjs` and tests find `.member-search-load-more`, `people-more` and `data-library-more`; ids and these marks stay.
- Suspected: after 832 a page keeps its place when one comes back from a record; if not, `PageState` has to hold it. Check in `smoke.mjs`.

## Tasks

1. **`Pager`**, the only place that writes `class="pager"`, in three forms: numbers, two directions (words given by the page), load more (today's button and what it says today). In: page, size, total, "more than", the word for what is counted in singular and plural, whether it is loading. Out: page, size. States and widths as in section 4 of the design. A page is a link where the address holds the page, else a button.
2. **`PageItems`**: page and number of pages in, the items out; at most 7, first and last always among them.
3. **`PageState`**: page, size (20, 50, 100), order and direction, as section 5 of the design says: reading and writing the address, page 1 on a new filter, search or order, the first visible row on a new size, "page past the end" corrected by replacing the entry: to the last page there is, if that is empty too to page 1, then no more. A page beyond 10,000 rows is brought back before anybody is asked. It never writes the page while the screen says that the question holds free text.
4. **`SortHead`** draws the whole `th`: `scope`, `aria-sort` and the button in it. Used by `CustomerBookView` and `Statistics`. The ids `book-sort-…` and the classes `act-sort-…` stay.
5. Every foot listed above goes through `Pager`; server lists in the form "load more", so nothing changes for the reader but the look.
6. Page numbers in the browser for members of a unit (members and candidates each with their own; only the members in the address), units and quick replies, 50 a page. Candidates have numbers only where the browser holds everybody; where they come from `MemberSearch` the foot is "load more" and nothing else. When adding, removing, saving or a search leaves the page shown empty, the last page with rows is shown. Search and filters look through all entries, not the page. The draft of a unit speaks of all pages and survives each change of page, Back included: a new address of the same unit loads nothing again.
7. After a page change: focus to the head of the list, its top in view, and the range is announced once. A press while loading wins over the one before.
8. README, "Lists", and the skill `admin-portal`: which form for which list, and that a foot is `Pager` and nothing else.
9. Tests, among them: the items for 1, 7, 8 and 103 pages at the first, a middle and the last page; the size change of section 5 (row 101: page 3 at 50, page 2 at 100); no word of a search in the address; Back after two page changes; a draft over two pages saves both; removing the only person of the last page shows the page before; `page=99999` in the address asks nobody for it; two empty answers in a row end on page 1 without a third correction; no page buttons for one page, only the number for 20 entries.

## Constraints

- D12 and `admin-portal`: names and search text stand in no address, title, log or browser store. The size is not kept between visits.
- Wrong: a second foot for "load more" beside `Pager`. Then the next page writes its own again.
- Wrong: cutting the list before the search. The person on page 3 would not be found.
- Wrong: turning server lists into pages by loading everything first.
- No packet, package, font or inline style. Both languages; English says "1 person" and "2 people".
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue, not an ad-hoc change.

## Definition of done

- [ ] A guard test fails when `class="pager` is written anywhere but in `Pager.razor`, when a sheet other than `lists.css` gives `.pager` a rule, and when `aria-sort` is written anywhere but in `SortHead.razor`
- [ ] `/units/<id>` with 5,000 members draws at most 100 rows of members and 100 of candidates; 50 each by default
- [ ] The foot is one line (all controls of equal top and height, 1 px allowed) at 900, 1000, 1280, 1366 and 1440 px with a total of 5,120 and with "hơn 10.000"; at 390 and 320 px nothing goes sideways and every button is 44 px high: part of `measureLayout()` in `smoke.mjs`, against a page that shows these totals in a test
- [ ] By keyboard alone: next page, a page by number, the size; `aria-current="page"` is on exactly one item
- [ ] `Nx.Web.Tests`, the architecture tests and `smoke.mjs` pass on the final code
- [ ] Pictures of members of a unit, quick replies, customers and the audit log at 1440 and 390 px, light and dark, with invented data, beside `mock/pager-*.png`

## Verification

```bash
dotnet build wasm/Nx.Web/Nx.Web.csproj -c Release
dotnet test tests/wasm/Nx.Web.Tests/Nx.Web.Tests.csproj -c Release --verbosity minimal
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
node wasm/Nx.Web/e2e/smoke.mjs
```

## Out of scope

- Page numbers on people, customers, rooms and the audit log: R3, R6, R8 and R9, with the server of 833.
- Ticks over several pages and new filters: R3.
- Channel accounts and duty: R7.
