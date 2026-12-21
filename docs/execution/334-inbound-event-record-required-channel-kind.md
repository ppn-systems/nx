# 334 — Make `InboundEventRecord.ChannelKind` required and enforce it with the production guard

> **Type:** refactor
> **Scope:** `server/domain` (omnichannel inbound record) + test construction sites + `tests/architecture`
> **Depends on:** 332 (merged, `bfd3efd8`)
> **Declared paths:**
> - `server/Nx.Domain/Omnichannel/InboundEventRecord.cs`
> - `tests/server/Nx.Server.TestDoubles/InMemoryOmnichannelStore.cs`
> - `tests/server/Nx.Host.Tests/InboundEventProcessorChannelDispatchTests.cs`
> - `tests/server/Nx.Host.Tests/InboundEventProcessorTests.cs`
> - `tests/server/Nx.Host.Tests/ZaloGroupInboundTranslatorTests.cs`
> - `tests/server/Nx.Host.Tests/OmnichannelInboundWorkerIsolationTests.cs`
> - `tests/architecture/Nx.Architecture.Tests/ChannelKindProductionGuardTests.cs`

## Context

Prompt 332 derived the channel kind from the channel account and left one documented exception: `InboundEventRecord.ChannelKind` still defaults to `ChannelKind.ZaloPersonal` "for hand-built records", so `server/Nx.Domain/Omnichannel/InboundEventRecord.cs` sits in `s_literalAllowList` of `ChannelKindProductionGuardTests`. A silent Zalo default is exactly the platform bias the omnichannel direction forbids (a record built without a kind would be dispatched to the Zalo handler). The kind must be an explicit, required fact of every record, and the guard allow-list entry must go so a platform literal can never come back into `server/Nx.Domain`. This prompt changes no schema, no wire contract and no UI.

## Findings

- Verified: the default and the allow-list reason — `server/Nx.Domain/Omnichannel/InboundEventRecord.cs:32` (`ChannelKind ChannelKind { get; init; } = ChannelKind.ZaloPersonal;`), `tests/architecture/Nx.Architecture.Tests/ChannelKindProductionGuardTests.cs:61-63` ("Documented default for hand-built records; follow-up debt.").
- Verified: the guard asserts the literal list for exact equality with the files that name a platform, so removing the file's literal without removing the entry (or vice versa) fails `ServerAssemblies_NameAPlatformMember_OnlyInTheListedFiles` and `AllowLists_AreLive` — `ChannelKindProductionGuardTests.cs:104-119, 135-141`.
- Verified: the only production construction site already sets the kind explicitly from the claim row — `server/Nx.Infrastructure/Persistence/Omnichannel/OmnichannelDataReaderMapper.cs:124-135` (`ChannelKind = (ChannelKind)(byte)reader.GetInt16(7)`). No other production file contains `new InboundEventRecord` (grep over `server/`, `satellites/`: only that one). No change needed there.
- Verified: construction sites that do NOT set `ChannelKind` today (these stop compiling once the member is `required`):
  - `tests/server/Nx.Server.TestDoubles/InMemoryOmnichannelStore.cs:416-423` (enqueue; claim at `:439-441` overlays the account kind via `with` when the account is registered, otherwise returns the record as built)
  - `tests/server/Nx.Host.Tests/ZaloGroupInboundTranslatorTests.cs:89-96` (`Inbound`)
  - `tests/server/Nx.Host.Tests/InboundEventProcessorChannelDispatchTests.cs:248-260` (`Record(string, ChannelKind?, int)`, sets kind only when non-null via `with`)
  - `tests/server/Nx.Host.Tests/InboundEventProcessorTests.cs:428-436` (`Event(string, int)`) and `:552-560` (`Event(string)`)
  - `tests/server/Nx.Host.Tests/OmnichannelInboundWorkerIsolationTests.cs:448-458` (`Event()`)
- Verified: construction sites that already set it and need no edit: `InboundChannelHandlerRegistryTests.cs:91-100`, `MessengerInboundMediaTests.cs:151-159`, `MessengerInboundTranslatorTests.cs:225-232`, `tests/satellites/Nx.Connector.Messenger.Tests/MessengerInboundMediaProcessorTests.cs:62-72`. Integration tests (`Postgres*`/`OmnichannelInbound*IntegrationTests`, `InboundPayloadRedactorTests`, `MessengerInboundIntegrationTests`, `MessengerWebhookStagingIntegrationTests`) only read records returned by the store and do not construct them.
- Verified: `InboundEventProcessorChannelDispatchTests.Process_ZaloKindRecordWithDefaultKind_ParsesAsZalo` (`:41-54`) asserts the old default (`Assert.Equal(ChannelKind.ZaloPersonal, inbound.ChannelKind)` after `Record(ZaloPayload(), null)`).
- Verified: `ChannelKind` members are `ZaloPersonal = 1`, `FacebookPage = 2` (`contracts/Nx.Contracts.Omnichannel/Accounts/ChannelKind.cs:11-15`), so `default(ChannelKind)` (0) is not a valid kind and dispatch dead-letters it via `UnsupportedChannelKindError` (`server/Nx.Host/Omnichannel/InboundEventProcessor.cs:71-73`).
- Verified: the `WorkspaceViewModel` icon flags are allow-listed in `s_comparisonAllowList` (`ChannelKindProductionGuardTests.cs:51-55`); they need an AXAML redesign and are deliberately left alone.
- Suspected: none. `AccountState` keeps its `Active` default (`InboundEventRecord.cs:37`); it is not a platform literal and is outside this prompt.

## Tasks

1. `server/Nx.Domain/Omnichannel/InboundEventRecord.cs`: change the member to `public required ChannelKind ChannelKind { get; init; }` (no initializer). Rewrite its XML doc to say the kind is required and is set from the channel account row by the claim; delete the "default exists only for hand-built records" sentence. Keep `AccountState` untouched. After this the file must not contain the text `ChannelKind.ZaloPersonal` or `ChannelKind.FacebookPage`.
2. `tests/server/Nx.Server.TestDoubles/InMemoryOmnichannelStore.cs` enqueue (`:416`): set `ChannelKind` from the registered account when `_accounts.TryGetValue((organizationId, channelAccountId), out ChannelAccountRecord? account)` is true (use `account.Kind`). When the account is not registered, use `default` (0, no platform), mirroring `InMemoryOmnichannelStore.Summarize` from prompt 332 (unregistered account -> `default`, never a named platform). If a fixture outside Declared paths then fails because it dispatched by kind without registering an account, that is a blocker issue. Do not change claim behaviour.
3. `tests/server/Nx.Host.Tests/ZaloGroupInboundTranslatorTests.cs`, `InboundEventProcessorTests.cs` (both `Event` helpers) and `OmnichannelInboundWorkerIsolationTests.cs`: add `ChannelKind = ChannelKind.ZaloPersonal,` to each object initializer (these fixtures are Zalo payloads; add `using Nx.Contracts.Omnichannel;` only if missing).
4. `tests/server/Nx.Host.Tests/InboundEventProcessorChannelDispatchTests.cs`:
   - Change `Record` to `Record(string json, ChannelKind kind, int attempts = 0)` and set `ChannelKind = kind` in the initializer; drop the `kind is { } k ? ... with` tail.
   - Rename `Process_ZaloKindRecordWithDefaultKind_ParsesAsZalo` to `Process_ZaloKindRecord_DispatchesToZaloHandler`, call `Record(ZaloPayload(), ChannelKind.ZaloPersonal)` and delete the `Assert.Equal(ChannelKind.ZaloPersonal, inbound.ChannelKind)` default assertion; keep the existing outcome and `ApplyInboundMessageAsync` assertions (provider thread `thread-1`, message `m1`).
   - Add `Process_ZaloPayloadWithFacebookKind_DoesNotUseTheZaloHandler`-style coverage only if not already present: `:107` and `:119` already cover kind/payload mismatch, so add nothing there; just confirm they compile against the new signature.
5. `tests/architecture/Nx.Architecture.Tests/ChannelKindProductionGuardTests.cs`:
   - Delete the `"server/Nx.Domain/Omnichannel/InboundEventRecord.cs"` entry and its comment from `s_literalAllowList`.
   - Add `[Fact] public void InboundEventRecord_ChannelKind_IsRequiredWithNoDefault()` asserting via reflection that `typeof(InboundEventRecord).GetProperty(nameof(InboundEventRecord.ChannelKind))` carries `System.Runtime.CompilerServices.RequiredMemberAttribute` (`IsDefined(typeof(RequiredMemberAttribute), inherit: false)`), and that `typeof(InboundEventRecord).IsDefined(typeof(System.Runtime.CompilerServices.CompilerFeatureRequiredAttribute), false)` is true (a type with required members is marked, so a compiler never lets an initializer omit it). Also assert `ChannelKind` property type is `ChannelKind` and that the source text of `InboundEventRecord.cs` does not match the regex `ChannelKind\s*\{\s*get;\s*init;\s*\}\s*=` (no initializer).
   - Do not touch `s_comparisonAllowList` (the two `WorkspaceViewModel` icon flags stay).

## Constraints

- Skills: `do-not-do`, `csharp-aot`, `omnichannel`, `testing`, `review-gates`. File headers, explicit types (no `var`), `this.` on instance members in new code (follow each file's existing style).
- Plausible wrong fix: replacing the default with another default (e.g. `default` or `Unknown`) or adding a `Unknown = 0` member to the contract enum. Both reintroduce a silent fallback and touch the wire enum; forbidden. `required` with no initializer is the point.
- Plausible wrong fix 2: suppressing the compile error with `[SetsRequiredMembers]` or a convenience constructor. Do not add either.
- Do not add a file line-count test; only the structural assertions above.
- Do not edit `WorkspaceViewModel.cs`, `ClientChannelKindGuardTests`, or the comparison allow-list.
- No migration, no contract, no golden manifest change; `WireProtocol.Version` stays 1.
- Stay strictly inside `Declared paths`; any other construction site that fails to compile is a blocker issue, not an ad-hoc change.

## Definition of done

- [ ] `InboundEventRecord.ChannelKind` is `required` with no initializer and `InboundEventRecord.cs` contains neither `ChannelKind.ZaloPersonal` nor `ChannelKind.FacebookPage`.
- [ ] `ChannelKindProductionGuardTests.ServerAssemblies_NameAPlatformMember_OnlyInTheListedFiles` and `AllowLists_AreLive` pass with the `InboundEventRecord.cs` entry removed (the list has exactly two entries).
- [ ] `ChannelKindProductionGuardTests.InboundEventRecord_ChannelKind_IsRequiredWithNoDefault` passes and would fail if `required` were removed or an initializer re-added.
- [ ] `InboundEventProcessorChannelDispatchTests.Process_ZaloKindRecord_DispatchesToZaloHandler` passes: outcome `InboundEventOutcome.Created` with `ApplyInboundMessageAsync` received once for `ProviderThreadId == "thread-1"`; no test asserts a default kind.
- [ ] `grep -rn "new InboundEventRecord\|InboundEventRecord .* = new()\|=> new()" ` over the files in Findings shows every initializer setting `ChannelKind` explicitly (production mapper unchanged).
- [ ] All Verification commands exit `0` with `0 Warning(s), 0 Error(s)`.

## Verification

```pwsh
# Run sequentially — never in parallel, and target .csproj directly:
dotnet build server/Nx.Infrastructure/Nx.Infrastructure.csproj -c Release
dotnet test tests/server/Nx.Host.Tests/Nx.Host.Tests.csproj -c Release --verbosity minimal
dotnet build tests/server/Nx.Application.Tests/Nx.Application.Tests.csproj -c Release
dotnet build tests/satellites/Nx.Connector.Messenger.Tests/Nx.Connector.Messenger.Tests.csproj -c Release
dotnet build tests/satellites/Nx.Sidecar.Tests/Nx.Sidecar.Tests.csproj -c Release
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
```

(Testcontainers-based `Nx.Application.Tests` and Sidecar integration tests are build-only locally; CI runs them.)

## Out of scope

- The `WorkspaceViewModel` Zalo/Facebook icon flags and `s_comparisonAllowList` (needs an AXAML redesign).
- `InboundEventRecord.AccountState` default, `ChannelKind` enum members, SQL/migrations, wire contracts.
- Zalo group participant work (prompt 333) and any connector, handler or packet changes.
