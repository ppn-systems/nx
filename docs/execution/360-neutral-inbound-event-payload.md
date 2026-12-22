# 360 — One neutral inbound payload and one Host applier for every platform

> **Type:** refactor
> **Scope:** `shared: omnichannel inbound` (Infrastructure payload and SQL, Host worker, Zalo and Messenger producers, Sidecar staging)
> **Depends on:** 357
> **Declared paths:**
> - `server/Nx.Infrastructure/Omnichannel/*`
> - `server/Nx.Infrastructure/Persistence/Omnichannel/OmnichannelSql.cs`
> - `server/Nx.Infrastructure/Persistence/Omnichannel/PostgresInboundEventStore.cs`
> - `server/Nx.Infrastructure/Persistence/Omnichannel/PostgresMessageStateStore.cs`
> - `server/Nx.Abstractions/Persistence/Omnichannel/IInboundEventStore.cs`
> - `server/Nx.Abstractions/Persistence/Omnichannel/IInboundMediaStore.cs`
> - `server/Nx.Abstractions/Persistence/Omnichannel/IMessageStateStore.cs`
> - `server/Nx.Host/Omnichannel/*`
> - `server/Nx.Host/Composition/OmnichannelComposition.cs`
> - `server/Nx.Host/Composition/OmnichannelStores.cs`
> - `server/Nx.Host/Composition/HostWorkers.cs` (only to drop the `messageStates` argument; added by the decision on issue #484)
> - `satellites/Nx.Sidecar/Messenger/MessengerWebhookProcessor.cs`
> - `satellites/Nx.Connector.Messenger/**`
> - `satellites/Nx.Connector.Zalo/Inbound/*`
> - `satellites/Nx.Connector.Zalo/Media/*`
> - `tests/architecture/Nx.Architecture.Tests/ChannelKindSwitchGuardTests.cs`
> - `tests/architecture/Nx.Architecture.Tests/GroupAvatarStructureTests.cs`
> - `tests/architecture/Nx.Architecture.Tests/OmnichannelInboundWorkerStructureTests.cs`
> - `tests/architecture/Nx.Architecture.Tests/ConversationHistoryLoadStructureTests.cs`
> - `tests/architecture/Nx.Architecture.Tests/ZaloBackfillStructureTests.cs`
> - `tests/architecture/Nx.Architecture.Tests/ZaloGroupReceiveStructureTests.cs`
> - `tests/architecture/Nx.Architecture.Tests/ZaloInboundClassifierStructureTests.cs`
> - `tests/architecture/Nx.Architecture.Tests/SidecarWebhookStructureTests.cs`
> - `tests/architecture/Nx.Architecture.Tests/StoreInterfaceCallerGuardTests.cs`
> - `tests/architecture/Nx.Architecture.Tests/InboundNeutralityGuardTests.cs`
> - `tests/satellites/**`
> - `tests/server/**` (except `BootstrapConfigurationWarningTests.cs`, owned by 355)
> - `.agents/skills/omnichannel/**`

## Context

The locked multi-platform standard in `AGENTS.md` says a new platform changes one capability row, one connector project and one contract-test subclass. Inbound breaks that rule: each platform has its own payload record, translator and handler inside `Nx.Infrastructure` and `Nx.Host`, so a third platform would need three more server files. This prompt moves the platform knowledge into the producers and leaves the Host with one payload and one applier.

Owner decision (2026-12-22): **no backward compatibility**. Production has never been deployed. Do not read, convert or tolerate older payload versions; delete the old code.

## Findings

- Verified: `ZaloInboundTranslator`/`ZaloInboundHandler` and `MessengerInboundTranslator`/`MessengerInboundHandler` in `server/Nx.Host/Omnichannel/` repeat parsing, version checks, media lookup and `ApplyInboundMessageAsync`. `InboundChannelHandlerRegistry.CreateDefault` registers one handler per platform.
- Verified: payload records `ZaloInboundPayload` and `MessengerInboundPayload` live in `server/Nx.Infrastructure/Omnichannel/`. Producers: `ZaloInboundMapper.ToPayload` (always version 2), `MessengerWebhookProcessor` in the Sidecar (version 1) and `MessengerInboundMediaProcessor` in the connector (version 2).
- Verified: no producer ever writes a `recall` or `reaction` payload; `ZaloInboundMapper` writes version 2 without a kind. So `ZaloInboundTranslator.IsAction`, `ZaloInboundHandler.ApplyActionAsync`, `InboundHandling.ActionApplied`/`IsAction`/`ActionChanged` and the action branch of `InboundEventProcessor` are dead code. `IMessageStateStore.SetReactionByProviderIdAsync` is called only from there. `MarkRecalledByProviderIdAsync` is **not** dead: `ZaloThreadCommandHandler` uses it for agent recall.
- Verified: the media hold in `OmnichannelSql` (`ClaimInboundEvents`, `ClaimMessengerMediaEvents`, `CompleteMessengerMedia`, `ReleaseMessengerMedia`) recognises a Messenger row by `v = '1'`, the `psid` key and `$.attachments[*].url`. After 10 minutes the Host applies the row with a placeholder.
- Verified behaviour differences that must survive:
  - A `Disabled` Messenger account drops its events (`MessengerInboundTranslator.AcceptsInbound`); a `Disabled` Zalo account does not. The reason is the linking method: a token-linked account has no connector session, so the provider keeps pushing after disconnect.
  - Placeholder body: Zalo `[<msgType>]`; Messenger `[<first attachment type>]`, `[attachment]`, or `[message]`.
  - Direct display name: Zalo uses the sender name, or the thread id for own messages and blank names; Messenger uses the PSID.
  - Group: identity key `GroupIdentityKey.For(threadId)`, empty name when the title is unknown, sender fields filled only for groups.
- Suspected: other code or tests may read the JSON keys `psid`, `mid`, `uidFrom` or `threadId`. Search the whole tree, including `DataSubjectSql.Erasure.cs`, and record the result in the PR.

## Tasks

1. Add `InboundEventPayload` and `InboundEventAttachment` in `server/Nx.Infrastructure/Omnichannel/InboundEventPayload.cs`. Fields: `V`, `ThreadId`, `MessageId`, `ClientMessageId`, `QuotedMessageId`, `ContactName`, `TimestampMs`, `IsSelf`, `Text`, `Placeholder`, `Attachments`, `IsGroup`, `GroupName`, `GroupMemberCount`, `SenderId`, `SenderName`. Attachment fields: `Type`, `FileName`, `ObjectId`, `ContentType`, `SizeBytes`, `SourceUrl`. `CurrentVersion = 4`, a number no older payload used, so an old development row is dead-lettered instead of misread. Doc comments say that `SourceUrl` exists only while a row awaits media and is never logged.
2. Replace the two old records in `OmnichannelPayloadJsonContext` and delete `ZaloInboundPayload.cs` and `MessengerInboundPayload.cs`.
3. Producers fill the neutral record, including `Placeholder` with exactly the texts listed in Findings:
   - `ZaloInboundMapper` and `ZaloMediaRehoster`: `ContactName` is the sender name for a direct message that is not the account's own, else empty; `SenderId`/`SenderName` only for groups.
   - `MessengerWebhookProcessor`: `ThreadId` = PSID, `ContactName` empty, attachments carry `SourceUrl`.
   - `MessengerInboundMediaProcessor`: keeps its retry, strip and re-host rules; the rewritten payload has no `SourceUrl`. Drop its version check in favour of `CurrentVersion`.
4. Make the media hold neutral: a row awaits media when `jsonb_path_exists(c.payload, '$.attachments[*].sourceUrl')`. Spell the predicate once and use it in all four statements. Rename `IMessengerMediaEventStore` to `IInboundMediaStore` (own file), its methods to `ClaimMediaEventsAsync`, `CompleteMediaAsync`, `ReleaseMediaAsync`, its constant to `MediaHold`, and the SQL constants to match. Durations, limits and `organization_id` filters stay as they are.
5. In the Host replace registry, handlers and translators with:
   - `InboundPayloadReader` (static): parses and validates. Error codes stay `invalid_payload` and `unsupported_payload_version`. `ThreadId` and `MessageId` are required.
   - `InboundMessageMapper` (static): payload plus verified media to `InboundMessageInput`. A blank `ContactName` or an own message uses `ThreadId`; a blank `Placeholder` uses `[message]`.
   - `InboundEventApplier`: reads capabilities through `ChannelCapabilitiesTable.For(inbound.ChannelKind)`; `AccountLinking.None` is dead-lettered as `unsupported_channel_kind`; a `Disabled` account whose linking is `AccessToken` is dropped; otherwise it reads, verifies media in the same organization (`OmniMedia`, `Committed`) and applies.
   - `InboundEventProcessor` keeps retry, dead-letter, mark-processed and fan-out, and calls the applier.
   Delete `InboundChannelHandlerRegistry`, `InboundChannelHandler`, both handlers, both translators, the action members of `InboundHandling`, `SetReactionByProviderIdAsync` with its implementations, and `InvalidPayloadKindError`. Remove `IMessageStateStore` from the worker if nothing else there needs it. Rename the hold-expired log method to `InboundMediaHoldExpired`, keeping its event id.
6. Tests. Rewrite behaviour tests against the neutral payload; do not port them one by one when two now check the same path. Delete tests of deleted types and architecture tests that only pin the text of a file this prompt removes or rewrites. Required tests:
   - `InboundPayloadReaderTests`: current version accepted; versions 1, 2, 3 and 99 return `unsupported_payload_version`; missing `ThreadId` or `MessageId` returns `invalid_payload`.
   - `InboundMessageMapperTests`: direct, own message, blank name, group with and without title, media present, placeholder fallback, quoted id.
   - `InboundEventApplierTests`: disabled `AccessToken` account dropped; disabled `QrLogin` account applied; undefined kind dead-lettered; media of another organization ignored.
   - Producer tests assert each placeholder text listed in Findings, and that neither connector's final payload contains `sourceUrl`.
   - The media-hold integration tests keep their cross-organization cases.
7. Add `InboundNeutralityGuardTests` in the architecture project: no `.cs` file under `server/Nx.Host/Omnichannel` and `server/Nx.Infrastructure/Omnichannel` contains `ChannelKind.` followed by a member name, or `Zalo`, `Messenger`, `Facebook` in a type or file name. Update `ChannelKindSwitchGuardTests.HostNamesPlatformKinds_OnlyInThePerPlatformHandlerClasses` to expect no file at all.
   If another file in those folders still carries a platform type name used only by QR login (prompt 361), list it in the guard with that prompt number as the reason.
8. Update `.agents/skills/omnichannel` (`SKILL.md`, `inbound-pipeline-and-idempotency.md`, `facebook-messenger.md`, `zalo-personal.md`) to the neutral payload and hold.

## Constraints

- `do-not-do`, `omnichannel`, `csharp-aot`, `testing`, `identity-and-deployment`: every statement keeps `organization_id`; the media lookup stays tenant-scoped; no message text, name, provider id or URL in a log; source-generated JSON only.
- No migration: the table and its columns do not change.
- Plausible wrong fixes: keeping a reader for old payloads (rejected by the owner); branching on `ChannelKind` in the applier (use capabilities); dropping disabled accounts of every platform (changes Zalo behaviour); deleting `MarkRecalledByProviderIdAsync` (it is used).
- Deleting a test is allowed only for the reasons in task 6. Tenant isolation, privacy, idempotency, retry and dead-letter coverage must not shrink; list every deleted test in the PR with its reason.
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue, not an ad-hoc change.

## Definition of done

- [ ] `git grep -nE "ZaloInbound(Payload|Attachment|Handler|Translator)|MessengerInbound(Payload|Attachment|Handler|Translator)|InboundChannelHandler" -- '*.cs'` prints nothing.
- [ ] `git grep -n "psid" -- server/Nx.Infrastructure/Persistence/Omnichannel server/Nx.Host` prints nothing.
- [ ] A row with payload version 2 ends dead-lettered with `unsupported_payload_version`.
- [ ] A disabled Facebook Page account's event is marked processed without a message; a disabled Zalo account's event creates one, as today.
- [ ] A Messenger row whose attachment has `sourceUrl` is withheld from the Host for 10 minutes and then applied with its placeholder.
- [ ] `InboundNeutralityGuardTests` and all tests named in task 6 pass.
- [ ] Every `Verification` command exits `0` with `0 Warning(s), 0 Error(s)`.

## Verification

```pwsh
dotnet build server/Nx.Host/Nx.Host.csproj -c Release
dotnet build satellites/Nx.Sidecar/Nx.Sidecar.csproj -c Release
dotnet build satellites/Nx.Connector.Zalo/Nx.Connector.Zalo.csproj -c Release
dotnet build satellites/Nx.Connector.Messenger/Nx.Connector.Messenger.csproj -c Release
dotnet test tests/server/Nx.Host.Tests/Nx.Host.Tests.csproj -c Release --verbosity minimal
dotnet test tests/server/Nx.Application.Tests/Nx.Application.Tests.csproj -c Release --verbosity minimal
dotnet test tests/satellites/Nx.Sidecar.Tests/Nx.Sidecar.Tests.csproj -c Release --verbosity minimal
dotnet test tests/satellites/Nx.Connector.Zalo.Tests/Nx.Connector.Zalo.Tests.csproj -c Release --verbosity minimal
dotnet test tests/satellites/Nx.Connector.Messenger.Tests/Nx.Connector.Messenger.Tests.csproj -c Release --verbosity minimal
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
```

Tests that need Docker may be unavailable locally; say so in the PR and let CI cover them.

## Out of scope

- QR login and access-token linking (prompts 361 and 362), the UI (363), outbound sending, and any wire packet.
- Surfacing customer recalls or reactions from any provider.
