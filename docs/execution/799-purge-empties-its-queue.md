# 799 — One purge pass empties the queue of files

> **Type:** perf
> **Scope:** `retention`
> **Depends on:** none. Parallel: 797 (storage).
> **Declared paths:** `server/Nx.Application/Retention/**`, `server/Nx.Host/Retention/**`, `server/Nx.Infrastructure/Persistence/**` only for `StorageSql.cs` and `RetentionSql.cs` with their stores, `tests/server/**`

## Context

An administrator will soon delete many pictures at once to free storage (797, 798). A pass deletes 100 files of an organization and runs every 60 minutes, so 1,000 pictures need ten hours.

## Findings

Read at `d07f8a00`.

- `RetentionPurgeService.ObjectsPerPass = 100` (:63); deletions run one by one (:442-466), organizations one after another (:160).
- One deletion may wait 10 s (`SidecarStoredObjectInspector.cs:24,89`): with a store that does not answer, 100 files cost 1,000 s, and every further organization waits.
- Once a file is waiting for deletion only the hold of the organization is looked at, not the one of the room (`StorageSql.cs:140-154`).

## Decided

1. Batches of 100 until nothing is due, at most 20 batches for each organization and pass, a few deletions side by side (4).
2. After 5 failures in a row an organization's files wait for the next pass; each organization has a limit of time for its files, so that the next one gets its turn. An unreachable store ends the files of the pass for all.
3. A file is not deleted while a legal hold of its room or organization stands. Whether the file is also used elsewhere is looked at as today.

## Constraints

- What is deleted, and when it becomes due, does not change. No new setting. Counts and ids only in logs.
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue, not an ad-hoc change.

## Definition of done

- [ ] Tests: 250 due files go in one pass; a silent store is asked at most a handful of times and the pass ends in time; one organization's queue does not keep the next waiting; a room's hold set after the file was queued keeps it; a shared file stays. Each fails when its rule is reverted.

## Verification

Build and test `tests/server/Nx.Application.Tests` and `tests/server/Nx.Host.Tests`, then:

```bash
dotnet build tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --no-build --verbosity minimal
```

## Out of scope

- The interval of the pass, the list and the deletion of pictures.
