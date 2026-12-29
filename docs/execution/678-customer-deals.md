# 678 — A customer has a deal with steps, a value and an outcome (server, wire, socket client)

- **Type:** feature, first part of sales care (owner decision D14, amended 2026-12-29; skill `omnichannel`, section "Sales care")
- **Scope:** steps of an organization, the deal of a customer, their packets and the socket client. No screen.
- **Depends on:** nothing. In parallel: 677 (routing; goldens, `OmnichannelWireMapper`), 679 (follow-ups; goldens, composition, migration 0056).
- **Declared paths:** `contracts/Nx.Contracts.Omnichannel/Deals/` (new), `OmnichannelOpCode.cs`, `Conversations/ConversationWire.cs`, the wire golden files; `server/Nx.Domain/Omnichannel/Deals/` (new), `ConversationSummary.cs`; `server/Nx.Abstractions/Omnichannel/`, `server/Nx.Abstractions/Persistence/{Omnichannel,DataSubjects}/`; `server/Nx.Application/Omnichannel/`; `server/Nx.Handlers/{Omnichannel,Internal}/`; `server/Nx.Host/{Composition,Omnichannel}/`, `Startup.cs`, `server/Nx.Host/Internal/` (event publishing); `server/Nx.Infrastructure/Persistence/{Omnichannel,DataSubjects,Retention,Identity}/`, migration `0055_deals.sql`; `server/Nx.Domain/Identity/` (audit action); `socket/Nx.Socket/`; `wasm/Nx.Web.ViewModels` audit texts and both resx (the new audit action only); the tests and doubles of all of these. More files in the same folders of composition or tests that must follow a changed signature are approved in advance; name them in the PR.

## Decided

1. **Names:** `DealStage` (a step), `Deal`, `DealOutcome : byte` (Open 0, Won 1, Lost 2), `DealLostReason : byte` (None 0, Price 1, NotNow 2, BoughtElsewhere 3, NoAnswer 4, Other 5). Folders and namespaces `…Omnichannel.Deals`.
2. **Steps** belong to the organization: id, name (1–40 characters), `color_argb`, `sort_order`, archived. One to eight active ones, names unique in folded form among the active ones, like tags. An organization without any row gets `Mới`, `Tư vấn`, `Báo giá`: inserted by the first read or write that needs them, safe when two run at once. Won and lost are outcomes, never steps.
3. Archiving a step that open deals stand on needs a step to move them to, in the same transaction; without one it is refused. The last active step cannot be archived.
4. **A deal** belongs to a contact: step, need (at most 200 characters), amount in whole đồng (`bigint`, null or 0 to 1 000 000 000 000), outcome, lost reason, who opened it (null = the system), the channel account it began on, opened/changed/closed times, who closed it, version. A partial unique index allows one open deal per contact. Each change of step is one row (deal, step, who, when) for later figures.
5. **Opening:** when a live message of a customer creates a **new direct conversation**, a deal is opened at the first step in the same transaction, unless the contact has an open one. A group, an imported older history and a replayed event never open one. Existing customers get none by migration; an agent opens one. After a deal is closed, a new message does not reopen or open anything: the agent does. A failure to open a deal must not lose the message; respect the lock order of the skill (conversation, then contact, then deals).
6. **Closing:** won needs an amount (0 is allowed), lost needs a reason. A closed deal can be reopened by the same permission while the contact has no open one. Every write carries the version it was based on; a stale one is refused with a typed conflict and the current deal.
7. **Merge of contacts:** all deals move to the survivor. If both sides have an open deal, the survivor's stays open; the other's need is kept in it when the survivor's is empty, and the other is closed as lost with a reason `Merged = 6`, which no client may send and which figures leave out. Same transaction as the merge.
8. **Permission and visibility:** read = `omnichannel.conversation.read`, write = `omnichannel.conversation.handle`, and in both cases the caller must be able to see the contact by the same rule as `GetContact`. Steps are listed with the read node and changed with `omnichannel.conversation.assign`, like tags. Handler attribute and service both check.
9. **Packets**, one per verb: list steps, upsert step, archive step, reorder steps; get the deals of a contact (the open one and at most 20 closed, newest first), open, update need and amount, move to a step, close, reopen. Opcodes from 0x40A0; events `DealChangedEvent` and `DealStagesChangedEvent` from 0x4810. (679 uses 0x40B0 and 0x4818 upwards.) `DealChangedEvent` goes to the audience of `ContactChangedEvent`, after the commit.
10. `ConversationWire` gets the step of the contact's open deal (`Guid.Empty` = none), so a list can show it. Do it in the summary query without a query per row, and show the plan in the PR.
11. **Personal data:** need and amounts are in the contact export; erasure blanks the need and keeps step, amount, outcome and times without a person. No log, push or audit payload carries need, amount or a customer's name. Changing the steps is audited like tags (new audit action, next free number); a deal's changes are not, the step rows are their record.
12. No migration of 677's columns here.

## Definition of done

- Two-organization isolation for both tables and every statement; the visibility rule tested with an agent who sees only assigned conversations.
- Races tested against PostgreSQL: two inbound messages of one contact, two agents opening, merge against open, erasure against update.
- Merge, export and erasure tests with deals on both sides.
- The three golden files, parity tests, C2S bounds and store doubles follow the skills `wire-and-handlers` and `postgres-and-tenancy`.
- Socket client with tests; every new public member has a production caller or is named with a reason, "used by the app in a later prompt", where the guards allow it.

## Verification

Contracts, Socket, Application, Host, Web and Architecture tests; integration tests on a local PostgreSQL if Docker is missing, and say so.
