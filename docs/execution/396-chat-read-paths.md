# 396 — Fewer reads on the internal chat paths

> **Type:** perf
> **Scope:** server, database
> **Depends on:** none (398 changes constructors of chat services; merge `master` before the final push)
> **Declared paths:**
> - `server/Nx.Infrastructure/Persistence/Chat/**`, `server/Nx.Infrastructure/Migrations/Scripts/0031_chat_read_indexes.sql`
> - `server/Nx.Abstractions/{Chat,Persistence/Chat}/**`, `server/Nx.Application/Chat/**`
> - `tests/server/**`: only chat tests, doubles, the schema snapshot and the SQL guard and smoke lists

## Findings

- Verified: `RoomMessageAppender` reads the full record of every room member while it holds the room lock, only to build the fan-out plan.
- Verified: `SyncRooms` scans all unread messages of each room until it finds 100 with `mention_all`, normally all of them, and reads the pinned message twice.
- Verified: `DeletePendingNotificationsForMessage` filters by room and seq; no index supports it.
- Hypothesis: `CallerRoomAccessGuard` reads the member and then the room in two transactions, on every typing packet, sync, history page and read mark.
- Hypothesis: `ConnectionRoomBinder` reads the member again that the resume snapshot already holds.

## Tasks

1. The appender reads only the columns the plan needs. The lock must not cover more statements than today.
2. Partial indexes, starting with `organization_id`, for `mention_all` messages and for pending notifications of a message. One read for the pinned message.
3. One batched read for "active member, room, membership" in the guard. Check the plan's other double reads on the same path and remove them.
4. Typing must not open more than one transaction per packet.

## Constraints

- Authorization answers, error codes and order of checks stay the same. The locked recheck of the appender stays: it is deliberate.
- `organization_id` in every query (D9). No cache of permissions or membership without invalidation.

## Definition of done

- [ ] Tests that count store calls or statements show the lower number for send, typing, sync and history.
- [ ] An integration test shows with `EXPLAIN` that both indexes are used on a filled table. If Docker is missing here, CI runs it and the PR says so.
- [ ] The PR lists round trips and transactions before and after for each path.
- [ ] Every `Verification` command exits `0` with `0 Warning(s), 0 Error(s)`.

## Verification

```pwsh
dotnet build server/Nx.Host/Nx.Host.csproj -c Release
dotnet test tests/server/Nx.Application.Tests/Nx.Application.Tests.csproj -c Release --verbosity minimal
dotnet test tests/server/Nx.Host.Tests/Nx.Host.Tests.csproj -c Release --verbosity minimal
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
```

## Out of scope

- Paging of the room list, the push trigger (394) and the customer inbox (397).
