# 689 — Export the data of one customer

- **Type:** feature, server and app (personal data law, D17; promised with the sales-care work)
- **Scope:** a new kind of data-subject request that exports one customer contact, started from the customer's details in the app, collected on the portal's data-requests page as the other exports are. No erasure screen, no portal dialog.
- **Depends on:** 678, 679 (deals and follow-ups, merged)
- **Declared paths:** `contracts/Nx.Contracts.Identity/DataSubjects/`, `server/Nx.Domain/Identity/DataSubjectRequest.cs`, `server/Nx.Application/Identity/` (data-subject files), `server/Nx.Abstractions/Persistence/DataSubjects/`, `server/Nx.Infrastructure/Persistence/DataSubjects/`, `server/Nx.Infrastructure/Persistence/{SqlEnumValues,StorageUsageSql}.cs`, `server/Nx.Infrastructure/Migrations/Scripts/` (`0058`, only if a constraint on the kind needs it) with its pinned files, `server/Nx.Handlers/Identity/DataSubjectHandlers.cs`, `socket/Nx.Socket/Identity/`, `ui/Nx.UI.ViewModels/Workspace/Omnichannel/`, `ui/Nx.UI.ViewModels/Abstractions/`, `ui/Nx.UI.Components/Views/` (details and conversation menu), `ui/Nx.UI.Core/Resources/`, `socket/Nx.Socket.Sessions/` and `app/Nx.Shell/` (wiring of that client), `ui/Nx.UI.Showcase/`, `wasm/Nx.Web.ViewModels/Screens/{DataRequestsScreen,AuditText}.cs`, `wasm/Nx.Web/Resources/`, `docs/` pages that list the export kinds, `tests/`

## Findings

- `DataSubjectRequestKind` has `Export` (a member), `MemberErasure`, `ContactErasure`, `GroupSenderExport`, `GroupSenderErasure`. A customer contact can be erased by the server but **not exported**; the law gives the customer both.
- `DataSubjectService.CreateAsync` takes `targetContactId` already and checks it with `GetContactStateAsync`; `GroupSenderExportWriter` is the nearest pattern for a paged export, `DataSubjectJobRunner` runs and stores it, the file is handed over through the existing download path with its own expiry.
- What is stored about a contact: `omni_contact` (names, phone, notes and what else the table holds), its identities, its conversations, messages in both directions, attachments, internal notes, tags, merged contacts (`merged_into_id`), `omni_deal`, `omni_follow_up`. The erasure statements in `DataSubjectSql.Erasure.cs` name the same places.
- The portal never shows a contact (D12), so nobody can pick one there; the app shows the customer to the agent.

## Decided

1. New kind `ContactExport = 6`. Permission `compliance.export`, same as the member export; refused for an erased contact, allowed under a legal hold. A merged contact id leads to the contact it was merged into, and the export holds everything of the contacts merged into it.
2. **Content**, each as its own section with a stable name, times in UTC: the contact's fields and channel identities; conversations (channel, start, last message); direct messages of the customer and to the customer, text and time and direction, recalled ones marked, with the text the server still holds (as in the member export) and without what it no longer holds; attachments as metadata, as in the member export; tags; deals (step name, need, amount, outcome, lost reason, times); follow-ups (kind, note, due, done).
3. **Not in it:** names or ids of members (an agent is written as "agent"), internal notes about the customer that other members wrote **are** in it because they are about the customer, with the author left out; messages of a group conversation are not (the group-sender export covers a person in a group); no secret of a channel account.
4. Read in keyset pages with bounded memory, tenant-scoped, and shares its shape and limits with the existing exports. Audit: the existing action of an export request with the contact as target, ids only. No name, phone or text in a log.
5. **App:** one entry "Xuất dữ liệu khách" in the menu of the customer's details, shown only with `compliance.export` and only for a customer conversation. A short confirmation names what happens: the file is made in the background and is collected in the portal under data requests by those with the right. Refusals say why. A second tap while one runs sends nothing.
6. The portal's data-requests page shows the new kind with its own label and lets it be downloaded as the others; it shows no name of the contact.

## Definition of done

- PostgreSQL tests: two organizations, a contact with several conversations on two channels, merged contacts, a group conversation left out, recalled messages, deals and follow-ups, more rows than one page, an erased contact refused.
- A test that fails when a column of `omni_contact`, `omni_deal` or `omni_follow_up` is neither in the export nor on an explicit list of left-out columns, so that the next table change is noticed.
- Service, handler, client, view model and portal tests; two exports of the same contact at once.
- Pictures: the menu entry and the confirmation, light, desktop and phone, in one PR comment.
- `identity-and-privacy` skill: one sentence if a rule there changes.

## Verification

Contracts, Application (PostgreSQL), Host, Socket, Architecture, `Nx.UI.Tests` by filter, `Nx.Web.Tests`.
