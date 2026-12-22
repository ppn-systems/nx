# 357 — Split `ZaloCommandProcessor` into one handler per command family

> **Type:** refactor
> **Scope:** `satellites/zalo`, connector command handling. No behaviour, payload, SQL or log change.
> **Depends on:** none
> **Declared paths:**
> - `satellites/Nx.Connector.Zalo/Commands/ZaloCommandProcessor.cs`
> - `satellites/Nx.Connector.Zalo/Commands/ZaloCommandResultWriter.cs`
> - `satellites/Nx.Connector.Zalo/Commands/ZaloLoginCommandHandler.cs`
> - `satellites/Nx.Connector.Zalo/Commands/ZaloAccountCommandHandler.cs`
> - `satellites/Nx.Connector.Zalo/Commands/ZaloThreadCommandHandler.cs`
> - `satellites/Nx.Connector.Zalo/Commands/ZaloAccountAuditor.cs`
> - `tests/architecture/Nx.Architecture.Tests/ZaloThreadTypeGuardTests.cs`
> - `tests/architecture/Nx.Architecture.Tests/ZaloGroupReplyStructureTests.cs`
> - `tests/architecture/Nx.Architecture.Tests/ZaloCommandProcessorStructureTests.cs`

## Context

`ZaloCommandProcessor` claims commands and tracks running ones, but also implements QR login, account disconnect and reconnect, seen, recall, auditing and result writing. Friend and history commands already live in their own handlers (`ZaloFriendCommandHandler`, `ZaloHistoryCommandHandler`). This prompt finishes that split, so the processor only claims, dispatches and contains faults.

## Findings

- Verified: dispatch is the `HandleAsync` switch over `ConnectorCommandKind` in `ZaloCommandProcessor.cs`; the friend handler is composed inside the constructor, which is the precedent to follow.
- Verified: `_inFlight` is used only by `StartQrLoginAsync` and `CancelQrLoginAsync`; `_running` only by claiming, `WhenIdleAsync` and `HandleSafelyAsync`.
- Verified: `AuditAsync` is used by login completion and disconnect; `WriteAsync` and `FinishAsync` by every method in the file.
- Verified: tests construct the processor directly at `ZaloCommandProcessorTests.cs:46` and `ZaloMessageActionTests.cs:385` (`tests/satellites/Nx.Connector.Zalo.Tests`).
- Verified: `ZaloThreadTypeGuardTests.ThreadType_ComesFromTheMapper` and `ZaloGroupReplyStructureTests.CommandProcessor_MapsThePayloadKindThroughTheSingleMapper` read seen/recall rules from `ZaloCommandProcessor.cs`; both must follow the code. `ConnectorSharedRulesStructureTests` pins the claim call, which stays in the processor.
- Suspected: none.

## Tasks

All new types are `internal sealed` in namespace `Nx.Connector.Zalo.Commands`.

1. `ZaloCommandResultWriter(IConnectorCommandStore commands, ILogger logger)`: move `WriteAsync`, `FinishAsync` and `TryFinishAsync` with their comments. `FinishAsync` still strips `QrImageBase64` and writes with `CancellationToken.None`.
2. `ZaloAccountAuditor(IChannelAccountAuditStore? audit, TimeProvider time, ILogger logger)`: move `AuditAsync` with its comment as `RecordAsync`.
3. `ZaloLoginCommandHandler`: move `StartQrLoginAsync`, `CompleteLoginAsync`, `CancelQrLoginAsync`, `_inFlight` and `s_pollInterval`. Public entry points `StartAsync` and `CancelAsync`. Split `CompleteLoginAsync` into private steps: confirm the session, resolve or create the account row, store the material and start the runtime.
4. `ZaloAccountCommandHandler`: move `DisconnectAsync` and `ReconnectAsync`.
5. `ZaloThreadCommandHandler`: move `SeenAsync`, `RecallAsync` and `ParseRequest`.
6. `ZaloCommandProcessor` keeps its constructor signature, builds the collaborators inside the constructor, and keeps `ProcessOrganizationAsync`, `WhenIdleAsync`, `HandleSafelyAsync`, the dispatch switch and `UnsupportedAsync`. Remove fields that are no longer used.
7. Point the seen/recall assertions of the two architecture tests named in Findings at `ZaloThreadCommandHandler.cs`, without weakening any assertion.
8. Add `ZaloCommandProcessorStructureTests.Processor_OnlyClaimsAndDispatches`: `ZaloCommandProcessor.cs` contains `ClaimConnectorCommandsAsync(` and none of `StartQrLoginAsync(`, `SendSeenAsync(`, `UndoMessageAsync(`, `SaveSessionMaterialAsync(`, `RecordChannelAccountEventAsync(`; and none of the new handler files contains `ClaimConnectorCommandsAsync(`.

## Constraints

- `omnichannel`: recall stays at-most-once; a scan of a different account is still refused before anything is stored; disconnect still checks the organization before stopping a runtime.
- Every result status, reason string, audit action, log event and cancellation token stays identical. QR images never reach a terminal result or a log.
- The in-flight cleanup in the `finally` block must remove only the entry holding its own `CancellationTokenSource`.
- Plausible wrong fix: one generic `ICommandHandler` registry. Ten kinds with an explicit switch need no framework.
- `csharp-aot`, `do-not-do`: licence header, explicit types, no `Nx` type prefix, no line-count pins.
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue.

## Definition of done

- [ ] `ZaloCommandProcessorStructureTests.Processor_OnlyClaimsAndDispatches` passes.
- [ ] Every test in `Nx.Connector.Zalo.Tests` passes without editing any file under `tests/satellites`.
- [ ] `ConnectorSharedRulesStructureTests` passes unchanged.
- [ ] Every `Verification` command exits `0` with `0 Warning(s), 0 Error(s)`.

## Verification

```bash
dotnet build satellites/Nx.Connector.Zalo/Nx.Connector.Zalo.csproj -c Release
dotnet test tests/satellites/Nx.Connector.Zalo.Tests/Nx.Connector.Zalo.Tests.csproj -c Release --verbosity minimal
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
```

If `ZaloAccountRuntimeBackfillTests` fails intermittently, that is a known test race being fixed in a separate pull request. Record it and re-run; do not edit that file.

## Out of scope

- `ZaloFriendCommandHandler`, `ZaloHistoryCommandHandler`, `ZaloConnectorSupervisor`, and any retry or timeout change.
