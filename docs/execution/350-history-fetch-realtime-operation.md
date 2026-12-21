# 350 — Report history-fetch push failures under their own realtime operation

> **Type:** refactor (server, small)
> **Scope:** one enum member, one call site, one test. No wire, schema or client change.
> **Depends on:** 347 (merged)
> **Declared paths:**
> - `server/Nx.Handlers/Realtime/RealtimeFailureLog.cs`
> - `server/Nx.Handlers/Realtime/OmnichannelRealtimeNotifier.cs`
> - `tests/server/Nx.Host.Tests/Realtime/RealtimeFailureLoggingTests.cs`

## Context

Prompt 347 added `OmnichannelRealtimeNotifier.PublishConversationHistoryFetchFinishedAsync` (`server/Nx.Handlers/Realtime/OmnichannelRealtimeNotifier.cs`, around line 255-285). Its catch block reports a failed send as `RealtimeOperation.ConversationChanged`, because `RealtimeOperation` (`server/Nx.Handlers/Realtime/RealtimeFailureLog.cs:14`) was outside that prompt's declared paths. The comment above that call says so. As a result, an operator who reads `Operation=ConversationChanged` in the throttled warning (event id 1101) cannot tell a conversation push failure from a history-fetch result push failure, and the two share one throttle key.

## Tasks

1. `RealtimeFailureLog.cs`: add `ConversationHistoryFetchFinished` to `RealtimeOperation`, placed next to `ConversationChanged`/`ConversationMarkerChanged`. If any switch, array or name table depends on the member list, update it. Read the file first.
2. `OmnichannelRealtimeNotifier.cs`: report `RealtimeOperation.ConversationHistoryFetchFinished` in `PublishConversationHistoryFetchFinishedAsync` and delete the now-wrong comment. Change nothing else in the file.
3. `RealtimeFailureLoggingTests.cs`: add a `[Fact] ConversationHistoryFetchFinished_SendFails_LogsItsOwnOperation`. Follow the file's existing pattern (`RealtimeTestKit`, `RecordingLogger`, `FakeTimeProvider`, `RealtimeCollaborators`). It makes the requester's connection send throw, calls the publish method through the public publisher or notifier, and asserts a single warning with event id 1101 containing `Operation=ConversationHistoryFetchFinished` and not `ConversationChanged`.
   - If the kit cannot make a member connection's send throw, use the smallest existing fake that can (look in `tests/server/Nx.Host.Tests/Realtime/` and `tests/server/Nx.Server.TestDoubles/`).
   - If that needs a file outside Declared paths, open a `blocked` issue that names it instead.

## Constraints

- No new analyzer suppressions, no defaulted parameters, no behaviour change besides the reported operation.
- Logs carry ids, operation name and exception type only (unchanged).
- No line-count pins.

## Definition of done

- [ ] `RealtimeOperation.ConversationHistoryFetchFinished` exists and is the only operation reported by `PublishConversationHistoryFetchFinishedAsync`.
- [ ] The new test passes, and it fails if the call site goes back to `ConversationChanged`.
- [ ] Nx.Host.Tests and Nx.Architecture.Tests pass; builds have 0 warnings.

## Verification

```bash
dotnet test tests/server/Nx.Host.Tests/Nx.Host.Tests.csproj -p:EnableSourceLink=false -p:EnableSourceControlManagerQueries=false --filter "FullyQualifiedName~RealtimeFailureLogging"
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -p:EnableSourceLink=false -p:EnableSourceControlManagerQueries=false
```

(Nx.Host.Tests in full runs in CI, which has Docker.)

## Out of scope

- Any other realtime operation, the CA1031 pattern, or the history-fetch flow itself.
