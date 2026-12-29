# 686 — The list of customers in care (server, wire, socket client)

- **Type:** feature, third part of sales care (owner decision D14, amended 2026-12-29; skill `omnichannel`, section "Sales care")
- **Scope:** one paged read of the customers in care with filters, and one read of the totals beside it. No screen: the screen is a later prompt.
- **Depends on:** 678 (deals) and 679 (follow-ups), both on master.
- **Declared paths:** `contracts/Nx.Contracts.Omnichannel/`, `server/Nx.{Domain,Abstractions,Application,Handlers,Host,Infrastructure}/`, `socket/Nx.Socket/` and their tests and test doubles under `tests/{contracts,server,socket}/`, the goldens, `tests/architecture/Nx.Architecture.Tests/DeadMemberAllowList.cs` for the new client members, `.agents/skills/omnichannel/SKILL.md` ("Sales care", at most two lines). Migration `0057_…` only if a measured plan needs an index.

## Findings

- `omni_deal` holds at most one open row per contact (`ux_omni_deal_open`), `omni_follow_up` at most one open row (`ux_omni_follow_up_open`). `ix_omni_deal_stage_open` leads by step. `ix_omni_follow_up_due` covers only rows that have not fired, so an overdue one is not in it.
- Who sees a contact is decided in `ConversationAccess.CanSeeContactAsync`: a member with `omnichannel.conversation.assign` sees every contact, anybody else needs one visible conversation of the contact. The rule for conversations is SQL already (`ListVisibleConversationIdsAsync`); reading contacts one by one through it would be a query per row.
- A due event reaches only a member who is connected. A member who was offline at that time learns of it from this list, or from the push.
- The organization has no time zone: `omni_routing_settings` had one for working hours, which 677 removed.

## Decided

1. **In care** means: the contact has an open deal, an open follow-up, or both. Nobody else is in the list; it is not an address book. A merged-away or erased contact is never in it.
2. **Filters**, one value of an enum (`CustomerListFilter : byte`): `All`, `Overdue` (open follow-up due before now), `Today` (due from now to the end of the caller's day), `WithoutFollowUp` (open deal, no open follow-up). Together with: an optional step, and `mine` (the follow-up is for the caller, or a conversation of the contact is assigned to the caller) or everybody the caller may see.
3. The client sends the end of its day as an instant; the server refuses one that is not within the next 26 hours. "Now" is the server's clock.
4. **Order:** customers with a follow-up first, by due time; then those without one, by the time the deal last changed, oldest first. The contact id breaks ties. Paging is by key (due or changed time, plus id), never by offset; at most 50 a page. A row that moves between two pages may be missed or come twice; the client removes duplicates by contact id.
5. **A row** carries: contact id, the display name as the inbox shows it, the conversation to open (the follow-up's conversation when the caller sees it, else the most recently active direct one they see), its channel kind and assigned member, the last message time, the open deal (as `DealWire`) and the open follow-up (as `FollowUpWire`), each optional. No phone number, not even masked.
6. **Totals** are a packet of their own: the number for each filter, and for each step the number of open deals and the sum of their amounts, with the same visibility and the same `mine`. It is asked for once when the screen opens and after changes, not with each page.
7. **Permission:** `omnichannel.conversation.read` for both. Visibility is part of the statement: a page is full when enough visible customers exist, and a count never tells of a customer the caller may not see.
8. **Opcodes** from 0x40D0. No event: `DealChangedEvent`, `DealStagesChangedEvent` and `FollowUpChangedEvent` already tell a client what to read again.
9. **Cost:** one statement a page, one for the totals. Show `EXPLAIN (ANALYZE, BUFFERS)` in the PR with 20 000 contacts, 5 000 of them in care, for an assigner and for an agent who sees 300, for each filter. Add an index only when a plan needs it and name its cost for writes.

## Definition of done

- On PostgreSQL: two organizations; an agent who sees only assigned conversations; a contact with several conversations of which the agent sees one; each filter at its two borders in time; step filter; `mine`; paging through equal due times and through the change from "with" to "without follow-up"; merged and erased contacts absent; totals equal to what paging finds, for every filter and both callers.
- The visibility rule is one piece of SQL shared with the inbox, not a second copy; if sharing needs a move, move it.
- Service tests for the gate, the refused day and the page limit; handler, wire, bounds and parity as in the skills `wire-and-handlers` and `postgres-and-tenancy`; socket client with tests.
- Neither names nor notes in a log.

## Verification

Contracts, Socket, Application, Host and Architecture tests; integration tests on a local PostgreSQL if Docker is missing, and say so.
