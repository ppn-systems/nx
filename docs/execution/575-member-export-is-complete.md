# 575 — The export of a member's data holds everything the member wrote in internal chat

> **Type:** fix (personal data, PDP)
> **Scope:** the member export: board items, friend requests, labels, reactions
> **Depends on:** 566 (PR 742) merged: it adds the polls section to the same builder, reader, double and test list.
> **Declared paths:**
> - `server/Nx.Application/Identity/DataSubjectExportBuilder.cs`
> - `server/Nx.Abstractions/Persistence/DataSubjects/`
> - `server/Nx.Infrastructure/Persistence/DataSubjects/`
> - `tests/server/`
> - `docs/pdp-compliance.md`
> - `docs/execution/575-member-export-is-complete.md`

## Findings (origin/master b7a881ab)

1. A member may ask for a copy of their data (Law 91/2025), and the export calls its sections complete. It leaves out notes and reminders the member made on a room's board (`room_board_item`), friend requests with the greeting they sent (`friend_request`), the names of their private conversation labels (`conversation_label`) and their reactions (`message_reaction`).
2. Notes made with the quick dialog also exist as a message; those made or edited in the board pane exist only on the board.
3. Erasure needs no change. The owner's rule of 2026-12-19 keeps what was written and removes the author's name, and board rows show the erased author without a name.

## Decided

- Four new sections in the present format: board items, friend requests, conversation labels, reactions. Each has its entry in the manifest with a count, also when it is empty.
- Friend requests list both directions, but the greeting only where the member is the sender. The other person appears by id only.
- Board items of a deleted room are included: the export says what is still stored.
- Internal notes and replies to customers are **not** added here, because they can hold data of customers and an administrator downloads the file; the owner has been asked. The manifest says in one sentence that they are not included.

## Tasks

1. The statements, row types, reader methods, the builder with its size check after each section, and the in-memory double. Every statement filters on `organization_id` in each table and on the member.
2. `author_id` is the creator: an edit by a moderator keeps it. Say this in the doc comment, because the exported text may contain someone else's edit.
3. `docs/pdp-compliance.md`: the new sections, a short section on the room board (what is stored, who sees it, kept until deleted in the room, what erasure and export do), and what the export leaves out and why.

## Definition of done

- PostgreSQL integration tests: own rows present, rows of another member of the same room absent, a board item of a deleted room present, a received greeting absent, a second organization sees nothing, the list of files in the archive updated.
- A builder test: counts in the manifest agree with the rows, and empty sections are written.
- After erasure a board item is still there without the author's name.
- Each test fails without the line it covers.

## Constraints

No migration, no wire change, no portal change, no new audit action. No text of the member in logs.

## Verification

Build and test `tests/server/Nx.Application.Tests` (say what needed Docker), then `tests/architecture/Nx.Architecture.Tests`.

## Out of scope

Omnichannel content, a retention time for the board, `message_hidden`, the leftovers in `omni_connector_command`.
