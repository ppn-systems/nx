# 206 — Delete server record fields that production writes but never reads (and the extra query behind one of them)

> **Coordinator decisions (binding):**
> - Nx is in the dev phase: no wire contract changes here (verified: none of the fields below is on the wire), `WireProtocol.Version` stays 1, no golden manifest edit, **no new migration** (every DB column stays; only C# members and one redundant query go).
> - Branch name: `refactor/206-remove-server-dead-record-fields`. Never rebase: merge `origin/master`.
> - The executor has no Docker: run only the `.csproj` commands below that need no Testcontainers; say in the PR body that Docker-backed integration tests (`Postgres*IntegrationTests`, `InboxQueryStoreIntegrationTests`, `FriendRequestRaceIntegrationTests`) were edited but not run locally.
> - Never skip or weaken a test; an assertion may be removed only where it asserts a field this prompt deletes, and the behaviour it protected must stay covered (see task 5).
> - Never write the abbreviation "Org" (write "Organization"). No `Nx` prefix on new C# type names.
> - Out of scope by owner assignment: omnichannel delivery state (`DeliveryState`, `OutboundJobRecord.LastError`, `JobId` result fields) and the agent-availability feature. Do not touch them.

> **Type:** refactor
> **Scope:** `server/Nx.Domain`, `server/Nx.Infrastructure`, `server/Nx.Host/Composition`, `satellites/Nx.Connector.Messenger`, plus the in-memory test doubles and tests that read the deleted members
> **Depends on:** none
> **Declared paths:**
> - `server/Nx.Domain/Chat/RoomInvitationRecord.cs`
> - `server/Nx.Domain/Chat/FriendRequestRecord.cs`
> - `server/Nx.Domain/Chat/RoomRecord.cs`
> - `server/Nx.Infrastructure/Persistence/Chat/PostgresRoomInvitationStore.cs`
> - `server/Nx.Infrastructure/Persistence/Chat/PostgresFriendshipStore.cs`
> - `server/Nx.Infrastructure/Persistence/Chat/ChatDataReaderMapper.cs`
> - `server/Nx.Domain/Identity/DeviceSessionRecord.cs`
> - `server/Nx.Infrastructure/Persistence/Identity/IdentityDataReaderMapper.cs`
> - `server/Nx.Infrastructure/Persistence/Identity/PostgresDeviceSessionStore.cs`
> - `server/Nx.Domain/Identity/DataSubjectRequest.cs`
> - `server/Nx.Infrastructure/Persistence/DataSubjects/PostgresDataSubjectRequestStore.cs`
> - `server/Nx.Domain/Omnichannel/Inbox/ContactProfile.cs`
> - `server/Nx.Infrastructure/Persistence/Omnichannel/PostgresInboxQueryStore.cs`
> - `server/Nx.Infrastructure/Persistence/Omnichannel/InboxQuerySql.cs`
> - `server/Nx.Host/Composition/StorageServices.cs`
> - `server/Nx.Host/Composition/StorageComposition.cs`
> - `satellites/Nx.Connector.Messenger/Graph/MessengerSendModels.cs`
> - `tests/server/Nx.Server.TestDoubles/InMemoryChatStore.cs`
> - `tests/server/Nx.Server.TestDoubles/InMemoryChatStore.Contacts.cs`
> - `tests/server/Nx.Server.TestDoubles/InMemorySendPrecheckStore.cs`
> - `tests/server/Nx.Server.TestDoubles/InMemoryIdentityStore.cs`
> - `tests/server/Nx.Server.TestDoubles/InMemoryDataSubjectStore.cs`
> - `tests/server/Nx.Application.Tests/InboxQueryStoreIntegrationTests.cs`
> - `tests/server/Nx.Application.Tests/SqlTenantIsolationGuardTests.cs`

## Context

Several domain records carry members that production code fills from a database row (or builds) but that no production code ever reads; the only readers are the in-memory test doubles in `tests/server/Nx.Server.TestDoubles` and a few assertions. `RoomInvitationRecord.InviteeId` and `FriendRequestRecord.RecipientId` were the examples that started this sweep. A scripted sweep of `server/`, `satellites/` and `contracts/` (every `{ get; init; }`/`{ get; set; }` member, then every positional record parameter, checked for a `.Member` read anywhere in `server`, `satellites`, `contracts`, `ui`, `client`, `wasm`, `app`) produced the candidates below. Each was then read by hand. Dead members cost real work: `ContactProfile.Identities` makes `GetContactAsync` run a whole extra SQL statement per call, and the doubles mirror fields only because the records expose them. Deleting them also stops the doubles from encoding behaviour (peer lookup, reuse eviction) in records that production never consults.

## Findings

**Delete (verified: written in production, never read in production; no consumer in `ui/`, `client/`, `wasm/`, `app/`, `contracts/`):**

- `RoomInvitationRecord.InviteeId` — declared `server/Nx.Domain/Chat/RoomInvitationRecord.cs:39`, written only by `PostgresRoomInvitationStore.cs:64` (`reader.GetGuid(7)`). The query that fills it is already scoped by the invitee (`ChatSql.Contacts.cs:158` `i.invitee_id = $2`), and the caller already holds `inviteeId` (`PostgresRoomInvitationStore.cs:42`). Readers: only `tests/server/Nx.Server.TestDoubles/InMemoryChatStore.Contacts.cs:278,301,324,347,373`. No test outside the double mentions it. SQL column list stays (ordinals unchanged).
- `FriendRequestRecord.RecipientId` — `FriendRequestRecord.cs:24`, written only by `PostgresFriendshipStore.cs:304`. Production derives `PeerMemberId` from it as a local (`:290-306`), which must stay a local. The tuple element `(bool Cancelled, MemberId RecipientId)` of `IFriendshipStore.CancelFriendRequestAsync` is a different thing and IS read (`ContactRelationshipService.cs:250-257`): keep it. Readers of the record member: only `InMemoryChatStore.Contacts.cs:111,161,162,181,208,248`.
- `RoomRecord.DirectLowMemberId` / `DirectHighMemberId` — `RoomRecord.cs:31,34`, written only by `ChatDataReaderMapper.cs:38-39`. Production resolves a direct room's peer in SQL (`ChatSql.cs:185`, `ChatSql.Send.cs:29`) and finds the room by the `dm_low`/`dm_high` parameters (`ChatSql.cs:67`). Readers: only `InMemoryChatStore.cs:152-153,583`, `InMemorySendPrecheckStore.cs:73`, and the double's own constructor `InMemoryChatStore.cs:165-166`. No test outside doubles mentions them.
- `DeviceSessionRecord.RetiredHash1` and `RetiredHash2` — `DeviceSessionRecord.cs:52,55`, written only by `IdentityDataReaderMapper.cs:122-127`; the rotation shift happens in SQL (`IdentitySql.cs:303-305`); readers: only the double `InMemoryIdentityStore.cs:415-417`. **`RetiredHash3` stays**, but production must read it through the record instead of by raw ordinal: `PostgresDeviceSessionStore.cs:105-109` reads column 10 straight from the reader while the record property sits unused; the double uses the property (`InMemoryIdentityStore.cs:407-409`).
- `DataSubjectRequest.StartedAt` — `DataSubjectRequest.cs:56`, written only by `PostgresDataSubjectRequestStore.cs:320` and the double `InMemoryDataSubjectStore.cs:230`; no reader anywhere (not even tests). The column `started_at` (`DataSubjectSql.cs:13,74`) stays: it is set by the claim statement and kept as an audit timestamp.
- `ContactProfile.Identities` + record `ContactIdentity` — `ContactProfile.cs:15,42`. Production never reads `.Identities` (`OmnichannelWireMapper.ToWire` builds `ContactWire` from id, name, phone, avatar, conversation ids and update time only: `OmnichannelWireMapper.cs:142-160`, `ContactWire.cs:19-45`). Yet `PostgresInboxQueryStore.cs:406-425` runs the extra statement `InboxQuerySql.ListContactIdentities` (`InboxQuerySql.cs:92-98`) on every `GetContactAsync`. Only readers: `InboxQueryStoreIntegrationTests.cs:222,302,320`. The doubles never fill it (`grep Identities tests/server/Nx.Server.TestDoubles` is empty).
- `StorageServices.Signer` — `StorageServices.cs:14`, written once at `StorageComposition.cs:58`; no `.Signer` read exists in `server/` or `tests/` (verified by grep). The signer itself is still passed to the inspector, service and writer at `StorageComposition.cs:35,48,54`.
- `GraphSendResponse.RecipientId` — `MessengerSendModels.cs:64-65`, deserialised from Meta's reply (`MessengerGraphClient.cs:107`) but only `MessageId` is used; no test mentions it. Do NOT touch `GraphSendRequest.Recipient`, `.MessagingType` or `GraphAttachmentPayload.IsReusable`: they are serialised to the Graph API request body (wire to Meta, `[JsonPropertyName]`), so they are consumed by the remote service.

**Keep (verified, with reason; list these in the PR body, change nothing):**

- `ConversationRecord.LastInboundAt` / `WaitingSince` / `EscalationCount` (`ConversationRecord.cs:39,45,51`), `ConversationSummary.HasPhone` / `LastOutboundAt` (`ConversationSummary.cs:34,37`), `ContactProfile.ProviderDisplayName` / `PhoneSource`, `InboundEventRecord.ProviderEventKey`: no production C# read, but they carry SQL-owned state that integration tests assert through the record (`RoutingStoreIntegrationTests.cs:307`, `InboxQueryStoreIntegrationTests.cs:163-171,115-144,197-203`, `OmnichannelMessengerMediaHoldIntegrationTests.cs:82-121`). Deleting them would delete those assertions. `WaitingSince`/`EscalationCount` also feed `QueuedConversation`/`EscalationCandidate` (`RoutingRecords.cs:118,124`).
- `PushDeviceRecord.InvalidatedAt` (`PostgresPushDeliveryStore.cs:272`): asserted by `PushDeviceServiceTests.cs:94,131,148`, `PostgresPushDeliveryStoreIntegrationTests.cs:155`, `PushDeviceWebSocketIntegrationTests.cs:151,162` as the observable soft-delete state.
- `RetentionPassResult.{ObjectsDeleted,ObjectsDeferred,AuditRowsDeleted,DeviceSessionsDeleted}` (`RetentionPurgeService.cs:25-31`): the service's public result, asserted in ~15 places and partly logged (`Logging.cs:83`).
- `GraphSendRequest.*`, `IsReusable`: serialised to Meta (see above).
- Out of scope by assignment: `OutboundJobRecord.LastError` (delivery state), `JobId` on `AppendOutboundResult`/`EnqueueActionResult`/`OutboundDispatch`/`QuoteDispatch`/`ActionDispatch`, `AgentAvailabilityChangedEvent.Agent`.

**Suspected / deliberately deferred (do NOT do here; mention in the PR body):**

- `PushDeviceRecord.LastSuccessAt` (`PostgresPushDeliveryStore.cs:271`): no reader at all, and its only writer `IPushDeliveryStore.MarkDeviceSuccessAsync` (`PostgresPushDeliveryStore.cs:178`, `PushSql.cs:97-101`) has no production caller (only `DeferredSessionAdoptionIntegrationTests.cs:234-300`). Removing the whole path needs a migration and rewrites a Docker-only test: separate prompt.
- `SyncRoomResult.HeadSeq` (`RoomSyncService.cs:137`, `SyncRoomResult.cs:23`): not on the wire (`SyncRoomReply` has no head field, `ChatHandlers.cs:182-190`), yet `PostgresRoomTimelineStore.cs:485-492` runs `ChatSql.GetRoomHeadSeq` as the first statement of every sync. Removing it changes `SyncRoomDeltaAsync`'s tuple shape at ~15 call sites in Docker-only tests (`MessageMutationStoreIntegrationTests.cs:164,183,292` assert `head`): separate prompt.
- `InboundEventRecord.ReceivedAt` (`OmnichannelDataReaderMapper.cs:118`): read only by the double; three Host test files set it. Separate prompt.

## Tasks

1. **Chat records.** Delete `RoomInvitationRecord.InviteeId`, `FriendRequestRecord.RecipientId`, `RoomRecord.DirectLowMemberId`, `RoomRecord.DirectHighMemberId` (with their XML docs). In `PostgresRoomInvitationStore.cs` drop the `InviteeId = ...` line (leave the SQL and the other ordinals untouched). In `PostgresFriendshipStore.cs` keep `recipientId` as a local used for `PeerMemberId` and drop only the `RecipientId =` initialiser. In `ChatDataReaderMapper.ReadRoomAsync` drop the two `Direct*MemberId` initialisers and the now-unused `dmLowGuid`/`dmHighGuid` reads (do not renumber other ordinals; the SQL select list stays).
2. **Make the doubles self-sufficient.** In `InMemoryChatStore.Contacts.cs` keep recipient and invitee in private double-only maps (for example `Dictionary<(OrganizationId, FriendRequestId), MemberId> _friendRequestRecipients` and `Dictionary<(OrganizationId, RoomInvitationId), MemberId> _roomInvitees`), filled where the records are created (`:181`, `:324`) and used at the six and five read sites listed above; behaviour of every double method must stay identical. In `InMemoryChatStore.cs` keep a private `Dictionary<(OrganizationId, RoomId), (MemberId Low, MemberId High)> _directPairs` filled in the direct-room create path (`:152-166`) and used for the existing-room lookup (`:152-153`) and the peer computation (`:583`); expose one `internal`/`public` double method (for example `bool TryGetDirectPeer(OrganizationId, RoomId, MemberId caller, out MemberId peer)`) and use it from `InMemorySendPrecheckStore.cs:73` instead of the record members.
3. **Device sessions.** Delete `DeviceSessionRecord.RetiredHash1` and `RetiredHash2` and their two mapper initialisers (`IdentityDataReaderMapper.cs:122-127`); keep `RetiredHash3` and its initialiser. In `PostgresDeviceSessionStore.cs` replace the raw ordinal read of column 10 (`:105-109`) by `IdentityDataReaderMapper.ReadDeviceSessionAsync(existingReader, ct)` and take `evictedRetired3` from `.RetiredHash3`. In `InMemoryIdentityStore.cs:407-417` keep the shift history in a private double map `Dictionary<(OrganizationId, DeviceSessionId), byte[]?[]>` (three slots, newest first) instead of the removed record members; the record's `RetiredHash3` must still be set so the eviction at `:407-411` and every existing session test behave exactly as before.
4. **Single-field deletions.** Delete `DataSubjectRequest.StartedAt` with the mapper line `PostgresDataSubjectRequestStore.cs:320` and the double initialiser `InMemoryDataSubjectStore.cs:230` (SQL and ordinals untouched). Delete `StorageServices.Signer` and the `Signer = storageSigner,` initialiser at `StorageComposition.cs:58`. Delete `GraphSendResponse.RecipientId` (keep `MessageId`).
5. **Contact identities.** Delete `ContactIdentity` and `ContactProfile.Identities` (`ContactProfile.cs:15,42`), the second statement block in `PostgresInboxQueryStore.GetContactAsync` (`:406-425`), the `identities` initialiser (`:448`) and the constant `InboxQuerySql.ListContactIdentities`. Remove its entry from `SqlTenantIsolationGuardTests.cs:108` (`OmniInboxQueryStatements_AreScopedByOrganization_AndNotAllowlisted`); the other entries stay. In `InboxQueryStoreIntegrationTests.cs` keep the behaviour covered with the existing raw-SQL helper `this.CountAsync`: replace `:222-224` (`Assert.Single(viaStale.Identities)` + two field asserts) with `Assert.Equal(1, await this.CountAsync($"SELECT count(*) FROM omni_channel_identity WHERE organization_id = '{f.Organization.Value}' AND contact_id = '{survivor}' AND channel_account_id = '{f.AccountB}'"))`; replace `:302` and `:320` (`Identities.Count == 2`) with the same kind of `CountAsync` on `omni_channel_identity` for the survivor contact id (`survivor` at `:302`, `a` at `:320`), expecting 2. Keep every other assertion in those tests.
6. Remove `using` directives and private fields that become unused so the build stays warning-free.
7. Verification (below). In the PR body list each deleted member with its reader evidence and each "Keep" item with its reason, as in Findings.

## Constraints

- Follow `do-not-do`, `csharp-aot`, `identity-and-deployment`, `chat-domain`, `omnichannel`, `testing`, `review-gates`. Two-line PPN Systems Apache-2.0 header kept, explicit types (no `var`), `this.` on instance members in new code, no `Nx` type-name prefixes, never "Org". Hand-written SQL and `NpgsqlDataReader` mappers only; no ORM.
- Plausible wrong fix 1: renumbering reader ordinals or editing SELECT column lists to "match" the smaller record. Every ordinal is hand-numbered; a mistake silently reads the wrong column and only a Docker test would catch it. Delete the initialiser only; leave SQL text as is.
- Wrong fix 2: deleting `RetiredHash3` or the `retired_hash_*` columns/SQL: they drive reuse detection (`device_session_token_lookup`, `PostgresDeviceSessionStore.cs:139-146`) and stay.
- Wrong fix 3: adding the deleted data back onto the records "for the doubles". The doubles must carry it privately.
- Wrong fix 4: removing the tuple element `RecipientId` from `CancelFriendRequestAsync` (it is read) or dropping `Recipient`/`MessagingType`/`IsReusable` from the Graph request models (they are sent to Meta).
- No wire contract, opcode, golden manifest, migration or `.csproj` change. If a deletion appears to require one, stop and report a blocker.
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue, not an ad-hoc change.

## Definition of done

- [ ] `git grep -nE "InviteeId|DirectLowMemberId|DirectHighMemberId|RetiredHash1|RetiredHash2|ContactIdentity\b|ListContactIdentities|\.Signer\b|StorageServices.*Signer" -- server satellites tests` prints no member reference to the deleted properties (the string `inviteeId` as a parameter name and `RoomInvitation*` method names may remain).
- [ ] `git grep -nE "RecipientId" -- server tests satellites` prints only the tuple element `(bool Cancelled, MemberId RecipientId)` in `IFriendshipStore.cs`, `PostgresFriendshipStore.cs`, `FriendRequestRaceIntegrationTests.cs` and `InMemoryChatStore.Contacts.cs`, and no `GraphSendResponse` member.
- [ ] `git grep -n "StartedAt" -- server/Nx.Domain/Identity server/Nx.Infrastructure/Persistence/DataSubjects tests/server/Nx.Server.TestDoubles` prints nothing.
- [ ] `PostgresDeviceSessionStore.cs` no longer calls `existingReader.GetFieldValueAsync<byte[]>(10, ...)`; `evictedRetired3` comes from `DeviceSessionRecord.RetiredHash3`.
- [ ] `PostgresInboxQueryStore.GetContactAsync` issues exactly two statements (`GetContact`, `ListContactConversationIds`) instead of three.
- [ ] `git diff --stat` shows no `.sql` migration, no `contracts/` file, no `wire-manifest.v1.txt`, no `.csproj`.
- [ ] `dotnet test tests/server/Nx.Application.Tests/Nx.Application.Tests.csproj --filter "FullyQualifiedName~IdentitySession|FullyQualifiedName~ContactRelationship|FullyQualifiedName~ChatRoom|FullyQualifiedName~DataSubject|FullyQualifiedName~SqlTenantIsolationGuardTests"` passes with the same counts as before the change (non-Docker tests only; Docker tests are CI-run).
- [ ] All Verification build and test commands exit `0` with `0 Warning(s), 0 Error(s)`.

## Verification

```pwsh
# Run sequentially, never in parallel, target .csproj directly:
dotnet build server/Nx.Host/Nx.Host.csproj -c Release
dotnet build satellites/Nx.Connector.Messenger/Nx.Connector.Messenger.csproj -c Release
dotnet build tests/server/Nx.Server.TestDoubles/Nx.Server.TestDoubles.csproj -c Release
dotnet test tests/server/Nx.Application.Tests/Nx.Application.Tests.csproj -c Release --verbosity minimal
dotnet test tests/server/Nx.Host.Tests/Nx.Host.Tests.csproj -c Release --verbosity minimal
dotnet test tests/satellites/Nx.Connector.Messenger.Tests/Nx.Connector.Messenger.Tests.csproj -c Release --verbosity minimal
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
```

Docker-backed tests inside these projects will fail to start locally; that is expected for the executor, CI runs them. Report which tests were skipped for lack of Docker and which ran.

## Out of scope

- `SyncRoomResult.HeadSeq` and the `GetRoomHeadSeq` statement, `PushDeviceRecord.LastSuccessAt` and `MarkDeviceSuccessAsync`, `InboundEventRecord.ReceivedAt` (deferred, see Findings).
- Every "Keep" item above, `OutboundJobRecord.LastError` and other delivery-state members, the agent-availability feature.
- `ui/`, `client/`, `wasm/`, `app/`, `contracts/`, migrations, SQL column lists, `.csproj`, golden manifests, ordinal renumbering.
