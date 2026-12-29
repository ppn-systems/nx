# 697 — Finding the right conversations in the inbox (server, wire, socket client)

- **Type:** feature, part of "the CRM has to hold up against Pancake" (owner, 2026-12-29)
- **Scope:** one paged read of conversations with combined filters, and its counts. No screen: the app's filter bar is a later prompt.
- **Depends on:** 686 (customers in care: the same kind of paged read; follow its shape), merged
- **Declared paths:** `contracts/Nx.Contracts.Omnichannel/`, `server/Nx.{Abstractions,Application,Domain,Handlers,Host,Infrastructure}/` (omnichannel conversations only), `socket/Nx.Socket/`, `tests/server/`, `tests/contracts/`, `tests/socket/`, `tests/architecture/Nx.Architecture.Tests/DeadMemberAllowList.cs`, `docs/pdp-compliance.md`

## Findings

- The app reads the newest conversations with `SyncConversations` (a limit, no filter, no next page) and filters them on the device: all, unread, tag. A conversation older than that page is found by search only.
- Pancake's inbox filters by unread, not answered, with or without a phone number, employee, tag and dates, and combines them.
- The data is there: `omni_conversation.waiting_since` against `last_outbound_at` (not answered), `omni_contact.phone`, `assignee_member_ids`, tags, the open deal's step, the open follow-up.
- `ListConversationsForMemberAsync` and `ConversationVisibilitySqlColumns` decide what a member may see.

## Decided

1. **One request** with these filters, all optional and joined by AND: not answered (the customer wrote last and nobody has replied; the rule the care report uses for waiting, not a second one); unread for the caller; phone yes / no (both about people: direct conversations only, never groups); assigned to one member / to nobody; up to 10 tags (any of them); channel accounts, up to 20; last message from / to (instants, sent by the device; from is included, to is not, so a day ends with the next local midnight, and from must be before to); step of the open deal. A merged contact counts by its survivor.
2. **Order:** newest message first; with "not answered" longest waiting first. Pages by key, at most 50 rows, no OFFSET. A row that moves between two pages is neither an error nor shown twice by the client contract: say in the XML documentation what the caller has to do.
3. **Rows** are `ConversationWire`, from the same columns as the other lists, so that the app can open and keep them as it does today.
4. **Counts** in a second request for the filter bar: not answered, unread, nobody assigned, with the same visibility and the account filter. One statement.
5. **Visibility** as in `ListConversationsForMemberAsync`: read permission; without the assign permission only what the visibility mode allows. Asking for another member's conversations gives such a caller only what they may see, never an error that tells more.
6. No phone number, name or text in a log. The phone filter answers yes or no; the number itself is not in the row.
7. **Speed:** `EXPLAIN` on 100,000 conversations of one organization for: no filter, not answered, one tag, nobody assigned, a date range deep in the past. Add an index only where the plan needs it, in a new migration (take 0059; 689 holds 0058). Put plans and times in the PR.
8. Opcodes 0x40E0 to 0x40E3. C2S bounds and rate limits like 686.
9. Old members the new socket client does not use yet go on `DeadMemberAllowList` with this prompt's number.

## Definition of done

- Integration tests: each filter alone, three combined, paging with equal timestamps, merged contact, two organizations, member without the assign permission in each visibility mode, counts equal to the list.
- Handler tests for bounds and permission, socket client mapping, golden files, schema snapshot if there is a migration.
- Each filter's SQL condition fails a test when it is taken out.

## Verification

Server tests (say which need Docker), `Nx.Contracts.Tests`, `Nx.Socket.Tests`, `Nx.Architecture.Tests`.
