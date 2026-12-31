# 738 — Make the list of people and a person's page calm

> **Type:** feat
> **Scope:** `wasm`, people
> **Depends on:** 733, 734, 716, 717, 718 and 719, all merged. It runs alone on these files.
> **Declared paths:**
> - `wasm/Nx.Web/Pages/`: `Members.razor`, `Member.razor`, `StaffRecord.razor`
> - `wasm/Nx.Web/Components/`: `PeopleList.razor`, `Person*.razor`, `Member*.razor`, `Staff*`, `EditMemberDialog.razor`, `ProvisionMemberDialog.razor`, `CheckboxSelection.cs`
> - `wasm/Nx.Web.ViewModels/Screens/`: `PeopleListScreen.cs`, `Member*.cs`, `Staff*.cs`, `Person*.cs`
> - `wasm/Nx.Web/wwwroot/css/`: the people sheet and what 716 to 719 added for these pages
> - `wasm/Nx.Web/Resources/Strings.resx`, `wasm/Nx.Web/Resources/Strings.en.resx`
> - `wasm/Nx.Web/e2e/smoke.mjs`, `wasm/Nx.Web/README.md`, `.agents/skills/admin-portal/SKILL.md`
> - `tests/wasm/Nx.Web.Tests/`

## Context

725 made one list of people out of two. It is right but heavy: eight columns, a green badge on almost everybody, sentences beside checkboxes. This prompt changes how the list and the page look and what they show first. Every rule of 725 on who sees what stays. Use the pieces of 733 as README describes them.

## Findings

**As merged:** 725 `8f011aa1`, 716 `04a0d86d`, 717 `20c14f31`, 718 `e6b4d374`, 719 `b4831900`, 733 `58ca79b6`, 734 `a00450d4`, 735 `fac4d75f`, 736 `920642bf`, 737 `746a51e0`. Read the code of master first: line numbers below are older. `check_instructions.py` reports 13 findings on master; add none.

- Seen in the pictures of 719: the rows are tall because of the long badge "Chưa đăng nhập hoặc chưa đổi mật khẩu", and names and roles wrap in the table for whoever may not read records. A short badge ("Chưa đăng nhập") with the whole sentence as its title and accessible text is allowed; change the smoke lines that wait for it.
Read at 0f5667c1, before 716 to 719 existed; their merged code goes before anything said here. **Nobody rendered these pages.**

- `Components/PeopleList.razor` has a search, three selects and two checkboxes in the toolbar (:13-64), select all among them (:57-63), and eight columns. The reason why somebody cannot be chosen stands as text beside the checkbox (:103-116). Everybody without trouble has a green badge "Hoạt động" (:136-139).
- Smoke finds a person by the whole text of `td.person-name` and a state by the badge in `td.person-sign-in` (`e2e/smoke.mjs:1487-1494`). It waits for "Đã khóa" and "Chưa đăng nhập hoặc chưa đổi mật khẩu" (:1552,1559), reads the badge again at :3456 and :3496, and uses `#members-select-all` (:1546-1582). `StaffPageTests.cs:101-114` counts `person-sign-in` and `act-select`.
- Whoever has no `staff.record.read` gets the other table with other requests (725, decision 1).
- Seen by the coordinator in the pictures of 718 (branch `pictures/718-portal-staff-record-details`): the cards of a person's page touch each other without a gap; at 390px the six tabs take three rows and the first fact starts below 450px; two selects of the list both read "Tất cả" without saying of what; "Sửa" stands as a row of its own in every card; the first card has no title.
- Seen in the pictures of 717 and 716 (branches `pictures/717-portal-staff-files`, `pictures/716-staff-reminders`): the files tab stands under a second box "Còn thiếu", right below the one of the page; every PDF repeats "Loại tệp này không xem được ở đây; tải xuống để mở trên thiết bị của bạn."; with 717's tab a phone shows seven tabs in three rows; the area "Nhân sự" has four pages in its strip, which at 390px takes two rows.
- `Components/PersonPage.razor` holds the person who leaves with a change by `LeavingLosesForm` (:134), which asks only while signed in, with the right, and editing.

## Decided

1. **Five columns** from 900px: choice; person (the name, and below it position and department in their own element, outside the text of `td.person-name`; the avatar of 719 likewise); sign-in, with the e-mail below; roles, two and then "+2"; what needs attention. Then "…".
2. **A badge only for what is unusual:** locked, not signed in yet, does not sign in, unseen for long. Somebody active shows only when they were last seen.
3. **Who cannot be chosen** has a disabled checkbox whose label is the reason, for a pointer and for a screen reader. The bulk bar says how many were left out and why.
4. **Filter bar:** search, "Lọc" with the choices of 725, chips, "Xóa lọc". Select all stands in the head of the table, and above the list on a phone; `#members-select-all` stays.
5. **Phone:** name; position and department; one line on sign-in only when unusual; what needs attention. At most 120px per person, at 390px, for somebody without trouble.
6. **The other table,** for whoever may not read records, gets the same look with its own columns, and no hint that records exist.
7. **A person's page:** way back; name; one line of facts; badges only for the unusual; "Sửa"; the rest in "…"; then `.tabs`. A section with nothing entered is one line, not a table of "chưa nhập". What is missing is said once, on top.
   The cards keep the normal gap; "Sửa" stands in the head of its card, and every card has a title. At 390px the tabs are one row that scrolls sideways by itself, with the chosen one in view, and each choice of the filter says what it is about.
   On the files tab the missing papers are named in one line that does not look like the page's own box, and the sentence on files that open on the reader's device stands once on the tab.
8. "Thêm nhân viên" is the only solid button of the list. Import and export are in "…": "Nhập từ tệp", "Tải về tệp".

## Tasks

1. Read what 716, 717, 718 and 719 put on these pages. Give each its place in the decisions above and list it in the PR.
2. Change the list, the other table and the page as decided, in both languages.
3. Tests: the name cell holds the name alone, with position, department and avatar present; no badge for somebody active; the reason is the label of the disabled checkbox; without `staff.record.read` the same requests as before and no word on records; the question on leaving after a lost session and a lost right.
4. Smoke: only the lines a decision contradicts; the steps on bulk actions, locking and import keep proving what they prove.
5. README and the skill where they describe the list.

## Constraints

- D10, D12, D17 and the decisions of 725 and 716 to 719. No new request, no change of rights, filters or addresses. The values of `check=` keep their names.
- Do not put position, department or an avatar's letters into `td.person-name`: tests and smoke compare its whole text.
- A phone number, an identity number or a salary never appears in the list.
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue, not an ad-hoc change.

## Definition of done

- [ ] The tests of task 3 fail when their rule is reverted, and smoke passes.
- [ ] At 1093, 1280 and 1366px the list does not scroll inside; at 390px a person without trouble takes at most 120px.
- [ ] Every present function is still reachable; the PR lists where each went.
- [ ] Screenshots before and after of each page (the list as reader and as non-reader, filtered, with a selection; a person complete, empty, without sign-in, locked; every tab) at 1366x768 and 390x844, light and dark, invented data only. The executor looked at each and lists what it corrected.

## Verification

```bash
dotnet build wasm/Nx.Web/Nx.Web.csproj -c Release
dotnet build tests/wasm/Nx.Web.Tests/Nx.Web.Tests.csproj -c Release
dotnet test tests/wasm/Nx.Web.Tests/Nx.Web.Tests.csproj -c Release --no-build --verbosity minimal
dotnet build tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --no-build --verbosity minimal
```

Then the smoke run as README describes it; it ends with `SMOKE PASSED`.

## Out of scope

- Joining staff groups and departments: a question for the owner. Any server change.
