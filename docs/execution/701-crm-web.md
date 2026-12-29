# 701 — The CRM on the web

- **Type:** feature (owner, 2026-12-29: "add a CRM tab, move the CRM management there … and do it on the web as well")
- **Scope:** the portal gets a CRM area: customers in care on a board and in a list, their record, tasks and figures. No message, no chat, no server or wire change.
- **Depends on:** 686, 678, 680, merged. Prompt 700 does the same for the app at the same time; the names and rules are the same, the code is not shared.
- **Declared paths:** `wasm/`, `tests/wasm/Nx.Web.Tests/`, `AGENTS.md` (D12 only), `.agents/skills/admin-portal/SKILL.md`, `docs/deploy/admin-portal.md`, `docs/pdp-compliance.md`

## Findings

- D12 keeps every contact and every single deal off the portal. The owner has now asked for the CRM on the web, so D12 changes with this prompt, by this much and no more: customers in care, their deals and tasks. Conversations and their content stay off the web.
- `ISocketSession` has `Deals`, `FollowUps`, `Customers`, `Inbox`, `Tags`, `Members`, `CareReports`. `AdminSession` exposes some of them. The server checks every permission and who sees which customer; the portal shows what it is given.
- `DealStages.razor`, `Statistics.razor` and `Tags.razor` are the CRM parts the portal already has. `AdminPermissions.AccessNodes` decides who may enter: a member who only reads conversations cannot today.

## Decided

1. **D12, new words** (owner amendment of 2026-12-29): the list of what the portal is for gains "and the CRM: customers in care with their deals and tasks"; "never shows a message, a contact or a conversation's content" becomes "never shows a message or a conversation's content, and shows a contact only in the CRM". Same change in the skill. Everything else of D12 stays: no chat, no HTTP endpoint, nothing of a customer stored in the browser.
2. **Navigation:** a group `CRM` with `Khách hàng`, `Việc cần làm`, `Số liệu` (the figures of today) and `Các bước` (the steps of today). The pages keep their addresses; only their place in the menu changes. Tags stay where they are.
3. **Who enters:** `omnichannel.conversation.read` opens the portal and shows the CRM; what else a member sees depends on their other rights as today. Without `omnichannel.conversation.handle` everything is read-only: no control that the server would refuse.
4. **`Khách hàng`:** a board with one column per step and a list, one switch, the choice kept while the page is open. Filters: Tất cả, Quá hẹn, Hôm nay, Chưa hẹn, a step, only mine; they are part of the address so that Back and reload keep them, a customer's name never is. A card has name, channel, next task, person in charge: no amount. The head of a column has the number; the sum of a step shows only in the filter menu. Dragging moves a card, a menu and the keyboard do the same, a refusal puts it back with a word. At 360 px one step at a time.
5. **The record** at `customers/{contactId}`: name, phone, channel, person in charge, tags, step, need and amount, won or lost with the reason, tasks (new, done, move, cancel), history. The same rules as the app: `DealRules`, the reasons, the limits, what a stale version answers. No message preview, no "last message" text, no picture that would need a chat right. The phone number shows only on the record, never in a list, and with a reveal: `09•• ••• 123` until it is asked for.
6. **`Việc cần làm`:** the member's own tasks by day: overdue, today, later. Done and move on the row. Built from `ListCustomers`, no new request.
7. **Live:** `DealChanged`, `FollowUpChanged` and `DealStagesChanged` update what is shown; after a reconnect the page reads again. An answer of an older wish never lands.
8. **Privacy:** nothing of a customer goes to `localStorage`, `sessionStorage`, IndexedDB, the service-worker cache, a page title, an address or the console. Leaving the area, locking, signing out and losing the right drop it from memory. A test guards each of the stores.
9. No inline style or script. The portal keeps its own look, light and dark. Every text in both resx files, short, without parentheses.
10. Not on the web now: writing to a customer, merging, export from the record (the data-requests page has it), bulk actions, import of contact lists.

## Definition of done

- Tests in `Nx.Web.Tests` for every rule above, with the permission cases (read only, handle, assign, none) and a second organization's pushes.
- `node wasm/Nx.Web/e2e/smoke.mjs` prints `SMOKE PASSED`, with new steps: open the board, move a card by the menu and by dragging, add and finish a task, reload, sign in as a reader, no customer data in any browser store.
- Pictures in one PR comment, light and dark, 1440 and 360 px: board, list, record, tasks.
- `PermissionCatalog` texts that say what `conversation.read` opens are true.

## Verification

`Nx.Web.Tests`, `Nx.Architecture.Tests`, build of `wasm/Nx.Web`, the smoke script.
