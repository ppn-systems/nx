# 735 — Make customers and figures easy to read

> **Type:** feat
> **Scope:** `wasm`, the customer area and its tags
> **Depends on:** 733 (58ca79b6) and 734 (a00450d4), merged. 718 (staff record details) is still running. May run beside 716, 717, 736 and 737; all share the text files, README and smoke, so merge `origin/master` when told.
> **Declared paths:**
> - `wasm/Nx.Web/Pages/`: `Customers.razor`, `CustomerRecord.razor`, `Tasks.razor`, `Statistics.razor`, `DealStages.razor`, `Tags.razor`
> - `wasm/Nx.Web/Components/`: `Customer*.razor`, `CareChart.razor`, `CrmPage.cs`, `CrmPipelineText.cs`
> - `wasm/Nx.Web.ViewModels/Screens/`: `Crm*.cs`, `Customer*.cs`, `Care*.cs`, `DealStage*.cs`, `DealPipelineForm.cs`, `Tag*.cs`
> - `wasm/Nx.Web/wwwroot/css/`: the crm sheet; `wasm/Nx.Web/wwwroot/js/board.js`
> - `wasm/Nx.Web/Resources/Strings.resx`, `wasm/Nx.Web/Resources/Strings.en.resx`
> - `wasm/Nx.Web/e2e/smoke.mjs`, `wasm/Nx.Web/README.md`, `.agents/skills/admin-portal/SKILL.md`
> - `tests/wasm/Nx.Web.Tests/`

## Context

The owner wants the portal redone so that it looks good and has criticised several lists for one thing. The customer page still has three views, two of them lists. Use the pieces of 733 as README describes them.

## Findings

Read at 0f5667c1, before 733 (58ca79b6) and 734 (a00450d4) were merged: look every line up again; markup, sheets, titles and the smoke test have changed. Pictures of all pages after 733 are on the branch `pictures/733-portal-look`. 734 fixed the names and order of the menu and made each page's title its word in the menu, which below 900px is hidden from sight: keep that.

- `Pages/Customers.razor:16-20` offers "Bảng", "Danh sách" and "Tất cả khách". `#crm-list` (:153-189) is also what `#crm-without-step` opens (:145-150); `#crm-elsewhere` leads to every customer (:191-196). It shows each deal's next task.
- `#crm-view-list` is used in `CrmAccessTests.cs:110`, `CrmPipelinesPageTests.cs:70,470`, `CustomerBookPageTests.cs:53,58`, `CustomersPageTests.cs:81-82` and `e2e/smoke.mjs:2558`.
- The book has nine columns, four of them sortable (`Components/CustomerBookView.razor:54-65`); the arrow appears only on the active one. `CustomerBookPageTests.cs:67-79` pins the nine cells and one link per row.
- The board has one column below 700px. Its dashed edge is `--border-subtle` on `--surface-2` and hardly visible (`wwwroot/css/components.css:519-589`, before 733).
- The figures page shows nine tiles in two groups at once (`Pages/Statistics.razor:76-98`), a long help text (:25), and hides the table of days from sight (:101-136). `CareChart.razor` draws bars without a readable value.
- `Pages/DealStages.razor` shows a table of pipelines, one of steps and two of archived ones even for a shop with one pipeline. `Pages/Tags.razor` starts with a quota (:18), names colours in a column (:28), and always shows the archived table (:56-86).

## Decided

1. **Two views:** "Bảng" (`#crm-view-board`) and "Tất cả khách" (`#crm-view-book`). `#crm-view-list` goes. `#crm-list` stays behind `#crm-without-step`, with a way back to the board. A stored choice or an old address that names the list opens the book.
2. **The book, seven columns:** customer with the channel as second line, outside the link; phone; step; tags, two and then "+3"; person in charge; bought ("3 lần, gần nhất 08/03/2026"); last message. Heads that sort show a faint arrow, the active one a clear one. The bought column sorts by times; the other orders of today stay in the filter panel. Numbers stay as the server sends them.
3. **One filter bar** for both views. Import and export go into "…"; "Thêm khách" is the solid button.
4. **Phone row:** name; phone; one line "Bước · người phụ trách · ngày" without labels; tags only if there are any. About 90px high.
5. **Board:** white columns with an edge, at least 200px wide; from 900px the board scrolls sideways by itself, never the page.
6. **A customer's page:** two columns where they fit: on the left who it is and the deal, on the right tasks and history. "Có đơn" and "Không mua" stay visible; moving and rare actions go into "…".
7. **Tasks:** "Xong" and "Hẹn lại" stay visible in every row, 44px high on a phone.
8. **Figures:** four tiles for now and four for the period; the rest under "Xem thêm số liệu", closed. Help under "Cách tính". "Thời gian chờ ở giữa (trung vị)" becomes "Thời gian chờ thường gặp" | "Usual wait".
9. **Chart:** bars in the accent colour at most 40px wide, two guide lines, dates below. A tap or the keyboard on a bar shows its day and value as text. A single day is a number, not a chart. The table of days is visible under "Xem dạng bảng".
10. **Tags** are shown in their own colour with their name. The editor offers the colours as a grid with their names. Archived tags are closed. The quota appears only near its limit.
11. **Sales steps:** one pipeline opens on its steps. More than one are `.tabs`. Archived pipelines and steps share one closed block. One visible button per row, the rest in "…".

## Tasks

1. Change views, book, board, customer page, tasks, figures, tags and steps as decided, in both languages.
2. Replace the uses of `#crm-view-list` in tests and smoke by the way that remains; none is deleted without what it proves being proved elsewhere.
3. Tests: an old choice of the list opens the book; the customer cell has one link and the channel outside it; the bought cell with none, one and several; one pipeline shows no tabs; a one-day period shows no chart; the chart's value can be read without a pointer.
4. Smoke: at 360x640 the book shows at least three customers; at 390x844 its first row starts above 320px; at 1093, 1280 and 1366px the book does not scroll inside.
5. README and the skill where they name the views.

## Constraints

- D9, D12, D14, D17. No amount in the book, no message text, phone numbers masked exactly as today. No search text or name in the address.
- Rights, requests and what a member may see do not change. No server change; a figure the server does not send is not shown.
- Do not call the book "Danh sách": that was the other view.
- Colour alone never carries a tag, a state or a value.
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue, not an ad-hoc change.

## Definition of done

- [ ] The tests of task 3 fail when their rule is reverted; the smoke checks of task 4 pass.
- [ ] The PR says where the next task of a deal is now seen: on the board's card (`Components/CustomerCard.razor:34-42`) and in Việc cần làm.
- [ ] Every function of the three old views is still reachable; the PR lists where each went.
- [ ] Screenshots before and after of each page (board, book, customer, tasks, figures for a day and a month, steps with one and two pipelines, tags) at 1366x768 and 390x844, light and dark, invented data only. The executor looked at each and lists what it corrected.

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

- New figures, a total of customers the server does not send, changing how anything is counted. The chat client.
