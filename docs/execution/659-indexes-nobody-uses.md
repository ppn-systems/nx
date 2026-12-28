# 659 — Indexes nobody uses, and media news only for media

- **Type:** perf (server, migration)
- **Scope:** migration 0054
- **Depends on:** nothing. Migration number 0054 is yours. Prompt 658 changes the rest of the Messenger connector at the same time.
- **Declared paths:** `server/Nx.Infrastructure/Migrations/`, `satellites/Nx.Connector.Messenger/Runtime/`, `satellites/Nx.Connector.Messenger/Inbound/`, `tests/server/Nx.Application.Tests/`, `tests/server/Nx.Host.Tests/`, `tests/satellites/Nx.Connector.Messenger.Tests/`

## Findings

- `ix_omni_contact_name_trgm` and `ix_omni_contact_display_name_trgm` are the same index. `ix_member_role_lookup` is the start of its table's primary key.
- `ix_omni_conversation_recent` and `ix_omni_conversation_keyset` are written for every customer message; the only order by last message is served by `ix_omni_conversation_inbox`.
- `ix_message_expires`: no statement was found that needs it, which is less certain.
- The Messenger connector listens to `nx_omni_inbound`, so each customer message on any platform, text too, makes it open two transactions per Page of the organization. It needs only events with a file to fetch.

## Decided

1. Drop an index only when the plans of the statements on its table show that nothing gets slower without it.
2. The trigger tells media separately, with the account, and Messenger listens to that. The Host keeps its channel. The regular sweep stays as the net below.

## Definition of done

- In the PR for each dropped index: the statements that touch its columns and their plans with and without it, on data large enough for the planner to choose an index (at least 200 000 messages, 20 000 conversations, 20 000 contacts, several organizations).
- Any index whose need cannot be ruled out stays, with the reason.
- Tests: a text message and a message of another platform cause no work in the Messenger connector; a picture does; a missed notice is made up by the sweep; the old connector against the new schema and the new one against the old still fetch media.
- The pinned lists of migrations and the schema snapshot are updated.

## Constraints

- No table is rewritten and no lock is held long: the migration runs while the server starts.
- No data is deleted or changed. Foreign keys keep an index where deletes need one.

## Verification

`Nx.Application.Tests`, `Nx.Host.Tests`, `Nx.Connector.Messenger.Tests` with a PostgreSQL of your own, `Nx.Architecture.Tests`.

## Out of scope

New indexes, search, other statements.
