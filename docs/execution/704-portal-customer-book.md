# 704 — The table of all customers on the portal

- **Type:** feature (owner, 2026-12-29: "Làm bảng khách hàng", after Pancake's customer table)
- **Scope:** a third view on the CRM page `customers`: every customer in a table, with search, filters, order, adding a customer, and birthday, email and gender in the record.
- **Depends on:** 703 (server, wire, `ICustomerBookClient`) and 701, merged. 705 does the same for the app at the same time; 707 gives customers without a conversation a deal and a task.
- **Declared paths:** `wasm/`, `tests/wasm/Nx.Web.Tests/`, `tests/architecture/Nx.Architecture.Tests/DeadMemberAllowList.cs`, `docs/pdp-compliance.md`

## Findings

- The page has two views, `Bảng` and `Danh sách`, and both show only customers with an open deal or task. A customer who only wrote is nowhere on the web.
- `CustomerListScreen` holds the page's state; `CrmQuery` keeps filters in the address; `CrmPage` handles permission, reconnect and forgetting.

## Decided

1. **The switch gets a third view, `Tất cả khách`.** The two others do not change. The view is in the address; so are step, tags, person, phone, channel, bought, dates and order. The search text is not: it can be a name or a number.
2. **Columns:** customer, phone (masked, as the server sends it), channel, step, tags, person in charge, times bought, last purchase, last message. No amount anywhere. Clicking a head orders by it and shows the direction, with `aria-sort`; only the five orders the server knows. At 360 px each row is a card with the filled-in fields only.
3. **Above the table:** one search box and one `Lọc` button with the number of filters set; the filters are in one panel with `Xóa lọc`. No row of selects. The number of customers found stands beside, `1.000+` when there are more.
4. **A row opens the record.** The record gains `Ngày sinh`, `Email`, `Giới tính` with one `Sửa` for the three; the year may stay empty. A stale write says so and shows the new values. A customer without a conversation has a record too: what cannot be done there is not shown.
5. **`Thêm khách`:** name, phone, and the three details behind `Thêm thông tin`. When the number is in use, the answer is a sentence with a link to that customer, or without a link when the member may not see them. Only with `omnichannel.conversation.handle`.
6. Paging by `Xem thêm`. An answer to an older question never lands. A changed customer updates its row in place; it does not jump.
7. The privacy rules of 701 hold for all new state: nothing in a browser store, an address, a title or the console; dropped on leaving, locking, sign-out and a lost right.
8. No inline style or script; the portal's own look, light and dark; short texts without parentheses in both resx files.

## Definition of done

- Tests in `Nx.Web.Tests` for each rule, with read-only and handling members; each fails when its rule is taken out.
- The smoke script opens the view, searches, filters, orders, adds a customer, meets a number in use, edits a birthday without a year, reloads, and checks the browser stores. It prints `SMOKE PASSED`.
- Pictures in one PR comment, light and dark, 1440 and 360: table, filter panel, add dialog, record. About twenty made-up customers, long names among them.

## Verification

`Nx.Web.Tests`, `Nx.Architecture.Tests`, build of `wasm/Nx.Web`, the smoke script.
