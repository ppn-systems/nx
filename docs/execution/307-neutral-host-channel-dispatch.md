# 307 — Dispatch inbound channel events and login relays through a handler registry, not a `ChannelKind` switch

> **Owner requirement (binding):** OOP, DDD and SOLID. Open/Closed: one inbound handler class per platform, registered in one registry; no `switch`/`==` on `ChannelKind` anywhere in `server/Nx.Host` or `server/Nx.Handlers`. Adding a platform must not edit `InboundEventProcessor` or `OmnichannelEventRelay`.
>
> **Coordinator decisions (binding):**
> - Dev phase; `WireProtocol.Version` stays 1. **No wire packet, DTO or opcode is renamed or changed** (prompt 306 is converting the client; packet renames are a later prompt). Golden manifests (`tests/contracts/Nx.Contracts.Tests/wire-manifest.v1.txt`, `wire-dto-manifest.v1.txt`) must stay byte-identical.
> - **No migration, no schema change.** `ConnectorCommandKind` keeps its numeric values (stored as `smallint` in `omni_connector_command.kind`, read at `server/Nx.Infrastructure/Persistence/Omnichannel/OmnichannelDataReaderMapper.cs:153`); only two member names change.
> - Never write "Org" for Organization; no new project names with `Admin`/`Core`; no `Nx` type prefix; no new `partial` class; never add or pin a line-count test.
> - Never skip or weaken an existing test. The executor has no Docker: run only the `Verification` commands.

> **Type:** refactor
> **Scope:** `server/Nx.Host/Omnichannel`, `server/Nx.Domain/Omnichannel/ConnectorCommandKind.cs` and its call sites in `server/Nx.Application` and `satellites/Nx.Connector.Zalo/Commands`, and their tests. No `ui/`, `app/`, `client/`, `wasm/`, `contracts/`, `docs/`, `.agents/` or `AGENTS.md` file.
> **Depends on:** 301 (merged: `ChannelCapabilitiesTable`, `AccountLinking`).
> **Branch:** `refactor/307-neutral-host-channel-dispatch`
> **Commit read:** `origin/master` at `e72eaecd`. If master moved, re-run each quoted `grep` before editing.
> **Declared paths:**
> - `server/Nx.Host/Omnichannel/InboundHandling.cs`
> - `server/Nx.Host/Omnichannel/InboundChannelHandlerRegistry.cs` (new)
> - `server/Nx.Host/Omnichannel/InboundEventProcessor.cs`
> - `server/Nx.Host/Omnichannel/OmnichannelInboundWorker.cs`
> - `server/Nx.Host/Omnichannel/ZaloInboundHandler.cs`
> - `server/Nx.Host/Omnichannel/MessengerInboundHandler.cs`
> - `server/Nx.Host/Omnichannel/OmnichannelEventRelay.cs`
> - `server/Nx.Domain/Omnichannel/ConnectorCommandKind.cs`
> - `server/Nx.Application/Omnichannel/Accounts/ChannelAccountService.cs`
> - `satellites/Nx.Connector.Zalo/Commands/ZaloCommandProcessor.cs`
> - `tests/server/Nx.Host.Tests/InboundChannelHandlerRegistryTests.cs` (new)
> - `tests/server/Nx.Host.Tests/OmnichannelEventRelayLoginTests.cs` (new)
> - `tests/server/Nx.Host.Tests/InboundEventProcessorChannelDispatchTests.cs`
> - `tests/server/Nx.Host.Tests/InboundEventProcessorTests.cs`
> - `tests/server/Nx.Host.Tests/OmnichannelWebSocketIntegrationTests.cs`
> - `tests/server/Nx.Application.Tests/OmnichannelServiceTests.cs`
> - `tests/server/Nx.Application.Tests/ChannelAccountServiceFacebookDisconnectTests.cs`
> - `tests/server/Nx.Application.Tests/PostgresOmnichannelStoreIntegrationTests.cs`
> - `tests/server/Nx.Application.Tests/OmnichannelDeferredSessionAdoptionIntegrationTests.cs`
> - `tests/satellites/Nx.Connector.Zalo.Tests/ZaloCommandProcessorTests.cs`
> - `tests/architecture/Nx.Architecture.Tests/ChannelKindSwitchGuardTests.cs`
> - `tests/architecture/Nx.Architecture.Tests/OmnichannelInboundWorkerStructureTests.cs`

## Context

Prompt 301 moved platform differences in Domain and Application into `ChannelCapabilitiesTable`. The Host still branches on kind in two places: `InboundEventProcessor` hard-wires one field per platform and a `switch` choosing the handler, and `OmnichannelEventRelay` only relays login progress when the command's kind is `ZaloPersonal`. This prompt makes the processor ask a registry for the handler of `inbound.ChannelKind` (each handler declares its own `Kind`), makes the relay decide through the `AccountLinking` capability, and renames the two Zalo-flavoured command kinds to neutral names without changing their numbers. A guard test then forbids kind branches in `server/Nx.Host` and `server/Nx.Handlers`.

## Findings

- Verified: the processor holds `_zalo`/`_messenger` handler fields built in its constructor and picks one with `inbound.ChannelKind switch { ZaloPersonal => _zalo, FacebookPage => _messenger, _ => null }`; `null` dead-letters with `unsupported_channel_kind` — `server/Nx.Host/Omnichannel/InboundEventProcessor.cs:28-29,56-57,80-90,38`.
- Verified: `InboundChannelHandler` is an abstract class with only `HandleAsync`; `ZaloInboundHandler` and `MessengerInboundHandler` subclass it — `server/Nx.Host/Omnichannel/InboundHandling.cs:41-46`, `ZaloInboundHandler.cs:17`, `MessengerInboundHandler.cs:22`.
- Verified: the only place the processor is constructed in production is the worker — `server/Nx.Host/Omnichannel/OmnichannelInboundWorker.cs:73`; tests construct it at `tests/server/Nx.Host.Tests/InboundEventProcessorChannelDispatchTests.cs:262`, `InboundEventProcessorTests.cs:411,442,569`.
- Verified: an architecture test caps the processor constructor at 8 parameters and requires one `IInboundMessageFanOut` parameter, and forbids `IRoutingService`/`IInboxQueryStore`/`IOmnichannelRealtimeNotifier` there — `tests/architecture/Nx.Architecture.Tests/OmnichannelInboundWorkerStructureTests.cs:111-118`.
- Verified: the relay drops a command unless `command.Kind == ConnectorCommandKind.StartQrLogin && command.ChannelKind == ChannelKind.ZaloPersonal` — `server/Nx.Host/Omnichannel/OmnichannelEventRelay.cs:149-154`. `MapStatus` maps to the wire enum `ZaloQrLoginStatus` and the publish goes through `PublishZaloQrLoginUpdatedAsync` (wire, client-consumed; stays) — `OmnichannelEventRelay.cs:83-98,176-182`.
- Verified: `ChannelCapabilitiesTable.For(kind).Linking` is `AccountLinking.QrLogin` for Zalo and `AccessToken` for Facebook, `None` for an undefined kind — `contracts/Nx.Contracts.Omnichannel/Capabilities/ChannelCapabilitiesTable.cs:19,31,52-56`. `ChannelAccountService` already gates QR login this way — `server/Nx.Application/Omnichannel/Accounts/ChannelAccountService.cs:76`.
- Verified: the only other `ChannelKind.ZaloPersonal|FacebookPage` uses under `server/Nx.Host` and `server/Nx.Handlers` are `server/Nx.Handlers/Internal/OmnichannelWireMapper.cs:114` (an assignment `Channel = ChannelKind.ZaloPersonal` with a "summary carries no kind column yet" comment; not a branch) and the handler files. `server/Nx.Infrastructure/.../PostgresChannelAccountStore.cs:348` is Infrastructure and out of scope.
- Verified: `ConnectorCommandKind { StartQrLogin = 1, CancelQrLogin = 2, DisconnectAccount = 3, ReconnectAccount = 4, Seen = 11, Recall = 12 }` — `server/Nx.Domain/Omnichannel/ConnectorCommandKind.cs`. Source call sites of the two names: `OmnichannelEventRelay.cs:151`, `ChannelAccountService.cs:90,115,127`, `satellites/Nx.Connector.Zalo/Commands/ZaloCommandProcessor.cs:148-149`; test call sites in `OmnichannelServiceTests.cs:111,135,164`, `ChannelAccountServiceFacebookDisconnectTests.cs:134`, `PostgresOmnichannelStoreIntegrationTests.cs:379`, `OmnichannelDeferredSessionAdoptionIntegrationTests.cs:410`, `OmnichannelWebSocketIntegrationTests.cs:330,340,378,395,420`, `ZaloCommandProcessorTests.cs` (about 20 uses). No other file (no `ui/`, `app/`, `client/`, `wasm/`, no SQL) uses either identifier; the SQL comments at `0001_baseline.sql:990,1013` use the snake_case words `start_qr_login`/`cancel_qr_login` and cannot be edited (applied migration) — leave them.
- Verified: none of `ZaloCommandProcessor.cs` or `ZaloCommandProcessorTests.cs` is in `/tmp/claude-0/s/324782565793/scratchpad/inflight.txt` (302 owns `Nx.Satellites.Runtime` and Messenger outbound; 304 owns Zalo Inbound/Media/Configuration/`Internal/Logging.cs`), so the rename may touch them. **If you find that either file was changed by a merged or open PR since `e72eaecd` that makes the rename conflict, drop the rename (Tasks 4 and its tests) and say so in the PR description; Tasks 1-3 and 5 do not depend on it.**
- Suspected: `OmnichannelInboundWorkerStructureTests` line 111-118 may also scan the processor source for forbidden words; re-read the whole test before editing the constructor and keep every assertion passing.

## Tasks

1. **Handler declares its kind.** In `server/Nx.Host/Omnichannel/InboundHandling.cs` add `public abstract ChannelKind Kind { get; }` to `InboundChannelHandler` (with XML doc; add `using Nx.Contracts.Omnichannel;`). In `ZaloInboundHandler.cs` override it as `public override ChannelKind Kind => ChannelKind.ZaloPersonal;` and in `MessengerInboundHandler.cs` as `ChannelKind.FacebookPage`. These two overrides are the only allowed `ChannelKind.<Platform>` literals in `server/Nx.Host`.
2. **Registry.** Create `server/Nx.Host/Omnichannel/InboundChannelHandlerRegistry.cs`: `internal sealed class InboundChannelHandlerRegistry` with
   - constructor `InboundChannelHandlerRegistry(IEnumerable<InboundChannelHandler> handlers)`: null-checks; fills a `Dictionary<ChannelKind, InboundChannelHandler>`; a second handler for the same `Kind` throws `InvalidOperationException`;
   - `bool TryGet(ChannelKind kind, [NotNullWhen(true)] out InboundChannelHandler? handler)`;
   - `IReadOnlyCollection<ChannelKind> Kinds { get; }`;
   - `static InboundChannelHandlerRegistry CreateDefault(IInboundMessageStore inboundMessages, IMediaObjectStore media, IMessageStateStore messageStates, TimeProvider time, ILogger logger)` which returns `new([new ZaloInboundHandler(inboundMessages, media, messageStates, time), new MessengerInboundHandler(inboundMessages, media, time, logger)])`. This one method is the single explicit registration point (AOT: static list, no reflection, no assembly scanning); it names handler classes, not `ChannelKind` members.
3. **Processor uses the registry.** In `InboundEventProcessor.cs` remove the `_zalo`/`_messenger` fields and the `switch`. New public constructor: `(IInboundEventStore inboundEvents, InboundChannelHandlerRegistry handlers, ILogger logger, IInboundMessageFanOut fanOut, InboundRetryPolicy? policy = null)` (5 parameters). Dispatch: `if (!_handlers.TryGet(inbound.ChannelKind, out InboundChannelHandler? handler)) { dead-letter UnsupportedChannelKindError; return DeadLettered; }`. Keep every other line of behaviour (retry policy, drop, action, fan-out, `UnsupportedChannelKindError` constant) unchanged. In `OmnichannelInboundWorker.cs:73` build the processor with `InboundChannelHandlerRegistry.CreateDefault(inboundMessages, media, messageStates, time, logger)`; the worker's own constructor signature does not change. Update the four test construction sites listed in Findings to the new constructor (use `CreateDefault(...)` with the same substitutes they already pass). Re-read `OmnichannelInboundWorkerStructureTests` and update only the constructor-shape assertions that the new 5-parameter constructor makes stale (still: one `IInboundMessageFanOut` parameter, none of the forbidden types).
4. **Neutral command names (numbers unchanged).** In `ConnectorCommandKind.cs` rename `StartQrLogin = 1` to `BeginLogin = 1` and `CancelQrLogin = 2` to `CancelLogin = 2`; update the XML docs to "Begin the platform's account login (QR scan, device approval, ...)" / "Cancel a pending login"; do not touch any other member or value. Update every source and test call site listed in Findings (including `ZaloCommandProcessor.cs:148-149`; keep the private Zalo methods `StartQrLoginAsync`/`CancelQrLoginAsync` and the `ZaloClient.StartQrLoginAsync` call as they are — those are Zalo-specific provider code). Do not rename test method names, wire types (`StartZaloQrLogin`, `ZaloQrLoginUpdate`, `ZaloQrLoginStatus`, `OmnichannelOpCode`), or any SQL.
5. **Relay decides by capability.** In `OmnichannelEventRelay.RelayCommandResultAsync` replace the condition with `command is null || command.Kind != ConnectorCommandKind.BeginLogin || ChannelCapabilitiesTable.For(command.ChannelKind).Linking != AccountLinking.QrLogin` (add `using Nx.Contracts.Omnichannel;` is already present; no `ChannelKind.` literal may remain in the file). Update the class summary from "QR login progress" to "login progress" only where it is wording, not behaviour. `MapStatus` and the realtime notifier call are unchanged.
6. **Tests that must fail if the violation returns.**
   - New `tests/server/Nx.Host.Tests/InboundChannelHandlerRegistryTests.cs`:
     - `CreateDefault_RegistersAHandlerForEveryChannelKind`: for every `Enum.GetValues<ChannelKind>()` value `TryGet` returns true and `handler.Kind` equals it (a new `ChannelKind` without a handler fails here);
     - `CreateDefault_ResolvesTheZaloAndMessengerHandlerClasses`: `ZaloPersonal` -> `ZaloInboundHandler`, `FacebookPage` -> `MessengerInboundHandler`;
     - `Constructor_TwoHandlersForOneKind_Throws` (`InvalidOperationException`);
     - `TryGet_UndefinedKind_ReturnsFalse` (`(ChannelKind)255`);
     - `Processor_DispatchesToAnyRegisteredHandler_WithoutProcessorChanges`: a private test `InboundChannelHandler` whose `Kind` is `(ChannelKind)200` and returns `InboundHandling.ActionApplied(true)`, registered alone; an `InboundEventRecord { ChannelKind = (ChannelKind)200 }` yields `InboundEventOutcome.Created` and the handler was called once (proves Open/Closed);
     - `Processor_UnregisteredKind_DeadLettersWithUnsupportedChannelKind` (`unsupported_channel_kind` via the `IInboundEventStore` substitute).
     The existing `Process_UnknownKind_DeadLettersWithUnsupportedChannelKind` in `InboundEventProcessorChannelDispatchTests` stays and passes.
   - New `tests/server/Nx.Host.Tests/OmnichannelEventRelayLoginTests.cs` (NSubstitute for `IChannelAccountStore`, `IConnectorCommandStore`, `IMessageStore`, `IPostgresNotificationListener`, `IOmnichannelRealtimeNotifier`; no database): `RelayCommandResult_BeginLoginOnQrLinkingKind_PublishesUpdate` (kind `ZaloPersonal`, `State = Running`, `ResultJson` with status `PENDING`, publisher received exactly one `PublishZaloQrLoginUpdatedAsync`); `RelayCommandResult_BeginLoginOnAccessTokenKind_PublishesNothing` (`FacebookPage`); `RelayCommandResult_CancelLogin_PublishesNothing`; `RelayCommandResult_DisconnectAccount_PublishesNothing`. Drive it through `OnNotificationAsync(OmnichannelEventRelay.CommandResultChannel, $"{organization.Value}:{commandId}", ct)`.
   - In `ChannelKindSwitchGuardTests.cs` (existing helpers `ScanFiles`, `HasBranch`, `Relative`) add:
     - `HostAndHandlers_DoNotBranchOnChannelKind`: `ScanFiles("server/Nx.Host", "server/Nx.Handlers")` has no file for which `HasBranch` is true (no allow-list needed; the handler classes only override `Kind`, which is an expression-bodied member, so confirm `HasBranch` treats `=> ChannelKind.X;` as not a branch — it checks `after.StartsWith("=>")` and `before` only, so it is not; if it is, tighten `HasBranch` rather than adding an allow-list);
     - `HostNamesPlatformKinds_OnlyInThePerPlatformHandlerClasses`: files under `server/Nx.Host` containing `ChannelKind.ZaloPersonal` or `ChannelKind.FacebookPage` are exactly `server/Nx.Host/Omnichannel/ZaloInboundHandler.cs` and `server/Nx.Host/Omnichannel/MessengerInboundHandler.cs` (a minimal allow-list of those two);
     - `InboundEventProcessorAndRelay_NamePlatformsNowhere`: the text of `InboundEventProcessor.cs` and `OmnichannelEventRelay.cs` contains none of `ZaloInboundHandler`, `MessengerInboundHandler`, `ChannelKind.ZaloPersonal`, `ChannelKind.FacebookPage`;
     - `ConnectorCommandKind_KeepsNumbers_AndHasNoPlatformNames`: `(short)ConnectorCommandKind.BeginLogin == 1`, `CancelLogin == 2`, `DisconnectAccount == 3`, `ReconnectAccount == 4`, `Seen == 11`, `Recall == 12`, and `Enum.GetNames<ConnectorCommandKind>()` contains no name containing `Qr`, `Zalo`, `Facebook` or `Messenger`. (The architecture test project already references `Nx.Domain`.)

## Constraints

- Skills: `omnichannel` (inbound is staged by connectors, Host applies it; PostgreSQL inbox/outbox only), `csharp-aot` (explicit registration list, no reflection discovery, no `Activator`, `this.` on instance members, explicit types, no `var`, 2-line header, XML docs), `nalix-core` (no change to packets or opcodes), `testing`, `do-not-do`, `review-gates`.
- The plausible wrong fix: discovering handlers by reflection or assembly scanning, or replacing the `switch` with a `Dictionary<ChannelKind, ...>` literal inside the processor (still an edit per platform in the processor). The registry is built from handlers that declare their own `Kind` in one `CreateDefault` list.
- Second wrong fix: renaming the wire packets/DTOs (`StartZaloQrLogin`, `ZaloQrLoginUpdate`, `ZaloQrLoginStatus`, `CancelZaloQrLogin`) or the `OmnichannelOpCode` members. They are consumed by `client/`, `ui/`, `app/` and `wasm/` and belong to a later prompt; the manifests must stay byte-identical.
- Third wrong fix: changing the numeric values of `ConnectorCommandKind` or adding a migration; rows already stored use 1 and 2.
- Do not make `InboundEventProcessor` depend on `ChannelCapabilitiesTable`; handler lookup is by kind through the registry only.
- `OmnichannelWireMapper.cs:114` (`Channel = ChannelKind.ZaloPersonal` placeholder) and `ChannelAccountService.cs:88,126` (`ChannelKind = ChannelKind.ZaloPersonal` on the Zalo-specific `StartZaloQrLogin` packet) are assignments, not branches; leave them. Do not touch `FacebookPageAccountService`: it is the provider-specific Facebook onboarding service and is already on the guard's allow-list.
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue, not an ad-hoc change.

## Definition of done

- [ ] `InboundChannelHandlerRegistryTests.CreateDefault_RegistersAHandlerForEveryChannelKind` passes: for each `ChannelKind` value `TryGet` is true and `Kind` matches.
- [ ] `InboundChannelHandlerRegistryTests.Processor_DispatchesToAnyRegisteredHandler_WithoutProcessorChanges` passes: a handler for `(ChannelKind)200` yields `InboundEventOutcome.Created` and is called once; `Processor_UnregisteredKind_DeadLettersWithUnsupportedChannelKind` records `DeadLetterInboundEventAsync(..., "unsupported_channel_kind", ...)` once.
- [ ] `OmnichannelEventRelayLoginTests`: `FacebookPage` `BeginLogin` publishes zero `PublishZaloQrLoginUpdatedAsync` calls; `ZaloPersonal` `BeginLogin` publishes exactly one; `CancelLogin` and `DisconnectAccount` publish none.
- [ ] `ChannelKindSwitchGuardTests.HostAndHandlers_DoNotBranchOnChannelKind`, `HostNamesPlatformKinds_OnlyInThePerPlatformHandlerClasses`, `InboundEventProcessorAndRelay_NamePlatformsNowhere` and `ConnectorCommandKind_KeepsNumbers_AndHasNoPlatformNames` pass; temporarily re-adding a `ChannelKind.ZaloPersonal` comparison to `OmnichannelEventRelay.cs` makes the first three fail (check locally, then revert).
- [ ] `(short)ConnectorCommandKind.BeginLogin == 1` and `(short)ConnectorCommandKind.CancelLogin == 2`; `grep -rnE "StartQrLogin\b|CancelQrLogin\b" server satellites tests --include=*.cs` returns only `StartQrLoginAsync`/`CancelQrLoginAsync` (Zalo provider methods) and test method names, no `ConnectorCommandKind.` reference.
- [ ] `InboundEventProcessor` has a single public constructor with 5 parameters, and `OmnichannelInboundWorkerStructureTests` passes.
- [ ] `tests/contracts/Nx.Contracts.Tests` golden manifests are unmodified (`git diff --stat` shows no file under `tests/contracts` or `contracts/`).
- [ ] All existing `InboundEventProcessorTests`, `InboundEventProcessorChannelDispatchTests` and `ZaloCommandProcessorTests` pass unmodified except for the constructor and enum-member renames.
- [ ] All `Verification` commands exit `0` with `0 Warning(s), 0 Error(s)`.

## Verification

```pwsh
# Run sequentially — never run dotnet build/test in parallel, and target .csproj directly:
dotnet build server/Nx.Host/Nx.Host.csproj -c Release
dotnet build satellites/Nx.Connector.Zalo/Nx.Connector.Zalo.csproj -c Release
dotnet test tests/server/Nx.Host.Tests/Nx.Host.Tests.csproj -c Release --verbosity minimal --filter "FullyQualifiedName~InboundChannelHandlerRegistryTests|FullyQualifiedName~OmnichannelEventRelayLoginTests|FullyQualifiedName~InboundEventProcessor"
dotnet test tests/server/Nx.Application.Tests/Nx.Application.Tests.csproj -c Release --verbosity minimal --filter "FullyQualifiedName~OmnichannelServiceTests|FullyQualifiedName~ChannelAccountServiceFacebookDisconnectTests"
dotnet test tests/satellites/Nx.Connector.Zalo.Tests/Nx.Connector.Zalo.Tests.csproj -c Release --verbosity minimal --filter "FullyQualifiedName~ZaloCommandProcessorTests"
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
dotnet test tests/contracts/Nx.Contracts.Tests/Nx.Contracts.Tests.csproj -c Release --verbosity minimal
```

(Integration tests that need Docker, such as `OmnichannelWebSocketIntegrationTests`, are compiled by the `Nx.Host.Tests` build and run in CI only; the edits there are mechanical enum-member renames.)

## Out of scope

- Renaming or changing any wire packet, DTO, opcode or `ZaloQrLoginStatus` (later prompt, after the client conversion in 306 and the portal prompts).
- Any `ui/`, `app/`, `client/`, `wasm/`, `contracts/`, `docs/`, `.agents/` or `AGENTS.md` change; the docs mention of `StartQrLoginAsync` in `zalo-personal.md` is a Zalo.Net method name and stays.
- Satellite runtime sharing (`satellites/Nx.Satellites.Runtime`, Messenger supervisor/sender: prompt 302), Zalo inbound/media/options (304), and a Messenger `Disconnect` command handler (later connector-runtime prompt).
- `ChannelAccountService`/`FacebookPageAccountService` branching beyond the rename: the remaining Facebook-specific Disconnect path is removed together with the Messenger command handler, not here.
- The stale `start_qr_login`/`cancel_qr_login` words in the applied baseline migration comments and `schema-catalog.txt` snapshot.
- Making the realtime notifier or `MapStatus` provider-neutral (they are wire-typed as Zalo until the packet-rename prompt).
