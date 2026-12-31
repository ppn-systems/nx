# 783 — The account page shows its rows in steps

> **Type:** perf
> **Scope:** portal accounts
> **Depends on:** none. 778, 779, 780, 781, 782, 784 run beside this one and share no file with it; 751, 762, 764, 765, 772, 774 and 777 are in flight
> **Declared paths:**
> - `wasm/Nx.Web/Pages/Members.razor`
> - `wasm/Nx.Web.ViewModels/Screens/MembersScreen.cs`
> - `wasm/Nx.Web/Resources/Strings*.resx`
> - `tests/wasm/Nx.Web.Tests/Members*.cs`
> - `tests/wasm/Nx.Web.Tests/PeoplePageWordsTests.cs`
> - a new test class beside the named ones, if a new test fits none of them

Read the `admin-portal`, `identity-and-privacy`, `csharp-conventions` and `testing` skills first.

Part of the refactoring and performance work the owner asked for on 2026-12-31. The numbers were measured on a throwaway PostgreSQL 16 with 100,000 conversations and 930,000 chat messages, or counted in the code; check them before you build on them.

## Findings (read at `d49a80e6`)

- **Where:** wasm/Nx.Web/Pages/Members.razor ~118-145 and ~495-529; wasm/Nx.Web/Components/ActionMenu.razor; wasm/Nx.Web/Components/PeopleList.razor (RowActions); wasm/Nx.Web/Pages/Customers.razor ~126-140; wasm/Nx.Web.ViewModels/Screens/MembersScreen.cs ~388 (Find)
- **What:** There is no Virtualize and no ShouldRender anywhere in wasm. Members.razor draws every visible account, each with portrait, select box, sign-in line, role names and an ActionMenu. ActionMenu always renders its content, up to seven buttons, although the popover is closed. The filter box re-renders the page on every oninput. Each customer card holds a menu of all pipeline steps, and drag start and drag end set a page field, which re-renders the whole board. PeopleList pages its rows but does a linear Accounts.Find per row.
- **Checked by a second reader:** Measure first with 300 and 1000 accounts. Then do the cheap steps: show the account table in steps of 50 to 100, keeping 'select all' on all filtered accounts, and debounce the filter by about 150 ms. Those remove most of the cost for the table without touching the menu. Only if the board is measured slow, keep the dragged id out of page state, and only then consider lazy menu content together with a change of menu.js that places the menu again after rendering, plus an always-render path without popover support. Drop the dictionary for Find. Estimate about +40 / -5 for the first two steps. Value medium for organizations with several hundred accounts, low below that. The section Change below decides where the two differ.

## Goal

the portal's account page stays quick with several hundred accounts.

## Change

show 100 rows and a "show more" button, and apply the filter 150 ms after the last key.

**Leave out.** building action menus only when opened. The menu script needs the content's size at that moment.

## Definition of done

- [ ] Measured before and after, in the PR: row components rendered per keystroke with 300 and 1,000 accounts, using the test project's `DomRenderer`, plus one browser timing. Stop and report if 300 accounts is already unnoticeable. After: at most 100 rows (counted).
- [ ] These tests pass unchanged: MembersScreenTests, MembersAdminScreenTests, StaffPageTests, AccountCheckPageTests and PortraitPageTests. A test that types a filter may have to advance the clock; name each one. `smoke.mjs` runs locally.
- [ ] New tests, each of which fails without the change: "select all" still means every filtered account; the hidden rest can be reached.
- [ ] No test asserts milliseconds. Few and short tests: no case that another test already proves, no test of a constant or of its own set-up
- [ ] No migration, no change of a packet, a permission, a retention period or an owner decision. If one is needed, open a `blocked` issue
- [ ] Every command below exits `0`

## Verification

Build `wasm/Nx.Web`; build and test `tests/wasm/Nx.Web.Tests`; the browser smoke test of the portal locally, and `tests/architecture/Nx.Architecture.Tests`. A script that fills a database for the measurement stays outside the repository; its SQL goes into the PR. PostgreSQL 18 is what the servers run; say which version you measured on.

## Out of scope

- Other findings you meet on the way: name them in the PR in one line each.
