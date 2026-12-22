# 366 — Move the message fan-out rules to the domain and split the append

> **Type:** refactor
> **Scope:** `server/chat-persistence`
> **Depends on:** none
> **Declared paths:**
> - `server/Nx.Domain/Chat/MessageFanOutPlan.cs`
> - `server/Nx.Infrastructure/Persistence/Chat/PostgresRoomTimelineStore.cs`
> - `server/Nx.Infrastructure/Persistence/Chat/RoomMessageAppender.cs`
> - `tests/server/Nx.Application.Tests/MessageFanOutPlanTests.cs`
> - `tests/architecture/Nx.Architecture.Tests/ChatReadPathStructureTests.cs`
> - `tests/architecture/Nx.Architecture.Tests/MessagePageHydrationStructureTests.cs`

## Context

`PostgresRoomTimelineStore.AppendMessageAsync` is about 250 lines: transaction, authorization outcome, mention filtering, notification decisions, two batches and result mapping. Who gets mentioned or notified is a domain rule, but today it can only be tested through PostgreSQL. This is also the hottest write path, so its round trips must not change.

## Findings

- Verified: between the locked read and the write batch, the method filters `MentionIds` (drops the sender, non-members and duplicates, keeps order) and builds the outbox rows (skips the sender and members muted past `NowUtc`, and asks `NotificationPolicy.EvaluateReason`).
- Verified: the write batch holds `AllocateSeqAndInsertMessage`, plus `FanOutMessage` only when there are mentions or outbox rows.
- Verified: a unique violation on `ux_message_idem` opens a second session and returns the existing message as `Duplicate`; otherwise it rethrows.
- Verified: `ChatSendPathCharacterizationTests`, `ChatSendPathIntegrationTests` and `ChatSendRoundTripIntegrationTests` pin rows and round trips.
- Verified: `memberMap` is a dictionary used only for `ContainsKey`.
- Suspected: `Nx.Domain` already references every type the plan needs (`RoomMemberRecord`, `NotificationPolicy`, `NotificationReason`). If `NotificationPolicy` is in another project, put the plan beside it and record a blocker only if that leaves the declared paths.

## Tasks

1. `MessageFanOutPlan` in `Nx.Domain.Chat`: a pure type built from the members, sender, requested mentions, mention-all flag, reply target sender, room kind and time. It exposes the applied mentions in order and the recipients with their reason. No identifier generation and no SQL types inside.
2. `RoomMessageAppender` (internal, Infrastructure): the locked read, its snapshot type, the checks that map to a `ChatStoreAppendStatus`, and the write batch, each as its own private method. It works inside a session the store opened.
3. `PostgresRoomTimelineStore.AppendMessageAsync` keeps opening the session, the idempotency lookup, the commit and the unique-violation retry.
4. Performance: use one set for membership instead of the dictionary, and skip building it when nobody is mentioned. Fill the outbox arrays without intermediate copies where that stays readable.
5. `MessageFanOutPlanTests`: sender never notified; muted member skipped and an expired mute not; duplicate, foreign and self mentions dropped; order kept; mention-all; reply target; empty room.
6. In the two declared architecture files delete tests that only pin the text of `PostgresRoomTimelineStore.cs` when a round-trip or integration test covers the outcome; otherwise keep them. List each decision in the PR.

## Constraints

- `chat-domain`, `csharp-aot`, `testing`, `do-not-do`.
- The number, order and text of SQL statements, the locking, the exceptions for a sequence mismatch and every returned status stay the same. `organization_id` stays the first parameter of every statement.
- Plausible wrong fixes: one round trip per recipient; moving the role read before the lock; computing the plan before the locked read.
- Do not touch `ChatSql*.cs` or the other methods of the store.
- Before opening the PR, fetch `origin/master`; if it moved, merge it into the branch (no rebase) and verify again.
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue, not an ad-hoc change.

## Definition of done

- [ ] `PostgresRoomTimelineStore.cs` no longer mentions `NotificationPolicy`.
- [ ] The three send-path test classes named in Findings pass unchanged.
- [ ] `MessageFanOutPlanTests` covers each case of task 5.
- [ ] Every `Verification` command exits `0` with `0 Warning(s), 0 Error(s)`.

## Verification

```pwsh
dotnet build server/Nx.Host/Nx.Host.csproj -c Release
dotnet test tests/server/Nx.Application.Tests/Nx.Application.Tests.csproj -c Release --verbosity minimal
dotnet test tests/server/Nx.Host.Tests/Nx.Host.Tests.csproj -c Release --verbosity minimal
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
```

Tests that need Docker may be unavailable locally; say so in the PR and let CI cover them.

## Out of scope

- Read cursors, room sync, history paging, schema and packets.
