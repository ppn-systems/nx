# 782 — The portal's customer board and book load their parts together

> **Type:** perf
> **Scope:** portal crm
> **Depends on:** none. 778, 779, 780, 781, 783, 784 run beside this one and share no file with it; 751, 762, 764, 765, 772, 774 and 777 are in flight
> **Declared paths:**
> - `wasm/Nx.Web.ViewModels/Screens/CustomerListScreen.cs`
> - `wasm/Nx.Web.ViewModels/Screens/CustomerBookScreen.cs`
> - `wasm/Nx.Web/Pages/Customers.razor`
> - `wasm/Nx.Web/Pages/Tasks.razor`
> - `tests/wasm/Nx.Web.Tests/Crm*.cs`
> - `tests/wasm/Nx.Web.Tests/Customer*.cs`
> - `tests/wasm/Nx.Web.Tests/TasksPageTests.cs`
> - a new test class beside the named ones, if a new test fits none of them

Read the `admin-portal`, `omnichannel`, `csharp-conventions` and `testing` skills first.

Part of the refactoring and performance work the owner asked for on 2026-12-31. The numbers were measured on a throwaway PostgreSQL 16 with 100,000 conversations and 930,000 chat messages, or counted in the code; check them before you build on them.

## Findings (read at `d49a80e6`)

- **Where:** wasm/Nx.Web.ViewModels/Screens/CustomerListScreen.cs:26 (PagesRead), :29 (Gather), :257 (page loop), ~725-785 (push handlers), :807 (FlushAsync); CustomerBookScreen.cs ~150-190 (LoadAsync); limits in server/Nx.Handlers/Omnichannel/OmnichannelCustomerHandlers.cs:43 and :69
- **What:** LoadAsync awaits one call after another: pipelines, totals, totals of every pipeline, up to 10 pages of 50 customers, won, lost, names. That is about 7 to 16 sequential round trips, and nothing is shown until the last ends. OnDealChanged and OnFollowUpChanged already patch the row in memory, then call Invalidate, which after one second runs the full ReloadAsync. CustomerBookScreen.RefreshAsync shows the cheaper way, but its first LoadAsync is also sequential (4 to 6 trips).
- **Checked by a second reader:** In this order. 1) Start the independent reads together once the pipelines are known: totals, every-totals, won, lost and the first customer page. This saves about 3 to 4 round trips per open and per reload. Do the same for the four first reads in CustomerBookScreen. 2) Show the first page before the rest arrives on a first load only; on a reload keep the old rows until all pages are in, or cards will vanish. 3) Only for a deal push that moves a known row to another step inside the shown pipeline, with no step filter, keep the patch and re-read the totals only. Every task change, close, reopen, unknown row or stage-set change keeps the full read, perhaps with a longer gather time when several pages are held. Estimate about -20 / +100 plus tests. CustomersPageTests pins that a signal causes exactly one gathered read. Value: medium to high for step 1, medium for step 3. The section Change below decides where the two differ.

## Goal

the portal's customer board and customer book open after about half the waiting.

## Change

- After the pipelines are known, start totals, all-pipeline totals, first page, won and lost together.
- On a first load only, show the first page before the rest. On a reload, keep the old rows until everything is there, or cards vanish.
- In the book, start its four first reads together and ask for names once instead of twice.

**Leave out.** patching rows from pushes. Filters, order and totals belong to the server.

## Definition of done

- [ ] Measured before and after, in the PR: hold replies in the fake clients of `CrmHarness` and count rounds that wait for each other. Board with up to 50 customers: 6-7 to 3 (counted). That is about 260 to 120 ms at an assumed 40 ms per round trip (estimated).
- [ ] These tests pass unchanged: CrmLiveTests, CustomersPageTests (paging; one gathered read per signal), CrmPipelinesPageTests, TasksPageTests.
- [ ] New tests, each of which fails without the change: the reads start before any is answered; the first page is visible while the second waits; an answer to an older filter never lands.
- [ ] No test asserts milliseconds. Few and short tests: no case that another test already proves, no test of a constant or of its own set-up
- [ ] No migration, no change of a packet, a permission, a retention period or an owner decision. If one is needed, open a `blocked` issue
- [ ] Every command below exits `0`

## Verification

Build `wasm/Nx.Web`; build and test `tests/wasm/Nx.Web.Tests`, and `tests/architecture/Nx.Architecture.Tests`. A script that fills a database for the measurement stays outside the repository; its SQL goes into the PR. PostgreSQL 18 is what the servers run; say which version you measured on.

## Out of scope

- Other findings you meet on the way: name them in the PR in one line each.
