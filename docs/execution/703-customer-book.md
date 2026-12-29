# 703 — The book of all customers (server, wire, socket client)

- **Type:** feature, chosen by the owner on 2026-12-29 after comparing with Pancake's customer table ("Làm bảng khách hàng"). Orders, products and stock stay out. D12 and D14 are amended in the commit of this prompt.
- **Scope:** a paged, sorted, filtered list of every customer; birthday, email and gender of a customer; adding a customer by hand. No screens (704 portal, 705 app) and no import or export of the list (706).
- **Depends on:** 686 (customers in care), 697 (inbox filters: the shape to follow), merged. 699 (same phone, PR 933) runs in parallel: use its rule for comparing numbers if it is merged first, else name the overlap in the PR.
- **Declared paths:** `contracts/Nx.Contracts.Omnichannel/`, `server/Nx.{Abstractions,Application,Domain,Handlers,Host,Infrastructure}/` (contacts, customers, data subjects), `socket/Nx.Socket/`, `tests/server/`, `tests/contracts/`, `tests/socket/`, `tests/architecture/Nx.Architecture.Tests/DeadMemberAllowList.cs`, `docs/pdp-compliance.md`

## Findings

- `ListCustomers` (`CustomerListSql.cs`) gives only contacts with an open deal or an open follow-up. Someone who wrote and has neither, or whose deal is closed, is in no list.
- `omni_contact` holds name, phone, avatar, merge and erasure. No birthday, email or gender, and no trace of who made the row, because so far only the connectors make rows.
- Who may see a contact follows from its conversations (`ConversationVisibilitySqlColumns`, `ConversationAccess.CanSeeContactAsync`). A contact without a conversation is seen by nobody without the assign permission.
- `omni_follow_up.conversation_id` is required, so a customer without a conversation cannot have a task; a deal needs only the contact. Check both and say in the PR what such a customer can and cannot have.
- `UpdateContact` and `ContactWire` are used by app versions already installed. Their layout stays.

## Decided

1. **`ListCustomerBook`** (0x40F2/0x40F3): every person who is a contact of the organization, not merged away, not erased. Groups are not people and are not in it.
   Filters, all optional, joined by AND: text (name without accents, or at least four digits of the phone); step of the open deal; up to 10 tags, any of them; in charge: one member or nobody; phone yes or no; channel accounts, up to 20; has bought yes or no; added from / to (`to` is left out, as in 697).
2. **Order:** last message (default, newest first), name, times bought, last purchase, date added; the last four in both directions. Pages by key, at most 50 rows, no OFFSET, ties broken by the contact. A row without a value comes last in both directions.
3. **A row:** contact, name, masked phone, channel kinds, step of the open deal, tags, members in charge, times bought and time of the last purchase (won deals), last message time, time added, the conversation to open if there is one the caller may see. **The phone is masked on the server** and shows only its last three digits; the full number comes only from `GetContact`, one customer at a time (D17). No amount of money in the row.
4. The first page also carries how many customers match, counted up to 10,000 and marked when there are more.
5. **Details** in their own packets, `GetCustomerDetails` and `SetCustomerDetails` (0x40F6 to 0x40F9): birthday (day and month, the year optional: people often give no year), email, gender (not given, female, male, other). Bounds and checks as for a member's own profile. A write names the version it was read at and is refused as stale otherwise, like a deal.
6. **`CreateCustomer`** (0x40F4/0x40F5): name required, phone and the details optional. A phone another visible customer has is refused with that customer's id, so that the member can open it; when the member may not see that customer the answer says only that the number is in use. Same phone twice at the same moment must not make two rows.
7. **Who sees what:** as today by conversations. A contact without any conversation is seen by those who hold the assign permission and by the member who added it (`created_by_member_id`). The same rule everywhere a contact is checked, in one place, also for `ListCustomers`.
8. **When a customer added by hand writes** on a channel, a new contact appears as today; the same-phone hint of 699 and a merge bring them together. Merging keeps the survivor's details and fills only what the survivor does not have.
9. **Permissions:** `omnichannel.conversation.read` to list and read, `omnichannel.conversation.handle` to add and change. The node decides; handlers take the lowest level (GUEST). Rate limits like 686 and 697, tighter for adding.
10. **Personal data (D17):** the new fields are erased with the contact, are in the export of one customer, and are named in `docs/pdp-compliance.md`. No name, phone, email, birthday or search text in any log or audit payload.
11. **Database:** migration 0059 (free; 699 takes none). `EXPLAIN` on 100,000 contacts with 300,000 conversations and 20,000 won deals for: no filter in each order, a text of two letters and of eight, one tag, nobody in charge, has bought. Every page below 100 ms on this data, or say what is in the way. Add an index only where a plan needs it.
12. Socket client: one `ICustomerBookClient` with typed records. Members no screen uses yet go on `DeadMemberAllowList` with this prompt's number.

## Definition of done

- Integration tests: every filter alone, three combined, every order in both directions with ties and missing values over three pages, two organizations, each visibility mode without the assign permission, a contact without a conversation seen by its maker and not by a colleague, groups and merged and erased contacts absent, two members adding the same phone at once, merge of details, erasure and export of the new fields.
- Handler tests for permission, bounds and stale writes; a test that no reply of the list holds a full phone number; golden files; schema snapshot.
- Each condition of the SQL and each rule above fails a test when it is taken out.
- Plans and times in the PR.

## Verification

Server tests (say which need Docker), `Nx.Contracts.Tests`, `Nx.Socket.Tests`, `Nx.Architecture.Tests`.
