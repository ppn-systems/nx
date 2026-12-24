# 542 — Do not download the media of a message that is already stored

> **Type:** perf
> **Scope:** omnichannel
> **Depends on:** —
> **Declared paths:**
> - `docs/execution/542-no-download-for-replayed-message.md`
> - `satellites/Nx.Connector.Zalo/Inbound/**`
> - `server/Nx.Abstractions/Persistence/Omnichannel/IInboundEventStore.cs`
> - `server/Nx.Infrastructure/Persistence/Omnichannel/InboundEventSql.cs`, `server/Nx.Infrastructure/Persistence/Omnichannel/PostgresInboundEventStore.cs`
> - `tests/server/Nx.Server.TestDoubles/**`, `tests/server/Nx.Application.Tests/**`, `tests/server/Nx.Host.Tests/**`
> - `tests/satellites/**`

## Findings

1. The Zalo listener replays messages after a reconnect. `ZaloInboundMapper.HandleAsync` downloads every attachment and stores a copy before `TryEnqueueInboundEventAsync` finds that the provider key exists. Each reconnect so downloads the same photos and videos again, through the account's own connection or proxy, and leaves copies nobody uses. Since prompt 537 those are deleted after a day, but until then they count towards the organization's storage.
2. The same path asks for the group's metadata before the duplicate is found.
3. The key is unique per organization and account, so asking first is one index lookup. The insert stays the only thing that decides: between the question and the insert another copy may arrive.

## Tasks

1. A read on `IInboundEventStore` that says whether a provider key of an account is already there, scoped like every other query of that store.
2. `HandleAsync` asks it only when there is media to download, right after classification, and returns `Duplicate` when the key exists: no download, no stored object, no group lookup. A message without media keeps its single statement.
3. A failed question must not lose a message (changed after the review of PR #710). When it fails for a reason other than cancellation, with a kind of failure the media insert tolerates, treat the message as not stored and go on: the insert decides. Log ids and the error description only. A cancellation still propagates.
4. The comment about the orphan object says what is still true: only two copies arriving at once can leave one.

## Definition of done

- A test that a replayed message with attachments makes no download and no upload and is reported as a duplicate; a test that a new one is stored as before; a test that a text message does not ask.
- A test for the race: the question says "new", the insert says "exists", and the outcome is `Duplicate`.
- A PostgreSQL integration test: found; not found; the same key of another account and of another organization is not found; a processed event whose payload was redacted is still found. Assert that the plan uses the unique index.

## Constraints

- Skills: `omnichannel`, `postgres-and-tenancy`, `csharp-conventions`, `testing`.
- No migration. The retention sweep of prompt 537 stays as it is.

## Verification

Build and test the projects of the declared paths and `tests/architecture/Nx.Architecture.Tests`.

## Out of scope

- The echo of a file that was sent from Nx, and Messenger, whose webhook stores the event before any download.
