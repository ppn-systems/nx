# 737 — Make roles, the log and personal data requests plain

> **Type:** feat
> **Scope:** `wasm`, roles, log, data requests
> **Depends on:** 733 (58ca79b6) and 734 (a00450d4), merged. 718 (staff record details) is still running. May run beside 716, 717, 735 and 736; all share the text files, README and smoke, so merge `origin/master` when told.
> **Declared paths:**
> - `wasm/Nx.Web/Pages/`: `Roles.razor`, `Audit.razor`, `DataRequests.razor`, and a new page for one role
> - `wasm/Nx.Web/Components/`: `Role*.razor`, `RoleText.cs`, `Permission*`, `AuditSentence.razor`, `PersonFilter.razor`
> - `wasm/Nx.Web.ViewModels/Screens/`: `Role*.cs`, `Permission*.cs`, `Audit*.cs`, `DataRequestsScreen.cs`, `NavItem.cs` if the new address needs it; `wasm/Nx.Web.ViewModels/ReturnAddress.cs`
> - `wasm/Nx.Web/wwwroot/css/`: the people sheet
> - `wasm/Nx.Web/Resources/Strings.resx`, `wasm/Nx.Web/Resources/Strings.en.resx`
> - `wasm/Nx.Web/e2e/smoke.mjs`, `wasm/Nx.Web/README.md`, `.agents/skills/admin-portal/SKILL.md`
> - `tests/wasm/Nx.Web.Tests/`

## Context

A shop's administrator thinks "what may the shift leader do?", not in codes, ranks and permission nodes. The owner finds these words too technical. The rules behind them do not change. Use the pieces of 733 as README describes them.

## Findings

Read at 0f5667c1, before 733 (58ca79b6) and 734 (a00450d4) were merged: look every line up again; markup, sheets, titles and the smoke test have changed. Pictures of all pages after 733 are on the branch `pictures/733-portal-look`. 734 fixed the names and order of the menu and made each page's title its word in the menu, which below 900px is hidden from sight: keep that. `VM` is `wasm/Nx.Web.ViewModels/Screens/`.

- `Pages/Roles.razor:47-52` lists name, code, priority, members and number of permissions. `Components/RoleEditorDialog.razor` asks for a code (:99) and a rank from 0 to 255 (:107), opens every group, and offers inheritance (:158). A step before saving shows what changes.
- `RoleDraft` starts at rank 10. A copy takes the source's rank, at most one below the member's own, within 1 to 254 (`OpenCopy` in `VM/RolesScreen.cs`). Below 200, the server refuses the permissions marked `NeedsAdminRank` (`RolesScreen.RankBlocked`), and a member below 200 can change no role at all (`IsBelowAdminRank`). The server demands that a role rank strictly below the caller, except for the standing owner (`server/Nx.Domain/Identity/RoleAuthorizationPolicy.cs:61-71`).
- Smoke uses `#role-slug`, `td.role-slug`, `.perm__node` and `#role-save` twice (`e2e/smoke.mjs:1395-1460,3414-3437`).
- The log has ranges, questions, an action choice, two person filters, chips, day headings and an empty state, all open at once (`Pages/Audit.razor`). Smoke scrolls its lazy list (:3957).
- `Pages/DataRequests.razor:28-38` has eight columns.

## Decided

1. **List of roles:** name, what it is for, how many people. Code and rank are not columns. A description the server does not have is made from the groups of permissions held. Comparing stays the second of the two `.tabs`.
2. **One role is a page** with its own address, for making, changing and copying; reading alone shows the same page without fields. It has: the name; "Bắt đầu từ" (a present role, or empty); the groups of permissions, closed, each with "3 trên 8 quyền" and a search that opens what it finds. A permission's node is not shown except under "Nâng cao".
3. **The code** is made from the name by the portal, without marks. On `Conflict` it tries the next free one once and otherwise shows the field under "Nâng cao". The code of a present role never changes.
4. **The rank** follows one question: "Có quản lý tài khoản của người khác không?" "Không" gives 10, or less if the member's own rank asks for it; "Có" gives 200. Whoever ranks at 200 or below without being the standing owner cannot answer "Có" and is told why. **A present role keeps its rank** unless this answer is changed. The number is shown and can be changed under "Nâng cao", within the member's limit.
   - Choosing a permission marked `NeedsAdminRank` under "Không" says that it needs "Có"; the portal never raises the rank by itself.
   - The page shows which roles this one may manage, when it may manage any, because rank decides that.
5. The step before saving stays and names in words what people with this role gain and lose. Leaving with a change asks, only while signed in and still with the right to the page.
6. **Log:** opens on the last seven days with one search for a person and "Lọc" for question, action and dates. Whether the person did it or it was done to them is a choice inside the filter. Day headings, chips, empty state and lazy loading stay.
7. **Requests for personal data:** what is asked, who, due when, state. The rest opens with the row. Overdue is a badge with the date, and comes first.

## Tasks

1. The role page with its address and way back; the dialog and what only it used go.
2. The log and the requests as decided.
3. Tests:
   - the rank for each answer, for the standing owner, for an administrator at 200, and for a role that had 50 before and is only renamed;
   - `OpenCopy` still leaves out what cannot be granted and says so;
   - `compliance.oversee.read` is never chosen by a copy, a group or a start;
   - a code from a Vietnamese name, a code already taken;
   - the filters of the log give the same query as today for the same choice.
4. Smoke: make a role with name and permissions only, change it, copy it, meet a refusal; use every filter of the log; the lines on `#role-slug` and `td.role-slug` read them where they are now.
5. README and the skill where they describe the role editor.

## Constraints

- D10, D12, D17. Every check of the server stays and its refusals are shown. `compliance.oversee.read` is granted only by choosing it on purpose, with its warning.
- Hiding the rank must never lower or raise the rank of a present role by a save.
- No name of a person in an address, no message text in the log.
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue, not an ad-hoc change.

## Definition of done

- [ ] The tests of task 3 fail when their rule is reverted; the smoke steps of task 4 pass.
- [ ] A role can be made and given a purpose without meeting a code, a number or a permission node.
- [ ] Every present function of the three pages is still reachable; the PR lists where each went.
- [ ] Screenshots before and after of each page (roles, one role new, changed and read only, comparison, log with and without filters, requests with one open) at 1366x768 and 390x844, light and dark, invented data only. The executor looked at each and lists what it corrected.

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

- New permissions, new system roles, any change to rank or audit on the server. The list of people: 738.
