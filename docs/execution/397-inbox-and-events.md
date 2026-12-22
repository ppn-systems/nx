# 397 — Faster customer inbox and events

> **Type:** perf
> **Scope:** server, database
> **Depends on:** none (387 adds the reply deadline to the same summary query; merge `master` before the final push and keep both)
> **Declared paths:**
> - `server/Nx.Infrastructure/Persistence/Omnichannel/{OmnichannelSql,InboxQuerySql,PostgresInboxQueryStore,PostgresConversationStore,OmnichannelDataReaderMapper}.cs` and the stores that use the changed statements
> - `server/Nx.Infrastructure/Migrations/Scripts/0032_inbox_list_index.sql`
> - `server/Nx.{Abstractions,Application}/Omnichannel/**`: only summary, audience and inbound fan-out code
> - `server/Nx.Handlers/{Realtime,Internal}/Omnichannel*`, `server/Nx.Host/Omnichannel/**`
> - `tests/server/**`: only tests, doubles, the schema snapshot and the SQL guard and smoke lists of the above

## Findings

- Verified: the summary query counts unread messages. An event asks with an empty member, so it counts every customer message of the conversation, and `ToGroupEventWire` then sets the number to 0.
- Verified: the list orders by `last_message_at DESC NULLS LAST, id`; the index `ix_omni_conversation_keyset` has `last_message_at DESC, id DESC`, so it cannot serve the order.
- Verified: a listener awaits each notification, so the delivery relay handles all organizations one after the other.
- Hypothesis: one customer message resolves its audience twice, and one contact change once per conversation.

## Tasks

1. Events use a projection without read state. The list caps the unread count, as `SyncRooms` does; keep what the client shows for a large count.
2. Choose the page of conversations with an index first and load tags, preview and counts only for that page. Order and visibility rules stay the same.
3. Resolve the audience once per change and pass it on.
4. The relay works per organization in parallel with an upper bound and keeps the order within one conversation. A fault in one organization does not stop another.

## Constraints

- Visibility and permission rules do not change; no event reaches a member who may not see the conversation.
- `organization_id` in every query (D9). Do not edit an existing migration.

## Definition of done

- [ ] Integration tests show with `EXPLAIN` that the list uses the new index on a filled table, and that order and visibility are unchanged. If Docker is missing here, CI runs them and the PR says so.
- [ ] Tests show one audience read per customer message, order within a conversation, and that a blocked organization does not delay another one.
- [ ] The PR lists round trips and transactions before and after for a customer message and an event.
- [ ] Every `Verification` command exits `0` with `0 Warning(s), 0 Error(s)`.

## Verification

```pwsh
dotnet build server/Nx.Host/Nx.Host.csproj -c Release
dotnet test tests/server/Nx.Application.Tests/Nx.Application.Tests.csproj -c Release --verbosity minimal
dotnet test tests/server/Nx.Host.Tests/Nx.Host.Tests.csproj -c Release --verbosity minimal
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
```

## Out of scope

- Splitting `OmnichannelSql`, routing sweeps and the apply transaction of an inbound message.
