# 705 — The table of all customers in the app

- **Type:** feature (owner, 2026-12-29: "Làm bảng khách hàng")
- **Scope:** a third view in the CRM section of the app: every customer, with search, filters, order, adding a customer, and birthday, email and gender in the record.
- **Depends on:** 703, merged. 698 (inbox filter bar) runs at the same time and touches `ConversationListView`, `WorkspaceViewModel` and both resx files: merge master once it is in, before the review.
- **Declared paths:** `ui/`, `socket/Nx.Socket.Sessions/`, `app/Nx.Shell/`, `tests/app/`, `tests/socket/`, `tests/architecture/Nx.Architecture.Tests/DeadMemberAllowList.cs`

## Findings

- `CustomerSectionView` has `Bảng` and `Danh sách`; both show only customers in care.
- `CustomerListViewModel` is 1,700 lines. The new view gets its own view model; do not grow this one. Move out what both need.

## Decided

1. **The switch gets `Tất cả khách`.** The chosen view is kept like the two today.
2. **Desktop:** a table with customer, masked phone, step, tags, person in charge, times bought, last purchase, last message. When it is narrow, columns go in this order: last purchase, tags, times bought, person. A head orders by it. **Phone:** two lines a row: name and last message time; step and person. Order is in the filter panel. Virtualized; 1,000 rows scroll smoothly.
3. **Search and one filter button**, the panel and parts of 698 where they fit. The number of customers found, `1.000+` when there are more. No amount anywhere.
4. **A row opens the record** beside the table, on the phone over it, as today. The record gains the three details with one `Sửa`. A customer without a conversation has a record: name, phone, details, care; no channel card, no `Nhắn tin`.
5. **`Thêm khách`** as in 704, 5.
6. An answer to an older question never lands; a changed customer updates in place; a reconnect reads again; signing out and the lock empty it. Nothing of the book is stored on the device.
7. The app keeps its blue look. Touch targets 44. Vietnamese input works in the search. Short texts without parentheses, both resx files. Every control has a name for the screen reader, and none holds a phone number.

## Definition of done

- Headless tests for each rule on desktop and phone, by touch, mouse and keyboard; each fails when its rule is taken out.
- The Showcase has the view with about thirty made-up customers.
- Pictures in one PR comment, light and dark, 1280 and 390: table, filter panel, add, record of a customer without a conversation.

## Verification

`Nx.UI.Tests` by folder, `Nx.Socket.Tests`, `Nx.Architecture.Tests`, build of `app/Nx.Desktop`.
