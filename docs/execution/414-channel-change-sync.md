# 414 — Sync changes of cached channel messages

> **Type:** fix
> **Scope:** server, contracts, app
> **Depends on:** none. Prompt 396 (PR #529) adds migration `0031`: use the next number that is free in `master` and in every open pull request, and merge `master` before the final push
> **Declared paths:**
> - `server/Nx.Infrastructure/Migrations/Scripts/**`: one new script
> - `server/Nx.Infrastructure/Persistence/Omnichannel/**`, `server/Nx.Infrastructure/Persistence/DataSubjects/**`, `server/Nx.Infrastructure/Persistence/Retention/**`: only what assigns or reads the change cursor
> - `server/Nx.Abstractions/**/Omnichannel/**`, `server/Nx.Application/Omnichannel/**`, `server/Nx.Domain/Omnichannel/**`, `server/Nx.Handlers/{Omnichannel,Internal}/**`: only the message sync
> - `satellites/Nx.Satellites.Runtime/**`: only if an update of `omni_message` is there
> - `contracts/Nx.Contracts.Omnichannel/{Conversations,Messages}/**`, `contracts/Nx.Contracts.Common/**`: only the sync packets, `ChannelMessageWire` and `WireProtocol.Version` if the rules ask for it
> - `socket/Nx.Socket/Omnichannel/**`, `app/Nx.Shell/Services/{Omnichannel,Conversations,Session}/**`, `ui/Nx.UI.Storage/**`, `ui/Nx.UI.Core/{Abstractions,Models}/**`: only the cursor and the sync
> - `tests/**`: only tests, doubles, golden files, snapshots and migration lists of the above
> - `.agents/skills/{omnichannel,chat-rules}/**`: only a rule this changes

## Findings

- Verified (issue #545, and by reading `master`): `SyncConversation` returns only `seq > AfterSeq` (`OmnichannelSql.GetConversationMessages`), and the client starts at its highest cached `seq` (`OmnichannelRoomSessionService.LoadMessagesAsync`, `ConversationSyncCursor.Start`). A change to a message that is already cached arrives only as a push.
- Verified: a client that was offline during a recall keeps showing the recalled text. Delivery state and reactions stay old in the same way. So does a dropped notification (`OmnichannelEventRelay`, limit 16384 after PR #541).
- Verified: `omni_message` is also updated by the erasure and group-sender statements in `DataSubjectSql.*`, so an erased body can stay in the cache of a client.
- Verified: internal chat has this solved: `message.mod_seq`, assigned from the room's counter under the row lock, the sync returns state after a cursor, and the client stores the cursor per room (`GetHighestModSeqAsync`). The rules are in the `chat-rules` skill. Channel messages are stored on the client with `ModSeq` 0 today.

## Tasks

1. Give channel messages the same change cursor, and let the conversation sync return every message that is new or changed after it, in cursor order, as state and not as events. Replace `AfterSeq`; keep no second mode and no compatibility path.
2. Every statement that changes something a client shows (delivery state, recall, reactions, body, sender or mentions after an erasure) moves the cursor of that message. Prefer one place that cannot be forgotten over one edit per statement, and say why in the PR.
3. The client stores the cursor per conversation, moves it only over changes it really has, and applies a changed message to the cache and to an open timeline. A recall removes the text and the attachment reference from the local store too.
4. After a reconnect, the open conversation and the others catch up without a click in the case where a message changed but none arrived. If that needs a list-level hint, use the smallest one.

## Constraints

- The cursor of a conversation must become visible in commit order: a client that has read up to N must never miss a change below N that commits later. Test this with two concurrent transactions on PostgreSQL.
- Connectors update messages in batches: no deadlock between two batches, or between a batch and a send. Say in the PR which locks are taken in which order.
- Existing rows get a value in the migration that makes a client with an old cache read the tail once, not the whole history; the local store may drop its cached channel messages in its own migration.
- A page stays bounded, and the query uses an index: show the plan in the PR.
- Tenant isolation (D9) as in every query; no message text in logs.

## Definition of done

- [ ] Tests for: recall, delivery state, reaction and erasure while the client is offline, each shown after reconnect; paging over more than one page of changes; a concurrent commit; two organizations. Each fails without the change.
- [ ] A recalled message has no text left in the local store.
- [ ] Issue #545 is closed by the PR.
- [ ] Every `Verification` command exits `0` with `0 Warning(s), 0 Error(s)`.

## Verification

```pwsh
dotnet build server/Nx.Host/Nx.Host.csproj -c Release
dotnet build app/Nx.Desktop/Nx.Desktop.csproj -c Release
dotnet test tests/contracts/Nx.Contracts.Tests/Nx.Contracts.Tests.csproj -c Release --verbosity minimal
dotnet test tests/socket/Nx.Socket.Tests/Nx.Socket.Tests.csproj -c Release --verbosity minimal
dotnet test tests/server/Nx.Application.Tests/Nx.Application.Tests.csproj -c Release --verbosity minimal
dotnet test tests/server/Nx.Host.Tests/Nx.Host.Tests.csproj -c Release --verbosity minimal
dotnet test tests/app/Nx.UI.Tests/Nx.UI.Tests.csproj -c Release --verbosity minimal
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
```

## Out of scope

- Showing the refusal reason of a provider at a failed message, splitting `OmnichannelSql`, and messages that were deleted by retention.
