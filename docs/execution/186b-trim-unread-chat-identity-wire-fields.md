# 186b — Trim Chat and Identity wire fields that no client reads

> **Coordinator decisions (binding):**
> - KEEP `SignInWithPasswordReply.HomeNodeWebSocketUrl` (SaaS node-sharding seam). Trim the other listed fields.
> - Starts only after 188 is merged (shared data-subject files); WireProtocol.Version stays 1; golden manifests updated in the same PR.
> - Never rebase: wherever this prompt says "rebase", merge origin/master instead. Re-measure line counts on current master (183 and possibly 182 have merged).
> - Never raise a budget (new or lowered budgets are fine); never write the abbreviation "Org"; no `Nx` type prefix.


> **Type:** refactor
> **Scope:** `shared: wire contracts / Chat + Identity` — `contracts/Nx.Contracts.Chat`, `contracts/Nx.Contracts.Identity` (9 fields removed, 0 packets removed), `server/Nx.Handlers` wire mapping, one `server/Nx.Abstractions`/`Nx.Application` property, `client/Nx.Socket` snapshot mapping, `app`/`wasm` compile fixes, tests, golden manifests.
> **Depends on:** none for correctness. Written to run **in parallel with 186** (Omnichannel contracts only); both edit `wire-manifest.v1.txt`, `wire-dto-manifest.v1.txt`, `ProtocolContractGuardTests.cs` in different regions, so whichever merges second rebases (mechanical). Does not need 182/183/185 merged: it touches none of their files (see Constraints), but `tests/app/Nx.UI.Tests/ChatReactionSessionServiceTests.cs` is adjacent to 182, so rebase if 182 landed first.
> **Branch:** `refactor/186b-trim-unread-chat-identity-wire-fields`
> **Migration:** none (no DB column dropped; `organization.home_websocket_url` and `data_subject_request` columns stay). **Contracts / wire:** yes, deliberate breaking change (owner policy 2026-12-19; `WireProtocol.Version` stays `1`). **New packages:** none.
> **Declared paths:**
> - `contracts/Nx.Contracts.Chat/{S2C/OpenRoomReply.cs,S2C/SyncRoomReply.cs,RoomSummaryWire.cs,RoomMemberWire.cs,RoomBoardItemWire.cs}`
> - `contracts/Nx.Contracts.Identity/{S2C/SignInWithPasswordReply.cs,OrganizationRoleDefinitionWire.cs,DataSubjectRequestWire.cs}`
> - `server/Nx.Handlers/Chat/ChatHandlers.cs`
> - `server/Nx.Handlers/Identity/{IdentityHandlers,DataSubjectHandlers}.cs`
> - `server/Nx.Handlers/Internal/{ChatWireMapper,IdentityWireMapper}.cs`
> - `server/Nx.Abstractions/Identity/SignInWithPasswordOutcome.cs`
> - `server/Nx.Application/Identity/IdentitySessionService.cs`
> - `client/Nx.Socket/Session/{SocketSession.Chat,SocketSession.ChatManagement,SocketSession.Identity}.cs`
> - `client/Nx.Socket/Chat/{OpenRoomOutcome,SyncRoomOutcome,ChatRoomSummarySnapshot,RoomMemberSnapshot,RoomBoardItemSnapshot}.cs`
> - `client/Nx.Socket/Identity/{SignInWithPasswordOutcome,DataSubjectRequestSnapshot}.cs`
> - `app/Nx.Shell/Services/{WorkspaceModelMapper,SocketWorkspaceSession}.cs` and `app/Nx.Shell/Services/SocketSessionTransport.cs` (compile fixes for removed snapshot members only; no new members, no new partial)
> - `tests/contracts/Nx.Contracts.Tests/{wire-manifest.v1.txt,wire-dto-manifest.v1.txt,ProtocolContractGuardTests.cs,WireNamingConventionTests.cs}`
> - `tests/server/Nx.Host.Tests/{ChatWebSocketIntegrationTests,StandaloneAuthWebSocketIntegrationTests}.cs` (only if they assert a removed field; `grep` first)
> - `tests/client/Nx.Socket.Tests/**`, `tests/app/Nx.UI.Tests/{SocketWorkspaceDeltaSyncTests,ChatReactionSessionServiceTests,RoomListPushServiceTests,WorkspaceModelMapperMuteTests,SocketWorkspaceRoomPreferencesPushTests,SocketWorkspaceConnectionTests}.cs`, `tests/wasm/Nx.Web.Tests/{PrivacyNoticeGateTests,AdminSessionTests}.cs` (constructor-argument fixes only)

## Context

Same audit as 186, Chat/Identity half. The server fills, the client socket layer copies into a snapshot, and then no `ui/`, `app/` or `wasm/` code reads the value. Removing them shrinks every reply and removes data the client never needs (`RequestedBy`, failure codes, member join time). Only fields whose removal stays inside contracts + wire mapper + client mapping are in this prompt; fields whose removal ripples through the realtime-notifier signature and ~40 server tests are deferred (Out of scope). No packet is deleted or merged here: `GetRoomHistoryReply`/`SyncRoomReply`/`ReadOverseeRoomHistoryReply` look identical after the `HeadSeq` removal but each must keep its own `request opcode + 1` reply (`nalix-core` opcode rule, asserted by `ChatOverseeContractTests.cs:29`), so merging them was rejected.

## Findings

Verified on `origin/master` @ `8fc28717`; "unread" = `grep -rnE "\bName\b" ui app wasm` shows no consumer other than the snapshot constructor mapping.

| Field | Server fill | Client copy | Evidence it is unread |
|:--|:--|:--|:--|
| `SignInWithPasswordReply.HomeNodeWebSocketUrl` (field 5) | `IdentityHandlers.cs:138` from `SignInWithPasswordOutcome.HomeWebSocketUrl` (`IdentitySessionService.cs:196`) | `SignInWithPasswordOutcome.cs:26`, `SocketSession.Identity.cs:55` | 0 hits in `ui app wasm`; sharded-node redirect is not implemented client-side |
| `OpenRoomReply.Created` (field 3) | `ChatHandlers.cs:350,366` | `SocketSession.Chat.cs:37,69` → `OpenRoomOutcome.Created` | `SocketWorkspaceSession.cs:400-440` reads only `RoomId`, `Kind`, `LastSeq`, `IsOk`; only test `ChatWebSocketIntegrationTests.cs:295` asserts it |
| `OpenRoomReply.MetadataVersion` (field 5) | `ChatHandlers.cs:352,368` | `SocketSession.Chat.cs:39,71` | 0 hits in `ui app wasm` |
| `RoomSummaryWire.MetadataVersion` (field 6) | `ChatWireMapper.cs:118` | `SocketSession.Chat.cs:474` → `ChatRoomSummarySnapshot.MetadataVersion` | 0 hits in `ui app wasm`; `WorkspaceModelMapper` never maps it |
| `SyncRoomReply.HeadSeq` (field 2) | `ChatHandlers.cs:~284` | `SocketSession.Chat.cs:223` → `SyncRoomOutcome.HeadSeq` | `SocketWorkspaceSession.cs:261` comment: cursor is max received `mod_seq`, "never HeadSeq"; `ChatWebSocketIntegrationTests.cs:409` is the only reader |
| `RoomMemberWire.JoinedAtUnixMs` (field 4) | `ChatWireMapper.cs:302` | `SocketSession.ChatManagement.cs:47` | 0 hits in `ui app wasm` |
| `RoomBoardItemWire.AuthorMemberId` (field 2) | `ChatWireMapper.cs:314` | `SocketSession.ChatManagement.cs:319` | 0 hits; `AuthorName` (field 3) is what the board shows |
| `OrganizationRoleDefinitionWire.AuthorityTier` (field 4) | `IdentityWireMapper.cs:70` | `SocketSession.Identity.cs:266` (clone only) | 0 hits in `ui app wasm`; also the only `PermissionLevel` use in `contracts/` (`OrganizationRoleDefinitionWire.cs:38`) |
| `DataSubjectRequestWire.SubjectContactId` (4), `RequestedBy` (5), `CompletedAtUnixMs` (8), `FailureCode` (11) | `DataSubjectHandlers.cs:139,140,143,146` | `SocketSession.Identity.cs:485,486,489,492` → `DataSubjectRequestSnapshot` | 0 hits in `wasm/Nx.Web*`; `DataRequests.razor`/`DataRequestsScreen.cs` read only `Kind, Status, SubjectMemberId, RequestedAtUnixMs, DueAtUnixMs, ExpiresAtUnixMs, ResultSizeBytes, IsOverdue` |

- Suspected: after removing `AuthorityTier`, `Nx.Contracts.Identity.csproj` may no longer need `Nalix.Abstractions` (`:5`). Check `git grep -n "using Nalix.Abstractions" contracts/Nx.Contracts.Identity`; remove the `PackageReference` only if nothing else in the project compiles against it (packets use `Nalix.Codec`/`IPacket`; if `IPacket` lives in `Nalix.Abstractions`, keep it).

## Tasks

1. **Contracts** (renumber `[SerializeOrder]` contiguously from 0 after each removal; the guard `AllPackets_HaveUniqueStaticOpCodesAndContiguousExplicitSerializeOrders` enforces it):
   - `S2C/OpenRoomReply`: `Status, RoomId, Kind, LastSeq` (was `Status, RoomId, Kind, Created, LastSeq, MetadataVersion`).
   - `S2C/SyncRoomReply`: `Status, RoomId, HasMore, Messages`.
   - `RoomSummaryWire`: remove field 6 `MetadataVersion` (24 fields remain, order shifts down by one from `MemberCount` on).
   - `RoomMemberWire`: `MemberId, DisplayName, Role, AvatarObjectId`.
   - `RoomBoardItemWire`: remove `AuthorMemberId`.
   - `S2C/SignInWithPasswordReply`: remove `HomeNodeWebSocketUrl`.
   - `OrganizationRoleDefinitionWire`: remove `AuthorityTier` (and the now-unused `using Nalix.Abstractions.Security`).
   - `DataSubjectRequestWire`: `RequestId, Kind, Status, SubjectMemberId, RequestedAtUnixMs, DueAtUnixMs, ExpiresAtUnixMs, ResultSizeBytes, IsOverdue`.
2. **Server mapping.** `ChatHandlers.cs:350-352,366-368` drop `Created`/`MetadataVersion` assignments in `SendOpenRoomErrorAsync` and `SendOpenRoomResultAsync`; drop the `HeadSeq` assignment in the `SyncRoom` reply lambda (`:~284`); `ChatWireMapper.cs:118,302,314`; `IdentityHandlers.cs:138`; `IdentityWireMapper.cs:70`; `DataSubjectHandlers.cs:139,140,143,146`. Remove `SignInWithPasswordOutcome.HomeWebSocketUrl` (`server/Nx.Abstractions/Identity/SignInWithPasswordOutcome.cs:61`) and its assignment at `IdentitySessionService.cs:196`; leave `OrganizationRecord.HomeWebSocketUrl` and the DB column (owner may wire sharding later; list in PR description). Do not change `OpenRoomResult`, `RoomSummaryRecord`, `RoomRecord`, notifier signatures or any `*.Domain` type.
3. **Client** (`client/Nx.Socket`): remove the same members from `OpenRoomOutcome` (`Created`, `MetadataVersion`), `SyncRoomOutcome` (`HeadSeq`), `ChatRoomSummarySnapshot` (`MetadataVersion`), `RoomMemberSnapshot` (`JoinedAtUnixMs`), `RoomBoardItemSnapshot` (`AuthorMemberId`), `SignInWithPasswordOutcome` (`HomeNodeWebSocketUrl`), `DataSubjectRequestSnapshot` (`SubjectContactId, RequestedBy, CompletedAtUnixMs, FailureCode`), and from the mapping at `SocketSession.Chat.cs:33-39,65-71,193-215,220-225,474`, `SocketSession.ChatManagement.cs:38-47,264-320`, `SocketSession.Identity.cs:44-56,253-270,476-495`. `ChatRoomListPush.MetadataVersion` and `RoomListChangedEvent.MetadataVersion` stay (Out of scope). `OrganizationRoleDefinitionWire.AuthorityTier` clone at `SocketSession.Identity.cs:266` goes.
4. **App/wasm compile fixes.** Run `dotnet build` on `app/Nx.Shell` and `wasm/Nx.Web`; fix only constructor calls and removed-member reads (expected: none or one line in `SocketWorkspaceSession.cs` for `OpenRoomOutcome`). Do not add members, files or partials to `WorkspaceViewModel`/`SocketWorkspaceSession`.
5. **Golden manifests** (`tests/contracts/Nx.Contracts.Tests/`), edited by hand and diffed against `WireManifestGoldenTests`/`WireDtoManifestGoldenTests`:
   - `wire-manifest.v1.txt`: `0x2001` → `OpenRoomReply | 0:Status:OpStatus | 1:RoomId:Guid | 2:Kind:RoomKind | 3:LastSeq:Int64`; `0x2023` → `SyncRoomReply | 0:Status:OpStatus | 1:RoomId:Guid | 2:HasMore:Boolean | 3:Messages:MessageWire[]`; `0x100B` → `SignInWithPasswordReply | 0:Status | 1:Failure | 2:SessionToken | 3:Principal | 4:MustChangePassword` (drop field 5).
   - `wire-dto-manifest.v1.txt`: `RoomSummaryWire` (24 fields, no `MetadataVersion`), `RoomMemberWire` (4), `RoomBoardItemWire` (no `AuthorMemberId`, fields renumbered 0-8), `OrganizationRoleDefinitionWire` (`0:RoleId | 1:Slug | 2:DisplayName | 3:Priority | 4:IsSystem | 5:Permissions | 6:Inherits`), `DataSubjectRequestWire` (9 fields above).
   - `c2s-bounds.v1.txt`: unchanged (no C2S touched); the file must still pass `C2SBoundsTests`.
6. **Tests.** `ProtocolContractGuardTests.cs`: `:182,195` (`HomeNodeWebSocketUrl` round trip → delete the two lines and the "AndHomeNode" suffix in the test name `SignInWithPasswordReply_RoundTrip_PreservesPrincipalAndHomeNode`), `:534-538` (`MetadataVersion`, `Created`), `:603,686` (`MetadataVersion = 1` on `RoomSummaryWire`), `:645-650` (`HeadSeq`), any `RoomMemberWire.JoinedAtUnixMs`/`RoomBoardItemWire.AuthorMemberId`/`AuthorityTier`/`DataSubjectRequestWire` initialisers. `ChatWebSocketIntegrationTests.cs:295,409`: delete the `dm.Created` and `delta.HeadSeq` assertions (they cover removed fields; the surrounding behaviour assertions stay). Add to `WireNamingConventionTests.cs` `RemovedUnreadFields_StayRemoved` using the existing `Collect(offenders, typeName, forbiddenMembers)` helper for: `OpenRoomReply` {`Created`,`MetadataVersion`}, `SyncRoomReply` {`HeadSeq`}, `SignInWithPasswordReply` {`HomeNodeWebSocketUrl`}, `DataSubjectRequestWire` {`SubjectContactId`,`RequestedBy`,`CompletedAtUnixMs`,`FailureCode`}; for DTOs (not packets) use `ContractReflection.GetWireDtos()` the way `RetiredChatWireMemberNames_StayRetired` does for `RoomSummaryWire.MetadataVersion`, `RoomMemberWire.JoinedAtUnixMs`, `RoomBoardItemWire.AuthorMemberId`, `OrganizationRoleDefinitionWire.AuthorityTier`. Fix the app/client/wasm test constructors listed in Declared paths.

## Constraints

- Skills: `nalix-core` (positional codec, contiguous `SerializeOrder`, wire shapes change with all consumers in one PR), `chat-domain`, `identity-and-deployment`, `csharp-aot` (2-line PPN Systems Apache-2.0 header, explicit types, `this.`), `testing`, `review-gates`, `do-not-do`. Never abbreviate "Organization".
- Plausible wrong fix 1: removing the server-side domain property too (`RoomRecord.MetadataVersion`, `RoomSummaryRecord.MetadataVersion`, `OpenRoomResult.MetadataVersion`). They feed `PublishRoomListChangedAsync(... metadataVersion ...)` (`IChatRealtimeNotifier.cs`, `RoomLifecycleService.cs:150-171,281-294`), so they stay.
- Plausible wrong fix 2: dropping `AuditEntryWire.TargetKind/TargetId/ActorDisplayName`, `GetRoomReadStatesReply.IsAggregate`, `SetOrganizationUnitMembersReply.Added/Removed` or `RoomSummaryWire.UnreadCountCapped/AllMentionCountCapped` because a grep looks thin: all are read (`Audit.razor:68`, `RoomReadReceiptSummary.cs:14`, `OrganizationUnitMembersScreen.cs:69`, `WorkspaceModelMapper.cs:171-172`), or are asserted by tests owned by 182 (`ChatOverseeWebSocketIntegrationTests.cs:226`).
- Plausible wrong fix 3: merging the three identical history-style replies into one shared reply opcode. Rejected (reply opcode must be request + 1).
- Do not touch: 182 files (`ChatReactions*`, `ComposerLimits*`, `ClientGuardCoverageTests`, `TagSessionService`, `ChannelContactMergeService`, oversee/search stores and their tests), 183 files, 185 files (`SystemRoleCatalog`, `IdentitySql`, role tests), `MutationResult` (frozen), `server/Nx.Infrastructure/Migrations/**`, `tests/architecture/**` budgets (only lowering allowed), `Directory.Packages.props`.
- Stay strictly inside `Declared paths`; any other required edit is a blocker issue.

## Definition of done

- [ ] `wire-manifest.v1.txt` line `0x2001` equals `Nx.Contracts.Chat.S2C.OpenRoomReply | 0:Status:OpStatus | 1:RoomId:Guid | 2:Kind:RoomKind | 3:LastSeq:Int64`; `0x2023` equals the `SyncRoomReply` line in Task 5; `0x100B` has no `HomeNodeWebSocketUrl`.
- [ ] `wire-dto-manifest.v1.txt` shows the five DTO lines from Task 5 and no `MetadataVersion`, `JoinedAtUnixMs`, `AuthorMemberId`, `AuthorityTier`, `SubjectContactId`, `RequestedBy`, `CompletedAtUnixMs`, `FailureCode` anywhere.
- [ ] `WireNamingConventionTests.RemovedUnreadFields_StayRemoved` passes; `SyncReplies_ExposeBooleanHasMore` still passes unchanged.
- [ ] `WireHandlerParityTests` passes; `GetRoomHistoryReply`, `ReadOverseeRoomHistoryReply`, `SyncRoomReply` still exist with their original opcodes 0x2025, 0x2073, 0x2023.
- [ ] `git grep -nwE "HomeNodeWebSocketUrl|AuthorityTier|JoinedAtUnixMs|AuthorMemberId" -- contracts client app ui wasm tests` returns only `tests/contracts/.../WireNamingConventionTests.cs` and unrelated domain names (`MemberRoleSummary`/`CompiledRole.AuthorityTier` under `server/Nx.Domain` are untouched).
- [ ] `ChatWebSocketIntegrationTests` DM open/sync cases still pass with the two removed assertions only.
- [ ] All Verification commands exit `0` with `0 Warning(s), 0 Error(s)`.

## Verification

```pwsh
# Run sequentially, never in parallel; target .csproj files, never Nx.sln.
dotnet build contracts/Nx.Contracts.Chat/Nx.Contracts.Chat.csproj -c Release
dotnet build contracts/Nx.Contracts.Identity/Nx.Contracts.Identity.csproj -c Release
dotnet build server/Nx.Host/Nx.Host.csproj -c Release
dotnet build client/Nx.Socket/Nx.Socket.csproj -c Release
dotnet build app/Nx.Shell/Nx.Shell.csproj -c Release
dotnet build wasm/Nx.Web/Nx.Web.csproj -c Release
dotnet test tests/contracts/Nx.Contracts.Tests/Nx.Contracts.Tests.csproj -c Release --verbosity minimal
dotnet test tests/server/Nx.Host.Tests/Nx.Host.Tests.csproj -c Release --verbosity minimal
dotnet test tests/client/Nx.Socket.Tests/Nx.Socket.Tests.csproj -c Release --verbosity minimal
dotnet test tests/app/Nx.UI.Tests/Nx.UI.Tests.csproj -c Release --verbosity minimal
dotnet test tests/wasm/Nx.Web.Tests/Nx.Web.Tests.csproj -c Release --verbosity minimal
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
```

## Out of scope

- `RoomListChangedEvent.MetadataVersion` and `MemberPermissionsChangedEvent.PermissionEpoch`: unread by every client, but removal changes `IChatRealtimeNotifier.PublishRoomListChangedAsync` / `ISessionRealtimeControl.NotifyMemberPermissionsChangedAsync` signatures and ripples through about 40 `tests/server/Nx.Application.Tests` files, several owned by 182. Separate prompt after 182 merges.
- `ContactsChangedEvent` (`ChangeKind` and `SubjectId` are both ignored by `ContactSessionService.OnPush`, the event is a pure "resync" signal): removal ripples through `PublishContactsChangedAsync` call sites in `ContactRelationshipService`/`RoomInvitationService` and ~35 tests. Separate prompt.
- `AuditEntryWire.TargetKind/TargetId` (unread by the portal but asserted by `AuditLogWebSocketIntegrationTests` and 182-owned oversee tests).
- `MutationResult.RequestOpCode` (read by dozens of integration assertions; `nalix-core` calls the shape frozen).
- `OrganizationCapabilities` (contract enum that no packet carries any more; only `server/Nx.Domain` and `SystemRoleCatalog` use it), `AuditTargetKind.OmniContact`, `StorageObjectPurpose.OmniMedia`, `OrganizationCapabilities.Omni*` renames: touch 183/185 files; separate prompt after both merge.
- Dead enum values `SessionRevokeReason.RoleChanged`, `ContactsChangeKind.SnapshotChanged`, `PushDevicePlatform.MacOs`/`PushDeviceProvider.Wns` (the last two are valid inputs checked by `PushDeviceService.cs:103-108`, keep).
- Any Omnichannel contract (prompt 186).
