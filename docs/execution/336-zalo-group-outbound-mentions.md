# 336 — Outbound @mentions, server slice: capability flag, wire field, validation, storage (migration 0029) and PDP erasure/export

> **Type:** feat
> **Scope:** `contracts/omnichannel`, `server/domain|abstractions|application|handlers|infrastructure|host`, shared test doubles. **No connector, no client, no UI** in this prompt (see "Series").
> **Depends on:** 333, 335 (merged: participants read). **Coordinate with:** 337 (group history backfill) owns `satellites/Nx.Connector.Zalo/Runtime/ZaloBackfill*`, `Runtime/ZaloAccountRuntime.cs`, `Internal/Logging.cs` and their tests; this prompt touches **none** of them. If 337 also adds a migration, the later one to merge renumbers; this prompt assumes `0029` is free (latest on master is `0028_channel_friend_request_undo.sql`).
>
> **Series (decided by the coordinator's size rule, ~35 files per prompt):**
> - **336 (this):** data + validation + PDP. A client cannot send a mention yet, because no client populates the new field.
> - **338:** the Zalo connector reads the stored mentions and sends them (`IZaloSessionApi.SendMentionTextAsync`), the client socket call carries `ChannelMentionWire[]` (`IOmnichannelSocketClient`, `SocketSession`, `ChatMessageSendService`, `AttachmentSessionService`), and the architecture guard "only the Zalo connector names Zalo mention types". Adds `IOutboundJobStore.GetOutboundMentionsAsync`.
> - **339:** composer picker UI (sourced from `GroupParticipantsViewModel`).
>
> **Coordinator decisions (binding):**
> - Dev phase: wire contracts may change, golden manifests are updated in this PR, `WireProtocol.Version` stays 1. Never edit an applied migration.
> - **Migration `0029` is required** (stored mentions must be readable by the connector process through PostgreSQL only).
> - **No optional or defaulted constructor, record or method parameters** anywhere in this prompt. Every new field/dependency is required and **every construction site, call site and fake is updated and declared** (greps listed in Findings).
> - **PDP (no deferral):** `omni_message_mention.provider_user_id` is personal data. The group-sender erasure pseudonymises it with the same pseudonym, and the group-sender export lists it.
> - **Do not change existing `@all` behaviour and do not add any `@all` feature** (see "Notes for the owner").
> - No speculative contracts: the wire field `SendChannelMessage.Mentions` has its handler path and storage in this PR; its client producer is 338/339. No new opcode.
> - Never write "Org" for Organization; no new project names with `Admin`/`Core`; no `Nx` prefix on new C# types; no new `partial` file on `WorkspaceViewModel` or `SocketWorkspaceSession`; **never add or pin a line-count or file-count test**.
> - Never skip or weaken a test. The executor has no Docker: Testcontainers classes are only **built**, never run; say so in the PR body.
> - No provider user id, display name or message text in any log line, `NOTIFY` payload, push payload or audit payload.
>
> **Declared paths** (~35 logic files; the 16 lines marked *(mechanical)* are one-line call-site edits that add the new required argument):
> - `contracts/Nx.Contracts.Omnichannel/Capabilities/ChannelCapabilities.cs`
> - `contracts/Nx.Contracts.Omnichannel/Capabilities/ChannelCapabilitiesTable.cs`
> - `contracts/Nx.Contracts.Omnichannel/C2S/SendChannelMessage.cs`
> - `contracts/Nx.Contracts.Omnichannel/Inbox/ChannelMentionWire.cs` (new)
> - `tests/contracts/Nx.Contracts.Tests/wire-manifest.v1.txt`
> - `tests/contracts/Nx.Contracts.Tests/wire-dto-manifest.v1.txt`
> - `tests/contracts/Nx.Contracts.Tests/ChannelCapabilitiesTableTests.cs`
> - `tests/contracts/Nx.Contracts.Tests/ChannelMentionContractTests.cs` (new)
> - `server/Nx.Domain/Omnichannel/ChannelMention.cs` (new)
> - `server/Nx.Domain/Omnichannel/OutboundMentionRules.cs` (new)
> - `server/Nx.Abstractions/Omnichannel/SendChannelMessageCommand.cs`
> - `server/Nx.Abstractions/Persistence/Omnichannel/IOutboundMessageStore.cs`
> - `server/Nx.Abstractions/Persistence/Omnichannel/IGroupParticipantStore.cs`
> - `server/Nx.Abstractions/Persistence/DataSubjects/IDataSubjectErasureStore.cs`
> - `server/Nx.Abstractions/Persistence/DataSubjects/IDataSubjectExportReader.cs`
> - `server/Nx.Abstractions/Persistence/DataSubjects/DataSubjectExportRows.cs`
> - `server/Nx.Application/Omnichannel/Messaging/OutboundMessageService.cs`
> - `server/Nx.Application/Identity/DataSubjectErasureRunner.cs`
> - `server/Nx.Application/Identity/GroupSenderExportWriter.cs`
> - `server/Nx.Handlers/Internal/OmnichannelWireMapper.cs`
> - `server/Nx.Host/Composition/OmnichannelComposition.cs`
> - `server/Nx.Infrastructure/Migrations/Scripts/0029_outbound_message_mention.sql` (new)
> - `server/Nx.Infrastructure/Persistence/Omnichannel/OmnichannelSql.cs`
> - `server/Nx.Infrastructure/Persistence/Omnichannel/GroupParticipantSql.cs`
> - `server/Nx.Infrastructure/Persistence/Omnichannel/PostgresOutboundMessageStore.cs`
> - `server/Nx.Infrastructure/Persistence/Omnichannel/PostgresGroupParticipantStore.cs`
> - `server/Nx.Infrastructure/Persistence/DataSubjects/DataSubjectSql.GroupSender.cs`
> - `server/Nx.Infrastructure/Persistence/DataSubjects/PostgresDataSubjectErasureStore.cs`
> - `server/Nx.Infrastructure/Persistence/DataSubjects/PostgresDataSubjectExportReader.cs`
> - `tests/server/Nx.Server.TestDoubles/InMemoryOmnichannelStore.cs`
> - `tests/server/Nx.Server.TestDoubles/InMemoryGroupParticipantStore.cs`
> - `tests/server/Nx.Server.TestDoubles/InMemoryDataSubjectStore.cs`
> - `tests/server/Nx.Application.Tests/OmnichannelServiceComposer.cs` (constructs `OutboundMessageService`)
> - `tests/server/Nx.Application.Tests/OutboundMentionRulesTests.cs` (new)
> - `tests/server/Nx.Application.Tests/OmnichannelOutboundMentionServiceTests.cs` (new)
> - `tests/server/Nx.Application.Tests/PostgresOutboundMentionIntegrationTests.cs` (new)
> - `tests/server/Nx.Application.Tests/DataSubjectErasureRunnerTests.cs`
> - `tests/server/Nx.Application.Tests/DataSubjectExportBuilderTests.cs`
> - `tests/server/Nx.Application.Tests/GroupSenderMentionDataSubjectTests.cs` (new)
> - `tests/server/Nx.Application.Tests/PostgresGroupSenderDataSubjectIntegrationTests.cs`
> - `tests/server/Nx.Application.Tests/SqlMigrationRunnerHistoryIntegrationTests.cs`
> - `tests/server/Nx.Application.Tests/BaselineSchemaMigrationTests.cs`
> - `tests/server/Nx.Host.Tests/OmnichannelOutboundMentionWireMapperTests.cs` (new)
> - `tests/architecture/Nx.Architecture.Tests/OutboundMentionStructureTests.cs` (new)
> - *(mechanical)* `tests/server/Nx.Application.Tests/OmnichannelServiceTests.cs` (also the two `OutboundMessageService` null-argument tests at `:1059-1065`)
> - *(mechanical)* `tests/server/Nx.Application.Tests/RoutingServiceTests.cs`
> - *(mechanical)* `tests/server/Nx.Application.Tests/OmnichannelMessageActionServiceTests.cs`
> - *(mechanical)* `tests/server/Nx.Application.Tests/OmnichannelOutboundAttachmentGateTests.cs`
> - *(mechanical)* `tests/server/Nx.Application.Tests/OmnichannelGroupOutboundRefusalTests.cs`
> - *(mechanical)* `tests/server/Nx.Application.Tests/PostgresOmnichannelStoreIntegrationTests.cs`
> - *(mechanical)* `tests/server/Nx.Application.Tests/OmnichannelOutboundFailGuardStoreIntegrationTests.cs`
> - *(mechanical)* `tests/server/Nx.Application.Tests/OmnichannelClaimRecoveryStoreIntegrationTests.cs`
> - *(mechanical)* `tests/server/Nx.Application.Tests/StorageAndManagementTests.cs`
> - *(mechanical)* `tests/server/Nx.Application.Tests/OmnichannelMessageActionStoreIntegrationTests.cs`
> - *(mechanical)* `tests/server/Nx.Application.Tests/OmnichannelDeferredSessionAdoptionIntegrationTests.cs`
> - *(mechanical)* `tests/server/Nx.Application.Tests/AgentLoadIntegrationTests.cs`
> - *(mechanical)* `tests/server/Nx.Application.Tests/OmnichannelOutboundPartsStoreIntegrationTests.cs`
> - *(mechanical)* `tests/server/Nx.Application.Tests/RoutingStoreIntegrationTests.cs`
> - *(mechanical)* `tests/server/Nx.Host.Tests/OmnichannelWebSocketIntegrationTests.cs`
> - Only if an existing assertion fails because of the new erasure/export statements (edit deliberately, never weaken): `tests/architecture/Nx.Architecture.Tests/GroupSenderDataSubjectStructureTests.cs`, `tests/architecture/Nx.Architecture.Tests/DataSubjectPersistenceStructureTests.cs`

## Context

An agent can see who is in a Zalo group (333/335) but cannot address one of them. This prompt adds the platform-neutral **server half** of outbound mentions: a mention is `(ProviderUserId, Offset, Length)` over the message body (UTF-16 chars), gated by a capability flag `ChannelCapabilities.Mentions` (Zalo `true`, Facebook `false`), validated against the **known senders of that group conversation in the caller's organization**, stored in `omni_message_mention` in the same transaction as the message, and covered by the existing group-sender erasure and export. Sending to Zalo is 338; no `@all` of any kind.

## Findings

Zalo.Net feasibility (upstream source `1.1.0`, read-only reference, never cited in Nx code; gate for prompt 338, recorded here so 336's model matches it):
- Verified: `MessageApis.SendTextAsync(ZaloHttpClient, ZaloSession, threadId, ZaloThreadType, text, ct, IReadOnlyList<ZaloMention>? mentions)` is public and writes `mentionInfo` `{pos,len,uid,type}` for groups only (`src/Zalo.Net/Endpoints/MessageApis.cs:43-50,80-87,144-160`); `ZaloMention(Uid, Position, Length, IsMentionAll)` (`ZaloModels.cs:324`). Positions are .NET UTF-16 indexes, the unit used here.
- Verified (session state is **not** forked): every static `ZaloWebClient` call already builds a fresh `new ZaloHttpClient(session.Material.UserAgent, CookieStore.ForMaterial(session.Material), session.Proxy)` (`ZaloWebClient.cs:384,702-706`); the cookie jar is cached per `ZaloSessionMaterial` instance in a `ConditionalWeakTable` (`CookieStore.cs:51,58-61`), the HTTP handlers are process-wide statics (`ZaloHttpClient.cs:24-40`), there is no rate-limit or token state in `ZaloHttpClient`, and the signing key travels in `session.Material.SecretKey`. So 338 may call `MessageApis` with a client built the same way, **provided it passes the very same `ZaloSession` object** the connector already holds. If 338's compile against the restored package fails, 338 stops (blocked), not 336.
- Verified: Quote sends have no mention argument (`MessageApis.cs:~183`), so mention + quote is refused here.

Nx tree (all `path:line` on current master):
- Capability row: constructor flags `groups`, `friendRequests`, `threadMarkers` (`ChannelCapabilities.cs:24-32`); Zalo row sets all three, Facebook none (`ChannelCapabilitiesTable.cs:15-40`); direct construction in tests at `ChannelCapabilitiesTableTests.cs:119-121`.
- Command `SendChannelMessageCommand(Guid ConversationId, Guid ClientMessageId, string Body, Guid AttachmentObjectId, Guid QuotedMessageId = default)` (`SendChannelMessageCommand.cs:15`), constructed by `OmnichannelWireMapper.cs:23-26` and by tests in `RoutingServiceTests`, `OmnichannelMessageActionServiceTests`, `OmnichannelServiceTests` (28 sites), `OmnichannelOutboundAttachmentGateTests`, `OmnichannelGroupOutboundRefusalTests`.
- Service: trims the body (`OutboundMessageService.cs:84`), rejects before the claim, applies `ConversationOutboundPolicy.AcceptsAgentOutbound` (`:151`), then `AppendOutboundMessageAsync` (`:192-203`); constructed in `OmnichannelComposition.cs:118-128`, `tests/server/Nx.Application.Tests/OmnichannelServiceComposer.cs:40` and the two null-argument tests (`OmnichannelServiceTests.cs:1059-1065`).
- Store: `AppendOutboundMessageAsync` is called by the 12 test files listed as *(mechanical)* plus `InMemoryOmnichannelStore.cs`; insert + job in one transaction with a `created` flag; a retry with the same `ClientMessageId` returns the existing row (`PostgresOutboundMessageStore.cs:118-166`).
- Known senders: derived from inbound group messages with non-null sender id **and** display name (`GroupParticipantSql.cs:11-25`); `ListAsync` is capped at `GroupParticipant.MaxListed = 200`, so "unknown" needs its own point query. Implementers of `IGroupParticipantStore`: `PostgresGroupParticipantStore`, `InMemoryGroupParticipantStore`.
- Erasure: `GroupSenderAnonymiseBatch` rewrites `omni_message.sender_provider_user_id = $4`, `sender_display_name = NULL` in 5-row-style batches keyed `(org, channel account, group, sender)` (`DataSubjectSql.GroupSender.cs:49-65`); runner loop `DataSubjectErasureRunner.cs:192-225` uses one random pseudonym per request and `do { changed = AnonymiseGroupSenderBatchAsync } while (changed >= BatchSize)`; store `PostgresDataSubjectErasureStore.cs:211-224`; double `InMemoryDataSubjectStore.cs:731-760`. **Trap:** `GroupSenderDataSubjectStructureTests` (`:22-60`) requires every constant whose name starts with `GroupSender` to contain `m.sender_provider_user_id = $3`, and forbids `body`/`DELETE` in the anonymise statement. The new mention statements therefore must **not** start with `GroupSender`; name them `GroupMention*`.
- Export: `GroupSenderExportWriter` writes `manifest.json`, `messages-NNNN.json`, `attachments.json` (`GroupSenderExportWriter.cs:~45-135`) from `IDataSubjectExportReader.ListGroupSenderMessagesAsync` (`PostgresDataSubjectExportReader.cs:96-124`, `DataSubjectExportGroupMessage` in `DataSubjectExportRows.cs:84-95`).
- Verified: `GroupParticipantsStructureTests.NoMigrationAddsAParticipantsTable` fails on any `CREATE/ALTER TABLE` line containing the word "participant": the 0029 DDL must not use it. Migration lists are pinned at `SqlMigrationRunnerHistoryIntegrationTests.cs:75` and `BaselineSchemaMigrationTests.cs:83`.
- Suspected: a listed *(mechanical)* file may use `AppendOutboundMessageAsync` only in a helper; the compiler finds every site. A site outside Declared paths is a `blocked` issue.

## Tasks

### 1. Contracts
1. `ChannelCapabilities`: add **required** constructor parameter `bool mentions` after `threadMarkers` (no default), property `Mentions`. `ChannelCapabilitiesTable`: Zalo row `mentions: true`, Facebook row `mentions: false`; `Unsupported` passes `false`. Update `ChannelCapabilitiesTableTests.cs:119-121` and the other direct constructions it contains.
2. New `Inbox/ChannelMentionWire.cs` modelled on `Inbox/GroupParticipantWire.cs`: `0:ProviderUserId:string`, `1:Offset:int`, `2:Length:int`, `Create()` factory, `public const int MaxPerMessage = 20; public const int MaxProviderUserIdLength = 64;`.
3. `SendChannelMessage`: `[SerializeOrder(5)] public ChannelMentionWire[] Mentions { get; set; } = [];` (property initializer is a wire default, not an optional parameter). `Validate` rejects `!WireBounds.Within(Mentions, MaxPerMessage)`, a `null` element, or `ProviderUserId.Length > MaxProviderUserIdLength`.
4. Golden manifests (same PR): the `0x4014` line gains `| 5:Mentions:ChannelMentionWire[]` (`wire-manifest.v1.txt:140`); `wire-dto-manifest.v1.txt` gains `Nx.Contracts.Omnichannel.ChannelMentionWire | 0:ProviderUserId:String | 1:Offset:Int32 | 2:Length:Int32` (format as `:27`).
5. Tests: `ChannelCapabilitiesTableTests`: `ZaloRow_Mentions_IsTrue`, `FacebookRow_Mentions_IsFalse`, `UnsupportedKind_Mentions_IsFalse`. `ChannelMentionContractTests`: `ChannelMentionWire_RoundTripsThroughTheFormatter`, `SendChannelMessage_Mentions_RoundTripsAndEmptyByDefault`, `Validate_RejectsMoreThanMaxMentions`, `Validate_AcceptsExactlyMaxMentions`, `Validate_RejectsAnOverlongProviderUserId`, `Validate_RejectsANullElement`.

### 2. Domain + command + ports (all new members required)
1. `Nx.Domain/Omnichannel/ChannelMention.cs`: `public sealed record ChannelMention(string ProviderUserId, int Offset, int Length);`.
2. `OutboundMentionRules` (pure): `MaxPerMessage = 20`, `MaxProviderUserIdLength = 64`, `IsWellFormed(string body, IReadOnlyList<ChannelMention> mentions)` true only when count in `1..20`; each id non-empty, ≤64, no whitespace/control chars, not `"-1"`; `Offset >= 0`, `Length >= 2`, `(long)Offset + Length <= body.Length`, `body[Offset] == '@'`; spans do not overlap (sort a copy by `Offset`). No `@all` helper.
3. `SendChannelMessageCommand`: required trailing positional `IReadOnlyList<ChannelMention> Mentions`. Update **every** construction: mapper and the five test files (pass `[]`).
4. `IOutboundMessageStore.AppendOutboundMessageAsync`: required `IReadOnlyList<ChannelMention> mentions` placed after `splitCaption` and before `ct`; update `PostgresOutboundMessageStore`, `InMemoryOmnichannelStore` and **every** test call site listed *(mechanical)* (pass `[]`). `AppendInternalNoteAsync` is unchanged (notes carry no mentions).
5. `IGroupParticipantStore`: add `Task<IReadOnlyList<string>> FilterKnownSendersAsync(OrganizationId organizationId, Guid conversationId, IReadOnlyList<string> providerUserIds, CancellationToken ct);` (same predicates as `ListAsync`: group kind, inbound, non-null id and name). Implement in `PostgresGroupParticipantStore` and `InMemoryGroupParticipantStore`.
6. `OutboundMessageService`: new **required** constructor parameter `IGroupParticipantStore participants` (last; `ArgumentNullException.ThrowIfNull`); update `OmnichannelComposition.cs:118-128` (`stores.GroupParticipants`), `OmnichannelServiceComposer.cs:40` and both `OmnichannelServiceTests.cs:1059-1065` constructions (add a "null participants" `Assert.Throws<ArgumentNullException>` case too).

### 3. Validation in `SendChannelMessageAsync` (before the claim, after the `AcceptsAgentOutbound` check)
When `command.Mentions.Count > 0`, return `Failed(OpStatus.Invalid)` unless all hold: (1) `ChannelCapabilitiesTable.For(account.Kind).Mentions`; (2) `conversation.Kind` is a group; (3) no attachment and no quote; (4) `command.Body` equals its trimmed form; (5) `OutboundMentionRules.IsWellFormed(body, mentions)`; (6) `participants.FilterKnownSendersAsync(org, conversation.Id, distinctIds, ct)` returns every distinct id (stranger, other conversation, other organization, erased sender ⇒ `Invalid`, never say which). Pass `command.Mentions` to the store (an empty list for every non-mention send). `OmnichannelWireMapper.ToSendChannelMessageCommand` maps `packet.Mentions` (null-safe) to `ChannelMention` (empty array ⇒ empty list). **No change to how `@all` text is handled.**

### 4. Storage (`0029`, hand-written SQL)
1. `0029_outbound_message_mention.sql`: `omni_message_mention (organization_id uuid NOT NULL, conversation_id uuid NOT NULL, seq bigint NOT NULL, ordinal smallint NOT NULL, provider_user_id text NOT NULL, offset_chars integer NOT NULL, length_chars integer NOT NULL, PRIMARY KEY (organization_id, conversation_id, seq, ordinal), FOREIGN KEY (organization_id, conversation_id, seq) REFERENCES omni_message (organization_id, conversation_id, seq), CHECK (offset_chars >= 0), CHECK (length_chars >= 2))`, `ENABLE`+`FORCE ROW LEVEL SECURITY`, policy `nx_omni_message_mention_organization_isolation` (pattern of `0026`), `GRANT SELECT, INSERT, UPDATE ON omni_message_mention TO nx_app` (UPDATE is for erasure). Never write "participant" on a `CREATE/ALTER TABLE` line. Add `0029` to both migration-list tests.
2. `OmnichannelSql.InsertOutboundMention`; `GroupParticipantSql.FilterKnownSenders` (`m.organization_id = $1 AND c.organization_id = $1`, `m.sender_provider_user_id = ANY($3)`, `SELECT DISTINCT`). `PostgresOutboundMessageStore` inserts one row per mention (ordinal = list index) only when `created` is true, same transaction, before commit.
3. `InMemoryOmnichannelStore` keeps mentions per message, only for newly created messages, and exposes them to tests through a read-only accessor (e.g. `MentionsOf(Guid messageId)`).

### 5. PDP: erasure and export
1. `DataSubjectSql.GroupSender.cs`: add `GroupMentionAnonymiseBatch` (`$1` org, `$2` channel account, `$3` provider user id, `$4` pseudonym, `$5` batch): select victim keys `(conversation_id, seq, ordinal)` from `omni_message_mention mn JOIN omni_conversation c` with `mn.organization_id = $1 AND c.organization_id = $1 AND c.channel_account_id = $2 AND c.kind = {ChannelConversationKindGroup} AND mn.provider_user_id = $3 ... LIMIT $5 FOR UPDATE OF mn`, then `UPDATE omni_message_mention SET provider_user_id = $4`; changed rows stop matching `$3`, so it is idempotent and resumable. And `GroupMentionList` (`$1..$3` as above, keyset `(mn.message id, ordinal) > ($4, $5)` ordered, `LIMIT $6`) selecting message id, conversation id, seq, ordinal, offset, length (never the provider id of other people, never body).
2. `IDataSubjectErasureStore.AnonymiseGroupMentionBatchAsync(organizationId, channelAccountId, providerUserId, pseudonym, limit, ct)` → `PostgresDataSubjectErasureStore` (mirror `:211-224`) → `InMemoryDataSubjectStore`. `DataSubjectErasureRunner.RunGroupSenderAsync`: inside the same phase-`< 1` block, after the message loop and with the **same** `pseudonym`, loop `AnonymiseGroupMentionBatchAsync` until `changed < BatchSize`; advance the phase only after both loops.
3. Export: `DataSubjectExportGroupMention(Guid MessageId, Guid ConversationId, long Seq, short Ordinal, int Offset, int Length)` in `DataSubjectExportRows.cs`; `IDataSubjectExportReader.ListGroupMentionsAsync(...)` → Postgres + `InMemoryDataSubjectStore`; `GroupSenderExportWriter` writes `mentions.json` (paged like attachments, ids/offsets only) and a `mentions` section (`count`, `complete`) in `manifest.json`.
4. Tests: `GroupSenderMentionDataSubjectTests` (in-memory): `Erasure_PseudonymisesMentionIdsWithTheSamePseudonymAsTheMessages`, `Erasure_LeavesMentionsOfOtherUsersAndOtherAccountsUntouched`, `Erasure_MentionsLoopRunsBeforeThePhaseAdvances`, `Erasure_IsResumableAfterAMentionBatchFault`, `Export_ListsMentionsOfTheSubjectWithoutBodyOrOtherIds`. Extend `DataSubjectErasureRunnerTests` and `DataSubjectExportBuilderTests` only where an existing fake/expectation needs the new method/section. `PostgresGroupSenderDataSubjectIntegrationTests`: mention rows are rewritten for the subject, not for another organization (RLS), idempotent on a second run (built only; runs in CI).

### 6. Server tests
- `OutboundMentionRulesTests`: `IsWellFormed_AcceptsASingleAtNameSpan`, `..._RejectsEmptyList`, `..._RejectsMoreThanMax`, `..._RejectsOffsetPastTheBody`, `..._RejectsSpanNotStartingWithAt`, `..._RejectsLengthBelowTwo`, `..._RejectsOverlappingSpans`, `..._RejectsMinusOneAndWhitespaceIds`, `..._RejectsIntegerOverflowOffsets`, `..._CountsVietnameseTextInUtf16Units`.
- `OmnichannelOutboundMentionServiceTests` (copy the `CreateAsync`/`Handle`/seed helpers of `OmnichannelGroupOutboundRefusalTests.cs`; seed inbound group messages with sender id and name): `Send_MentionOfAKnownSender_ReturnsOk_AndStoresTheMention`, `Send_MentionOfAStranger_ReturnsInvalid_NoJob_NoClaim`, `Send_MentionOfASenderOfAnotherConversationOrOrganization_ReturnsInvalid`, `Send_MentionOfAnErasedSender_ReturnsInvalid`, `Send_MentionsInADirectConversation_ReturnsInvalid`, `Send_MentionsOnAFacebookConversation_ReturnsInvalid`, `Send_MentionsWithAnAttachmentOrAQuote_ReturnsInvalid`, `Send_MentionsWithAnUntrimmedBody_ReturnsInvalid`, `Send_RetryWithTheSameClientMessageId_DoesNotDuplicateMentions`, `Send_WithoutMentions_BehavesExactlyAsBefore`.
- `OmnichannelOutboundMentionWireMapperTests`: `ToSendChannelMessageCommand_MapsMentions`, `..._EmptyMentionsMapToAnEmptyList`.
- `PostgresOutboundMentionIntegrationTests` (`[Trait("Category","Integration")]`, fixture of `PostgresGroupParticipantStoreIntegrationTests.cs`): rows written in the message transaction; another organization's session sees none; `FilterKnownSendersAsync` excludes an anonymised sender and a non-group conversation.
- `OutboundMentionStructureTests` (structural, no line counts): `OnlyTheZaloRowAdvertisesMentions`; `MentionValidationRunsBeforeTheClaim` (text order of `OutboundMentionRules.IsWellFormed` before `ConversationClaim` in `OutboundMessageService.cs`); `MentionTableIsOrganizationIsolated` (0029 has `FORCE ROW LEVEL SECURITY` and an `organization_id` policy and is the only script creating `omni_message_mention`); `MentionErasureSqlIsOrganizationAccountAndGroupScoped_AndNeverTouchesBodies` (every `GroupMention*` constant contains `mn.organization_id = $1`, `c.organization_id = $1`, `c.channel_account_id = $2`, `c.kind = 1`, `mn.provider_user_id = $3`; the anonymise one contains no `body`/`DELETE`); `NoPlatformMentionTypeIsNamedInServerContractsClientOrUi` (no `ZaloMention`/`MentionAllUid`/`mentionInfo` token under `contracts/`, `server/`, `client/`, `ui/`, `app/`, `wasm/`).

## Constraints

- Skills: `do-not-do`, `csharp-aot`, `omnichannel`, `chat-domain`, `identity-and-deployment` (every query `organization_id = $1`, forced RLS, fail-closed; PDP), `nalix-core`, `testing`, `review-gates`.
- AOT: 2-line PPN Systems Apache-2.0 header, explicit types (no `var`), `this.` on instance members, hand-written Npgsql, no `System.Security.Cryptography` in `server/`.
- **Plausible wrong fixes:** accepting any id the client sends (an agent could notify any Zalo user); validating against `ListAsync` (capped at 200); giving new members default values to avoid editing call sites; naming the erasure constants `GroupSender*` (breaks the existing structural guard) or putting `body` handling in them; storing mentions as one serialized text column; trusting offsets after a server trim (hence rule 4).
- Stay strictly inside Declared paths; anything else is a `blocked` issue, not an ad-hoc change.

## Definition of done

- [ ] `ChannelCapabilitiesTable.For(ChannelKind.ZaloPersonal).Mentions == true` and `For(ChannelKind.FacebookPage).Mentions == false`.
- [ ] `0x4014` golden line ends with `5:Mentions:ChannelMentionWire[]`; `WireProtocol.Version` unchanged; no new opcode.
- [ ] A Zalo group send with a mention of a known sender returns `OpStatus.Ok` and persists one `omni_message_mention` row per mention in the message transaction; a stranger id returns `OpStatus.Invalid` with no job, no row and no claim.
- [ ] Mentions on a direct conversation, a Facebook conversation, with an attachment, with a quote, or with an untrimmed body each return `OpStatus.Invalid`; a send without mentions behaves as before (`@all` text is accepted exactly as on master).
- [ ] After a group-sender erasure the subject's id no longer appears in `omni_message.sender_provider_user_id` **or** `omni_message_mention.provider_user_id` (both hold the same pseudonym); a group-sender export contains `mentions.json` and a `mentions` manifest section.
- [ ] `0029_outbound_message_mention.sql` is the only migration added; `0001`–`0028` byte-identical; both migration-list tests include it.
- [ ] No new member of any type introduced by this prompt has a default value, and every construction/call/fake site compiles (`dotnet build` of every project below).
- [ ] Every Verification command exits `0` with `0 Warning(s), 0 Error(s)`; Testcontainers classes built, not run (stated in the PR body).

## Verification

```pwsh
# Run sequentially — never run dotnet build/test in parallel, and target .csproj directly:
dotnet build contracts/Nx.Contracts.Omnichannel/Nx.Contracts.Omnichannel.csproj -c Release
dotnet build server/Nx.Host/Nx.Host.csproj -c Release
dotnet test tests/contracts/Nx.Contracts.Tests/Nx.Contracts.Tests.csproj -c Release --verbosity minimal
dotnet test tests/server/Nx.Application.Tests/Nx.Application.Tests.csproj -c Release --verbosity minimal --filter "Category!=Integration"
dotnet test tests/server/Nx.Host.Tests/Nx.Host.Tests.csproj -c Release --verbosity minimal --filter "Category!=Integration"
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
```

## Notes for the owner (not tasks)

- **Existing `@All` hazard, left unchanged here:** Zalo.Net's `BuildMentionInfoJson` auto-adds a mention-all when the text contains `@All` (case-insensitive) and no explicit mentions are passed (`src/Zalo.Net/Endpoints/MessageApis.cs:166-180`). Nx passes none today, so an agent typing `@all` in a Zalo group already notifies everyone. This prompt does not touch it; the owner may want a separate decision (for example refusing or neutralising the token).
- Stored mention ids are pseudonymous provider ids plus offsets (no names, no text) and are erased/exported with the group sender (Task 5).

## Out of scope

- Zalo connector send, `IOutboundJobStore.GetOutboundMentionsAsync`, `IZaloSessionApi.SendMentionTextAsync`, the client socket parameter and `ChatMessageSendService` (338); composer picker (339).
- Any `@all` behaviour, mentions on direct/Facebook/quote/attachment sends, mentioning someone who has not written in the group, rendering mentions in the timeline, any Zalo.Net change, and any file owned by prompt 337.
