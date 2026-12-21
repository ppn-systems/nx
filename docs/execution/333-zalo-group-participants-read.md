# 333 — Zalo group participants (read-only): list the people who have written in a group conversation, end to end (wire, server, socket client, session port)

> **Owner decision (binding, 2026-12-20, `AGENTS.md` / `.agents/skills/omnichannel/SKILL.md` "Zalo feature scope"):** Zalo group chat (receive, reply, see the participants of groups the connected account already belongs to) is allowed; **group administration stays forbidden** (create, rename, add or remove members, kick, change roles, disband). This prompt is **read-only**.
>
> **Coordinator decisions (binding):**
> - Dev phase: wire contracts may change, golden manifests are updated in this PR, `WireProtocol.Version` stays 1.
> - **No migration.** Latest is `0028_channel_friend_request_undo.sql`; this prompt adds **no `0029`** (justified in Findings: the participants are derived from columns migration 0024 already created). Never edit an applied migration.
> - **No connector change.** Zalo.Net 1.1.0 has no API that lists the members of a group (Findings). The connector is deliberately untouched, and a structural test keeps it from growing a per-user profile sweep or any group-administration call.
> - No speculative contracts: the two packets below have their handler **and** their client use in this PR. The panel itself (view model, AXAML, strings) is prompt 335 (see Out of scope).
> - Never write "Org" for Organization; no project names with `Admin`/`Core`; no `Nx` prefix on new C# types; no new `partial` file on `WorkspaceViewModel` or `SocketWorkspaceSession`; **never add or pin a line-count or file-count test**, design is enforced structurally only.
> - Never skip or weaken a test. The executor has no Docker: Testcontainers classes are only built, never run; say so in the PR body.
> - No member name, provider user id or phone in any log line, `NOTIFY` payload, push payload or audit payload.

> **Type:** feat
> **Scope:** `contracts/omnichannel` (two packets, one DTO, one opcode pair), `server` (read port, application method, store, handler, Host wiring), `client/Nx.Socket` (one segregated client interface, one `SocketSession` partial), `app/Nx.Shell` (one stateless service), `ui/Nx.UI.Core` (port, models, one abstract session property), tests. No satellite, no migration, no view model, no AXAML.
> **Depends on:** 313, 317, 318, 319 (all merged: group conversations, sender columns, group erasure/export, client sender display). Independent of in-flight 332: this prompt declares none of 332's files (list in Constraints).
> **Branch:** `feat/333-zalo-group-participants-read`
> **Commit read:** `origin/master` at authoring time. If master moved, re-run each quoted `grep` before editing.
> **Declared paths:**
> - `contracts/Nx.Contracts.Omnichannel/OmnichannelOpCode.cs`
> - `contracts/Nx.Contracts.Omnichannel/C2S/GetGroupParticipants.cs` (new)
> - `contracts/Nx.Contracts.Omnichannel/S2C/GetGroupParticipantsReply.cs` (new)
> - `contracts/Nx.Contracts.Omnichannel/Inbox/GroupParticipantWire.cs` (new)
> - `tests/contracts/Nx.Contracts.Tests/wire-manifest.v1.txt`
> - `tests/contracts/Nx.Contracts.Tests/wire-dto-manifest.v1.txt`
> - `tests/contracts/Nx.Contracts.Tests/GroupParticipantsContractTests.cs` (new)
> - `server/Nx.Domain/Omnichannel/GroupParticipant.cs` (new)
> - `server/Nx.Abstractions/Persistence/Omnichannel/IGroupParticipantStore.cs` (new)
> - `server/Nx.Abstractions/Omnichannel/GroupParticipantsResult.cs` (new)
> - `server/Nx.Abstractions/Omnichannel/IConversationSyncService.cs`
> - `server/Nx.Abstractions/Omnichannel/IOmnichannelService.cs`
> - `server/Nx.Application/Omnichannel/Conversations/ConversationSyncService.cs`
> - `server/Nx.Application/Omnichannel/OmnichannelService.cs`
> - `server/Nx.Infrastructure/Persistence/Omnichannel/GroupParticipantSql.cs` (new)
> - `server/Nx.Infrastructure/Persistence/Omnichannel/PostgresGroupParticipantStore.cs` (new)
> - `server/Nx.Handlers/Omnichannel/OmnichannelGroupParticipantHandlers.cs` (new)
> - `server/Nx.Host/Composition/OmnichannelStores.cs`
> - `server/Nx.Host/Composition/OmnichannelComposition.cs`
> - `server/Nx.Host/Composition/HandlerRegistration.cs`
> - `tests/server/Nx.Server.TestDoubles/InMemoryGroupParticipantStore.cs` (new)
> - `tests/server/Nx.Application.Tests/OmnichannelServiceComposer.cs`
> - `tests/server/Nx.Application.Tests/GroupParticipantsServiceTests.cs` (new)
> - `tests/server/Nx.Application.Tests/PostgresGroupParticipantStoreIntegrationTests.cs` (new, Docker-only)
> - `tests/server/Nx.Host.Tests/OmnichannelGroupParticipantHandlerTests.cs` (new)
> - `tests/server/Nx.Host.Tests/FacebookPageConnectWebSocketIntegrationTests.cs`
> - `tests/server/Nx.Host.Tests/OmnichannelWebSocketIntegrationTests.cs`
> - `tests/server/Nx.Host.Tests/OmnichannelTagsWebSocketIntegrationTests.cs`
> - `tests/server/Nx.Host.Tests/OmnichannelRoutingWebSocketIntegrationTests.cs`
> - `client/Nx.Socket/Abstractions/IGroupParticipantSocketClient.cs` (new)
> - `client/Nx.Socket/Abstractions/ISocketSession.cs`
> - `client/Nx.Socket/Omnichannel/GroupParticipants.cs` (new)
> - `client/Nx.Socket/Session/SocketSession.GroupParticipants.cs` (new)
> - `tests/client/Nx.Socket.Tests/SocketSessionGroupParticipantsTests.cs` (new)
> - `app/Nx.Shell/Services/GroupParticipantSessionService.cs` (new)
> - `app/Nx.Shell/Services/SocketWorkspaceSession.cs`
> - `ui/Nx.UI.Core/Abstractions/IGroupParticipantClient.cs` (new)
> - `ui/Nx.UI.Core/Abstractions/IOmnichannelWorkspaceSession.cs`
> - `ui/Nx.UI.Core/Models/GroupParticipantModels.cs` (new)
> - `ui/Nx.UI.Showcase/ShowcaseWorkspaceSession.Omnichannel.cs`
> - `tests/app/Nx.UI.Tests/SettingsViewModelTests.cs`
> - `tests/app/Nx.UI.Tests/Session/GroupParticipantSessionServiceTests.cs` (new)
> - `tests/architecture/Nx.Architecture.Tests/GroupParticipantsStructureTests.cs` (new)
> - `.agents/skills/identity-and-deployment/reference/vietnam-pdp-compliance.md`

## Context

Since 313/318/319 a Zalo group is one `omni_conversation` row with `kind = 1` and a `group_member_count`, and every inbound group message stores its author in `omni_message.sender_provider_user_id` and `sender_display_name`. The client shows the sender name per message and the member count, but an agent cannot see who is in the group. The owner opened "see the participants" (read-only). This prompt adds `GetGroupParticipants` (`0x4080`) / `GetGroupParticipantsReply` (`0x4081`), implemented end to end up to the session port the next prompt's panel consumes.

**Design decision, justified.** The topic asked for the connector to fetch the member list. It cannot: Zalo.Net 1.1.0 exposes no member-listing call (Findings), and Nx may not patch Zalo.Net (`do-not-do`, "Edit Nalix or Zalo.Net source from an Nx task"). Calling `GetUserInfoAsync` once per guessed uid is a per-user profile sweep, which the omnichannel skill lists as forbidden scraping. The least-schema correct option is therefore to **derive the list from data Nx already stores lawfully**: the distinct inbound senders of the conversation with their latest display name. This is "participants who have written here", not the full roster; the reply carries `GroupMemberCount` (the real total from the provider) and `Truncated` so the client can say "N of M". Because nothing new is stored, **no table, no `0029`, no new retention rule, and the existing 317 anonymise/export path already covers it**: anonymised rows have `sender_display_name = NULL` and a pseudonymised id, and the query keeps only rows with a non-null name, so an erased person disappears from the list with no extra code (`DataSubjectSql.GroupSender.cs:58-60`).

## Findings

- Verified (no member-list API): Zalo.Net 1.1.0 (`Directory.Packages.props:38`), repository `zalo.net`, `src/Zalo.Net.Contracts/ZaloModels.cs:205-210` `ZaloGroupInfo(GroupId, Name, AvatarUrl, MemberCount, OwnerId)` has a count and an owner id but no member ids; `src/Zalo.Net.Contracts/IZaloClient.cs` has `GetPendingGroupMembersAsync` / `GetGroupBlockedMembersAsync` (ids of pending or blocked members only, admin surface) and `KickGroupMemberAsync` (forbidden); `src/Zalo.Net/Endpoints/GroupApis.cs:367-460` (`GetAllGroupsAsync`) reads only `name`, `avatar`, `totalMem`, `creatorId` from the group-info response. `grep -rn "memVerList\|GroupMember" src` in that repository finds no roster reader.
- Verified (connector already caches name and count, nothing more): `satellites/Nx.Connector.Zalo/Inbound/ZaloGroupDirectory.cs` caches `ZaloGroupMeta(Name, MemberCount)` per account; `Runtime/ZaloClientFactory.cs:46,101` exposes `GetAllGroupsAsync` only. The per-user profile call `GetUserProfileAsync` (`ZaloClientFactory.cs:31,74`) is used by `Media/ZaloAvatarRefresher.cs:139` and `Commands/ZaloFriendCommandHandler.cs:129` only.
- Verified (sender data is stored for inbound group messages only): `server/Nx.Host/Omnichannel/ZaloInboundTranslator.cs:168-169` sets `SenderProviderUserId = isGroup ? payload.UidFrom : string.Empty` and `SenderDisplayName = isGroup && !payload.IsSelf ? payload.DisplayName : string.Empty`; `PostgresInboundMessageStore.cs:97-98` stores an empty string as `NULL`. So the account's own echoes have a `NULL` name and are not listed.
- Verified (schema): `server/Nx.Infrastructure/Migrations/Scripts/0024_conversation_kind_and_group_sender.sql` adds `omni_conversation.kind`, `group_member_count`, `omni_message.sender_provider_user_id`, `sender_display_name`; the message primary key is `(organization_id, conversation_id, seq)` (`0001_baseline.sql:876`), so a per-conversation scan is a prefix range scan. Latest script is `0028_channel_friend_request_undo.sql`.
- Verified (erasure): `DataSubjectSql.GroupSender.cs:58-60` anonymise sets `sender_provider_user_id = $4` (pseudonym) and `sender_display_name = NULL`; `GroupSenderPseudonym.Create()` (`server/Nx.Application/Identity/GroupSenderPseudonym.cs:25`). Export reads the same columns (`DataSubjectSql.GroupSender.cs:29`), so a derived list adds no export surface.
- Verified (read pattern to copy): `ConversationSyncService.SyncConversationAsync` (`server/Nx.Application/Omnichannel/Conversations/ConversationSyncService.cs:~62-96`): gate `OmnichannelConversationRead` through `CallerAccessGuard.GateAsync`, `GetConversationAsync(context.OrganizationId, id)`, `CallerAccessGuard.CanSeeAsync` else `NotFound`. Handler pattern: `OmnichannelHandlers.HandleSyncConversationAsync` (`OmnichannelHandlers.cs:210-243`: `[PacketPermission(GUEST)]`, `[PacketEncryption(true)]`, rate limit, timeout 5000, `[RequirePermission(Permissions.OmnichannelConversationRead)]`, `PacketReplies.ExecuteAuthenticatedReplyAsync`). Separate handler classes per concern are registered next to it (`HandlerRegistration.cs:119-120`).
- Verified (facade rule): `OmnichannelApplicationStructureTests.OmnichannelCollaboratorInterfaces_StaySegregated` requires each collaborator interface (`IConversationSyncService` is listed, `:26`) to declare at most 5 methods, extend no interface, and the sum of their methods to equal `IOmnichannelService`'s; `IConversationSyncService` has 2 methods today. `CallerGate_HasOneImplementation` (`OmnichannelContactAndGateStructureTests`) forbids a second caller gate: use `CallerAccessGuard`.
- Verified (stores wiring): `OmnichannelStores` is a `required`-property record (`server/Nx.Host/Composition/OmnichannelStores.cs:45` `Markers`), created in `OmnichannelComposition.CreateStores` (`:33,46`) and consumed at `:111` (`ConversationSyncService sync = new(stores.Conversations, stores.Messages, guard)`); four Host test files build it with an object initializer: `FacebookPageConnectWebSocketIntegrationTests.cs:264`, `OmnichannelWebSocketIntegrationTests.cs:620`, `OmnichannelTagsWebSocketIntegrationTests.cs:68`, `OmnichannelRoutingWebSocketIntegrationTests.cs:71` (each sets `Markers = ...`). `tests/server/Nx.Application.Tests/OmnichannelServiceComposer.cs:36` builds `ConversationSyncService sync = new(store, store, guard);`.
- Verified (in-memory read seam, no edit of the in-flight double): `InMemoryOmnichannelStore.GetConversationMessagesAsync(org, conversationId, afterSeq, limit, ct)` (`tests/server/Nx.Server.TestDoubles/InMemoryOmnichannelStore.cs:1005`) is public; `InMemoryInboxQueryStore(InMemoryOmnichannelStore)` is the precedent for a double that wraps it.
- Verified (SQL gates are automatic): `SqlSmokeCatalog.Load()` (`tests/server/Nx.Application.Tests/SqlSmokeCatalog.cs`) discovers every static class named `*Sql` in `Nx.Infrastructure`; `SqlTenantIsolationGuardTests`, `SqlPlaceholderGuardTests`, `SqlEnumLiteralLintTests` then apply to the new class. Enum literals must come from `SqlEnumValues` (`ChannelConversationKindGroup = "1"`, `MessageDirectionInbound = "1"`, `server/Nx.Infrastructure/Persistence/SqlEnumValues.cs:44,63`).
- Verified (client usage gate): `tests/architecture/Nx.Architecture.Tests/ContractUsageStructureTests.cs:23-31` keeps `s_noClientSide` / `s_unreadByClient` empty on purpose: every packet must be named by production code under `client`, `ui`, `app` or `wasm`, and every S2C field must be read there. Hence the socket client method and a mapping of **every** reply field are mandatory in this PR.
- Verified (client precedent): `SocketSession.ChannelContacts.cs:19-25` (`RequestPooledAsync<GetContact, GetContactReply, ...>`), `ChannelFriendRequestSessionService` (`app/Nx.Shell/Services`, stateless adapter) exposed as `IChannelFriendRequestClient? FriendRequestClient` on `IOmnichannelWorkspaceSession` (`ui/Nx.UI.Core/Abstractions/IOmnichannelWorkspaceSession.cs:51`), assigned in the `SocketWorkspaceSession` constructor (`app/Nx.Shell/Services/SocketWorkspaceSession.cs:109,137`), `=> null` in the showcase (`ShowcaseWorkspaceSession.Omnichannel.cs:32`) and in the test double `SettingsViewModelTests.cs:533`. A new session property must be **abstract** on the interface (no default interface members).
- Verified (wire bounds): a C2S packet with only a `Guid` adds no line to `c2s-bounds.v1.txt` (`GetContact` has none), so `C2SBoundsTests` and its count stay unchanged.
- Verified (opcodes): `OmnichannelOpCode.cs` ends its request range at `GetChannelFriendRequestReply = 0x4075` and its events start at `0x4800`; `0x4080`/`0x4081` are free.
- Suspected: wasm (`tests/wasm/Nx.Web.Tests`) uses substitutes for `ISocketSession`, so the new interface base needs no change there. Confirm with `grep -rn "ISocketSession" tests/wasm`; if a hand-written implementer exists, that is a blocker issue.

## Tasks

1. **Wire (`contracts/Nx.Contracts.Omnichannel`).**
   a. `OmnichannelOpCode.cs`: add `GetGroupParticipants = 0x4080` ("Client request reading the participants of a group conversation. Replies with `GetGroupParticipantsReply`.") and `GetGroupParticipantsReply = 0x4081`, after `GetChannelFriendRequestReply`, with the same XML-doc style.
   b. `C2S/GetGroupParticipants.cs`: `[Packet] [GenerateFormatter] [SerializePackable(SerializeLayout.Explicit)] public sealed partial class GetGroupParticipants : PacketBase<GetGroupParticipants>, IPacketStaticOpcode`, `[SerializeOrder(0)] Guid ConversationId`. Copy the layout of `C2S/GetContact.cs`.
   c. `Inbox/GroupParticipantWire.cs`: the same attribute set as `Inbox/ContactWire.cs`; `[SerializeOrder(0)] string ProviderUserId`, `[1] string DisplayName`, `[2] long LastMessageAtUnixMs`.
   d. `S2C/GetGroupParticipantsReply.cs`: `[0] OpStatus Status`, `[1] Guid ConversationId`, `[2] int GroupMemberCount`, `[3] bool Truncated`, `[4] GroupParticipantWire[] Participants` (default `[]`).
   e. Update `wire-manifest.v1.txt` (after the `0x4075` line, before `0x4800`):
      `0x4080 Nx.Contracts.Omnichannel.C2S.GetGroupParticipants | 0:ConversationId:Guid` and
      `0x4081 Nx.Contracts.Omnichannel.S2C.GetGroupParticipantsReply | 0:Status:OpStatus | 1:ConversationId:Guid | 2:GroupMemberCount:Int32 | 3:Truncated:Boolean | 4:Participants:GroupParticipantWire[]`; and `wire-dto-manifest.v1.txt` (alphabetical, between `ConversationWire` and `QuickReplyWire`): `Nx.Contracts.Omnichannel.GroupParticipantWire | 0:ProviderUserId:String | 1:DisplayName:String | 2:LastMessageAtUnixMs:Int64`. Prefer regenerating with the repository's golden-update environment variable only if the file diff is exactly these three lines.
   f. `GroupParticipantsContractTests`: `Opcodes_AreFreeAndPaired` (`0x4080`, `0x4081`, both unique in `OmnichannelOpCode` by reflection, request even / reply odd), `Packets_UseTheirOpcodes` (`GetGroupParticipants.StaticOpCode == 0x4080`, reply `== 0x4081`), `GroupParticipantWire_CarriesNoPhoneOrAvatarField` (the DTO has exactly `ProviderUserId`, `DisplayName`, `LastMessageAtUnixMs`).
2. **Domain and ports (no provider type, no `ChannelKind`).**
   a. `server/Nx.Domain/Omnichannel/GroupParticipant.cs`: `public sealed record GroupParticipant(string ProviderUserId, string DisplayName, DateTimeOffset LastMessageAt);` with the cap as a constant on the record: `public const int MaxListed = 200;`.
   b. `server/Nx.Abstractions/Persistence/Omnichannel/IGroupParticipantStore.cs`: `Task<IReadOnlyList<GroupParticipant>> ListAsync(OrganizationId organizationId, Guid conversationId, int limit, CancellationToken ct = default);` Doc: only conversations of `kind = group` in that organization, newest activity first, one row per sender, never an erased sender.
   c. `server/Nx.Abstractions/Omnichannel/GroupParticipantsResult.cs`: `public readonly record struct GroupParticipantsResult(OpStatus Status, Guid ConversationId, int GroupMemberCount, bool Truncated, IReadOnlyList<GroupParticipant> Participants);`
   d. `IConversationSyncService`: add `Task<GroupParticipantsResult> GetGroupParticipantsAsync(RequestContext context, Guid conversationId, CancellationToken ct = default);` (3 methods, still <= 5). `IOmnichannelService`: add the identical method so the sum test stays equal; `OmnichannelService`: add the one-line delegation `=> _sync.GetGroupParticipantsAsync(context, conversationId, ct);` with `/// <inheritdoc />`.
3. **Application (`ConversationSyncService`).** Add `IGroupParticipantStore` as a fourth constructor parameter (`ArgumentNullException.ThrowIfNull`, `this.`-less field style of the file: `_participants`) and implement `GetGroupParticipantsAsync`, in this exact order (each a test in Task 8):
   1. `_guard.GateAsync(context, Permissions.OmnichannelConversationRead, ct)`; non-`Ok` -> result with that status (`Unauthorized` / `Forbidden`), empty list.
   2. `conversationId == Guid.Empty` -> `Invalid`.
   3. `_conversations.GetConversationAsync(context.OrganizationId, conversationId, ct)`; `null` or `!await _guard.CanSeeAsync(context, conversation, ct)` -> `NotFound` (the same answer for "other organization", "unknown" and "not visible", so existence never leaks).
   4. `conversation.Kind != ChannelConversationKind.Group` -> `Invalid`.
   5. `_participants.ListAsync(org, conversationId, GroupParticipant.MaxListed + 1, ct)`; `Truncated = rows.Count > MaxListed`; return at most `MaxListed` rows and `conversation.GroupMemberCount`.
   No logging in this method (names and ids are personal data). Do not read `ChannelKind`.
4. **Persistence.**
   a. `GroupParticipantSql.cs` (`internal static class GroupParticipantSql`, `using static Nx.Infrastructure.Persistence.SqlEnumValues;`), one constant `ListByConversation` (`$1` organization, `$2` conversation, `$3` limit):
      ```
      SELECT p.sender_provider_user_id, p.sender_display_name, p.created_at
      FROM (
          SELECT DISTINCT ON (m.sender_provider_user_id)
                 m.sender_provider_user_id, m.sender_display_name, m.created_at
          FROM omni_message m
          JOIN omni_conversation c ON c.organization_id = m.organization_id AND c.id = m.conversation_id
          WHERE m.organization_id = $1
            AND c.organization_id = $1
            AND m.conversation_id = $2
            AND c.kind = {ChannelConversationKindGroup}
            AND m.direction = {MessageDirectionInbound}
            AND m.sender_provider_user_id IS NOT NULL
            AND m.sender_display_name IS NOT NULL
          ORDER BY m.sender_provider_user_id, m.seq DESC) p
      ORDER BY p.created_at DESC, p.sender_provider_user_id
      LIMIT $3;
      ```
      (`DISTINCT ON ... ORDER BY seq DESC` takes each sender's latest name, so a renamed person appears once under the new name.)
   b. `PostgresGroupParticipantStore.cs`: `public sealed class PostgresGroupParticipantStore : IGroupParticipantStore`, constructor `NpgsqlDataSource`, `OrganizationDbSession.OpenDeferredAsync` + `CreateFirstCommand` + `ExecuteFirstReaderAsync` exactly as `PostgresMessageStore.GetConversationMessagesAsync` does, hand-written reader (`GetString(0)`, `GetString(1)`, `GetFieldValue<DateTimeOffset>(2)`), `ArgumentOutOfRangeException.ThrowIfNegativeOrZero(limit)`. Do **not** touch `OmnichannelSql`, `OmnichannelDataReaderMapper` or `PostgresMessageStore`.
5. **Handler and Host.**
   a. `server/Nx.Handlers/Omnichannel/OmnichannelGroupParticipantHandlers.cs`: `[PacketHandler("Nx.OmnichannelGroupParticipants")] public sealed class`, `internal` constructor `(IOmnichannelService service, ConnectionRegistry registry)` as `OmnichannelMessageActionHandlers`. One method `HandleGetGroupParticipantsAsync` with `[PacketOpcode(OmnichannelOpCode.GetGroupParticipants)] [PacketPermission(PermissionLevel.GUEST)] [PacketEncryption(true)] [PacketRateLimit(30, 10)] [PacketTimeout(5_000)] [RequirePermission(Permissions.OmnichannelConversationRead)]`, built like `HandleSyncConversationAsync` (`PacketReplies.ExecuteAuthenticatedReplyAsync`). The unauthenticated fallback sets `Status = Unauthorized` and echoes `ConversationId`. The wire mapping is a `private static GroupParticipantWire[] ToWire(IReadOnlyList<GroupParticipant>)` in this file (`LastMessageAtUnixMs = LastMessageAt.ToUnixTimeMilliseconds()`); on a non-`Ok` status the list is `[]`.
   b. `OmnichannelStores`: add `public required IGroupParticipantStore GroupParticipants { get; init; }` (doc comment) and in `OmnichannelComposition.CreateStores` set `GroupParticipants = new PostgresGroupParticipantStore(dataSource),`; line `:111` becomes `new(stores.Conversations, stores.Messages, stores.GroupParticipants, guard)`. Parameter order: conversations, messages, participants, guard (keep `guard` last).
   c. `HandlerRegistration.MapOmnichannel`: next to `OmnichannelMessageActionHandlers` add `_ = builder.MapHandlers(() => new OmnichannelGroupParticipantHandlers(omnichannelService, registry));`.
   d. Update the four Host tests' `OmnichannelStores` initializers with `GroupParticipants = new InMemoryGroupParticipantStore(<the same in-memory omnichannel store variable they already pass as first argument to InMemoryConversationMarkerStore>),` and `OmnichannelServiceComposer.cs:36` to `new(store, store, new InMemoryGroupParticipantStore(store), guard)`.
6. **Socket client (`client/Nx.Socket`).**
   a. `Omnichannel/GroupParticipants.cs` (namespace `Nx.Socket.Omnichannel`): `public sealed record GroupParticipantSnapshot(string ProviderUserId, string DisplayName, long LastMessageAtUnixMs);` and `public sealed record GroupParticipantsOutcome(OpStatus Status, Guid ConversationId, int GroupMemberCount, bool Truncated, IReadOnlyList<GroupParticipantSnapshot> Participants) { public bool IsOk => this.Status == OpStatus.Ok; }`.
   b. `Abstractions/IGroupParticipantSocketClient.cs`: `Task<GroupParticipantsOutcome> GetGroupParticipantsAsync(Guid conversationId, CancellationToken ct = default);`; add it to the `ISocketSession` base list after `IChannelFriendSocketClient`.
   c. `Session/SocketSession.GroupParticipants.cs` (`public sealed partial class SocketSession`, same shape as `SocketSession.ChannelContacts.cs`): `RequestPooledAsync<GetGroupParticipants, GetGroupParticipantsReply, GroupParticipantsOutcome>` with `internal static void PopulateGetGroupParticipants(GetGroupParticipants req, Guid conversationId)` and `internal static GroupParticipantsOutcome CopyGroupParticipants(GetGroupParticipantsReply reply)` that reads `Status`, `ConversationId`, `GroupMemberCount`, `Truncated` and copies every `GroupParticipantWire` (null `Participants` becomes empty, null strings become `string.Empty`). A read request: default retry mode of `RequestPooledAsync` as for `GetContact`.
   d. `SocketSessionGroupParticipantsTests`: `Populate_SetsConversationId`, `Copy_MapsEveryReplyField`, `Copy_NullParticipantsAndNullNames_BecomeEmptyValues`, `Copy_NonOkStatus_IsPassedThroughWithNoParticipants` (follow `SocketSessionChannelContactTests`).
7. **Session port and service (`ui/Nx.UI.Core`, `app/Nx.Shell`).**
   a. `ui/Nx.UI.Core/Models/GroupParticipantModels.cs`: `public sealed record GroupParticipantItem(string ProviderUserId, string DisplayName, DateTimeOffset LastMessageAt);` and `public sealed record GroupParticipantList(OpStatus Status, int GroupMemberCount, bool Truncated, IReadOnlyList<GroupParticipantItem> Items);` (neither carries a phone or an avatar).
   b. `ui/Nx.UI.Core/Abstractions/IGroupParticipantClient.cs`: `Task<GroupParticipantList> GetAsync(Guid conversationId, CancellationToken ct = default);`.
   c. `IOmnichannelWorkspaceSession`: add the **abstract** property `IGroupParticipantClient? GroupParticipantClient { get; }` next to `FriendRequestClient`. Implement it as `=> null` in `ShowcaseWorkspaceSession.Omnichannel.cs` and in `SettingsViewModelTests.SecondScopeSession`; find any other class implementer with `grep -rn "FriendRequestClient" --include=*.cs app ui tests` and treat an implementer outside the declared paths as a blocker.
   d. `app/Nx.Shell/Services/GroupParticipantSessionService.cs`: `internal sealed class GroupParticipantSessionService : IGroupParticipantClient`, constructor `ISocketSession`, **stateless** (only the socket field, no cache, no static state, no persistence). `GetAsync` calls `SocketCallGuard.OutcomeAsync(() => _socket.GetGroupParticipantsAsync(conversationId, ct), new GroupParticipantsOutcome(OpStatus.Fault, conversationId, 0, false, []))` (the same guard `ChannelContactSessionService.LoadOmnichannelContactAsync` uses, so a socket exception becomes `OpStatus.Fault`), maps to `GroupParticipantList` (`DateTimeOffset.FromUnixTimeMilliseconds`, drop entries whose `DisplayName` is blank). `SocketWorkspaceSession.cs`: add `public IGroupParticipantClient? GroupParticipantClient { get; }` next to `FriendRequestClient` and assign `new GroupParticipantSessionService(socket)` in the constructor next to `:109`. No new partial file.
   e. `GroupParticipantSessionServiceTests` (in `tests/app/Nx.UI.Tests/Session`): `Get_Ok_MapsItemsAndCounts`, `Get_BlankNames_AreDropped`, `Get_NonOkStatus_ReturnsStatusAndNoItems`, `Get_SocketThrows_ReturnsFault`, `Get_PassesTheConversationIdThrough`.
8. **Server tests.**
   a. `InMemoryGroupParticipantStore(InMemoryOmnichannelStore)` (test double, `Nx.Server.TestDoubles`): mirrors the SQL rules over `GetConversationMessagesAsync(org, conversationId, 0, int.MaxValue)` and `GetConversationAsync`: group conversations only, inbound only, sender id and name both non-empty, latest name per sender, newest first, ties by id, `limit`.
   b. `GroupParticipantsServiceTests` (Application.Tests, via `OmnichannelServiceComposer`): `Gate_WithoutReadPermission_IsForbidden_AndTheStoreIsNotCalled`, `Gate_InactiveCaller_IsUnauthorized`, `EmptyConversationId_IsInvalid`, `UnknownConversation_IsNotFound`, `ConversationOfAnotherOrganization_IsNotFound_AndEqualToUnknown` (organization A and B each own a group with a different named sender; B's caller asking for A's id gets `NotFound` and never sees A's names), `DirectConversation_IsInvalid`, `InvisibleConversation_ForACallerWithoutAssign_IsNotFound` (routing visibility mode that hides it), `Group_ListsDistinctSendersWithLatestName_NewestFirst`, `RenamedSender_AppearsOnceWithTheNewName`, `OwnEchoAndOutboundAndNotes_AreNotListed`, `AnonymisedSender_IsNotListed` (rows with `NULL` name and an `erased-sender:` id), `MoreThanMaxListed_IsTruncatedAndFlagged`, `Reply_CarriesTheConversationsGroupMemberCount`.
   c. `OmnichannelGroupParticipantHandlerTests` (Host.Tests, pattern `OmnichannelFriendRequestHandlerTests`): `Get_WithoutThePermission_RepliesForbidden_WithNoParticipants`, `Get_OfAnotherOrganization_RepliesNotFound`, `Get_Ok_MapsEveryWireField` (`ProviderUserId`, `DisplayName`, `LastMessageAtUnixMs`, `GroupMemberCount`, `Truncated`), `Get_Unauthenticated_RepliesUnauthorized`, plus `Handler_Attributes` (reflection: opcode `0x4080`, `RequirePermission` = `omnichannel.conversation.read`, rate limit `(30, 10)`, encryption on).
   d. `PostgresGroupParticipantStoreIntegrationTests` (Testcontainers, Docker-only, built not run): `Lists_DistinctLatestNames_ForAGroupOnly`, `DirectConversation_ReturnsNothing`, `OtherOrganization_ReturnsNothing` (forced RLS session of organization B), `AnonymiseBatch_RemovesTheSenderFromTheList` (run `DataSubjectSql.GroupSenderAnonymiseBatch` through the existing erasure harness used by `PostgresGroupSenderDataSubjectIntegrationTests`, then list again), `Limit_IsHonoured`.
9. **Structural tests (`GroupParticipantsStructureTests`, file-based like `ZaloGroupReceiveStructureTests`).**
   - `NoMigrationAddsAParticipantsTable`: no script in `server/Nx.Infrastructure/Migrations/Scripts` contains `participant` (case-insensitive) in a `CREATE TABLE`/`ALTER TABLE` line, so the roster cannot silently become a second copy of personal data.
   - `ParticipantSql_IsOrganizationScoped_GroupOnly_AndSkipsErasedSenders`: `GroupParticipantSql.ListByConversation` (reflection, as `OmnichannelContactAndGateStructureTests.Constant`) contains `m.organization_id = $1`, `c.organization_id = $1`, `c.kind = 1`, `m.sender_display_name IS NOT NULL`, `m.direction = 1`.
   - `ParticipantFiles_NeverLogOrPersist`: the six new production files (`ConversationSyncService.cs` method body excluded by checking the new store/handler/session-service/socket-partial files only: `PostgresGroupParticipantStore.cs`, `OmnichannelGroupParticipantHandlers.cs`, `SocketSession.GroupParticipants.cs`, `GroupParticipantSessionService.cs`, `IGroupParticipantSocketClient.cs`, `IGroupParticipantClient.cs`) contain none of `ILogger`, `LoggerMessage`, `Console.`, `Debug.`, `Trace.`, `File.`, `LocalStore`, `Preferences`, `Storage`.
   - `GroupParticipantSessionService_IsStateless`: no `static` mutable field, exactly one instance field (`ISocketSession _socket`), does not mention `SocketWorkspaceSession`.
   - `ZaloConnector_HasNoRosterSweepAndNoGroupAdministration`: under `satellites/Nx.Connector.Zalo` (excluding `bin`/`obj`) the call `GetUserProfileAsync(` appears only in `ZaloClientFactory.cs`, `Media/ZaloAvatarRefresher.cs` and `Commands/ZaloFriendCommandHandler.cs`, and none of `KickGroupMemberAsync`, `PromoteGroupAdminAsync`, `CreateGroupAsync`, `LeaveGroupAsync`, `DisperseGroupAsync`, `ChangeGroupOwnerAsync`, `JoinGroupViaLinkAsync`, `GetPendingGroupMembersAsync`, `GetGroupBlockedMembersAsync` appears anywhere in `satellites`.
   - `GetGroupParticipants_IsHandledOnlyByTheDedicatedHandler`: `OmnichannelOpCode.GetGroupParticipants` appears in exactly one handler file.
   - `ClientPort_IsAbstractOnTheInterface`: `IOmnichannelWorkspaceSession.cs` declares `IGroupParticipantClient? GroupParticipantClient { get; }` and contains no `GroupParticipantClient =>`.
   Existing guards (`ContractUsageStructureTests`, `OmnichannelApplicationStructureTests`, `SqlTenantIsolationGuardTests`, wire-manifest golden, `NoLineBudgetTests`) are the proof that wire, facade and SQL rules hold; they must pass unmodified.
10. **PDP note.** In `.agents/skills/identity-and-deployment/reference/vietnam-pdp-compliance.md`, in the "Zalo group senders (prompt 317)" bullet add one sentence: the group participants list (prompt 333) is derived read-only from the same stored sender id and name of inbound group messages, adds no stored copy, is gated by `omnichannel.conversation.read` plus conversation visibility, and an anonymised sender (name removed, id pseudonymised) is never listed; it is not the provider's full roster.

## Constraints

- Skills: `omnichannel` (Zalo scope, group administration forbidden, no per-user lookup sweeps), `do-not-do`, `chat-domain` (not applicable to storage here, read for `RoomSeq`/visibility naming only), `identity-and-deployment` (isolation, PDP), `csharp-aot` (hand-written SQL and readers, `const` SQL, no reflection, explicit types, no `var`, `this.` on instance members where the file already does, 2-line PPN header), `nalix-core` (packets, opcode band, `PacketReplies`), `testing`, `review-gates` (Gate 4 tenancy, Gate 5 privacy, Gate 6 protocol, manifests).
- Organization comes only from the authenticated `RequestContext`; the conversation id is the only client input; every statement carries `organization_id = $1` and the query joins the conversation row so a foreign id yields an empty result.
- Plausible wrong fixes: (1) a `omni_group_member` table filled by a connector sweep (needs `0029`, a second copy of personal data, and a Zalo.Net API that does not exist); (2) calling `GetUserProfileAsync` for each id seen to "complete" the list (scraping); (3) patching Zalo.Net locally to read the roster (forbidden, open an upstream change instead); (4) adding `ChannelKind.Zalo` checks in the service (use `ConversationKind.Group` and the conversation row only); (5) putting the list on `ConversationWire` (a push per message would carry names to every agent and inflate the sync payload); (6) caching participants in the client local store (names must not outlive the session; erasure could not reach them).
- Do not declare, edit or rely on prompt 332's files: `ConversationSummary`, `OmnichannelSql`, `InboxQuerySql`, `OmnichannelDataReaderMapper`, `OmnichannelWireMapper`, `InMemoryOmnichannelStore`, `OmnichannelGroupWireMapperTests`, `InboxQueryStoreIntegrationTests`, `ChannelKindUsageScanner`, `ChannelKindSwitchGuardTests`, `PortalChannelKindGuardTests`, `ChannelKindProductionGuardTests`, `ConversationMarkerReadStructureTests`. This prompt reaches them only through public APIs; if a compile break forces an edit, stop and file a blocker referencing 332.
- Stay strictly inside `Declared paths`; any other required edit is a blocker issue.

## Definition of done

- [ ] `OmnichannelOpCode.GetGroupParticipants == 0x4080` and `GetGroupParticipantsReply == 0x4081`; `wire-manifest.v1.txt` and `wire-dto-manifest.v1.txt` contain exactly the three new lines of Task 1e and `WireProtocol.Version` is unchanged.
- [ ] `GetGroupParticipants` by a caller without `omnichannel.conversation.read` gets `OpStatus.Forbidden` and an empty `Participants`; by a session of organization B for a group of organization A gets `OpStatus.NotFound` and an empty list (`GroupParticipantsServiceTests.ConversationOfAnotherOrganization_IsNotFound_AndEqualToUnknown`, `OmnichannelGroupParticipantHandlerTests.Get_OfAnotherOrganization_RepliesNotFound`).
- [ ] A direct conversation id returns `OpStatus.Invalid`; a group the caller may not see (routing visibility, caller without assign) returns `OpStatus.NotFound`.
- [ ] For a group with senders A (renamed once), B and the account's own echo, the reply lists exactly A (new name) and B, newest activity first; `GroupMemberCount` equals the conversation's `group_member_count`; with `MaxListed + 1` senders `Truncated` is `true` and `Participants.Length == 200`.
- [ ] After `DataSubjectSql.GroupSenderAnonymiseBatch` the erased sender is absent from the list (`PostgresGroupParticipantStoreIntegrationTests.AnonymiseBatch_RemovesTheSenderFromTheList`, built; and `GroupParticipantsServiceTests.AnonymisedSender_IsNotListed`, run).
- [ ] `ISocketSession.GetGroupParticipantsAsync` maps all five reply fields (`SocketSessionGroupParticipantsTests.Copy_MapsEveryReplyField`) and `ContractUsageStructureTests` passes with its exemption tables still empty; `IOmnichannelWorkspaceSession.GroupParticipantClient` is abstract, assigned in `SocketWorkspaceSession`, `null` in the showcase.
- [ ] No migration file is added (highest script is still `0028_channel_friend_request_undo.sql`), `satellites/` has no diff, and `GroupParticipantsStructureTests` (all methods listed in Task 9) passes.
- [ ] `OmnichannelApplicationStructureTests.OmnichannelCollaboratorInterfaces_StaySegregated`, `C2SBoundsTests`, `SqlTenantIsolationGuardTests`, `SqlEnumLiteralLintTests`, `SqlPlaceholderGuardTests` pass unchanged; all Verification commands exit `0` with `0 Warning(s), 0 Error(s)`.

## Verification

```pwsh
# Run sequentially — never in parallel; target .csproj directly. No Docker: Testcontainers classes are built, not run.
dotnet build contracts/Nx.Contracts.Omnichannel/Nx.Contracts.Omnichannel.csproj -c Release
dotnet test tests/contracts/Nx.Contracts.Tests/Nx.Contracts.Tests.csproj -c Release --verbosity minimal
dotnet build server/Nx.Host/Nx.Host.csproj -c Release
dotnet test tests/server/Nx.Application.Tests/Nx.Application.Tests.csproj -c Release --verbosity minimal --filter "FullyQualifiedName~GroupParticipantsServiceTests|FullyQualifiedName~OmnichannelApplicationStructure|FullyQualifiedName~SqlTenantIsolationGuard|FullyQualifiedName~SqlEnumLiteralLint|FullyQualifiedName~SqlPlaceholderGuard|FullyQualifiedName~SqlSmokeCatalog"
dotnet test tests/server/Nx.Host.Tests/Nx.Host.Tests.csproj -c Release --verbosity minimal --filter "FullyQualifiedName~OmnichannelGroupParticipantHandlerTests|FullyQualifiedName~Omnichannel"
dotnet build client/Nx.Socket/Nx.Socket.csproj -c Release
dotnet test tests/client/Nx.Socket.Tests/Nx.Socket.Tests.csproj -c Release --verbosity minimal
dotnet build app/Nx.Shell/Nx.Shell.csproj -c Release
dotnet test tests/app/Nx.UI.Tests/Nx.UI.Tests.csproj -c Release --verbosity minimal
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
```

## Out of scope

- **Prompt 335 (UI, next):** `GroupParticipantsViewModel` in `ui/Nx.UI.ViewModels` (loads through `IOmnichannelWorkspaceSession.GroupParticipantClient` when the open room `IsGroup`, state Loading/Ready/Empty/Error/Unavailable, shows "N of M" from `GroupMemberCount`, sorts and filters with the unaccented Vietnamese folding used elsewhere, clears its list on room change and on dispose so names do not outlive the panel), a "Participants" section in `ui/Nx.UI.Components/Views/ConversationDetailsView.axaml` with a rounded initials avatar placeholder (no avatar fetch), `Strings.resx` / `Strings.en.resx` / `LocalizationService.Strings.cs` keys, a hook in `DetailsDrawerViewModel`, headless view-model tests and a structural test that the panel never writes names to the local store. It must not add a new partial on `WorkspaceViewModel`.
- A full provider roster (members who never wrote): needs an upstream Zalo.Net change exposing the group member ids, then a separate prompt with a connector command, a roster table and migration `0029`, plus erase/export rows for it. Do not start that without the upstream API.
- Participant avatars, phone numbers, roles (owner/admin), join/leave history, search by participant across conversations, and any push or realtime event for participants.
- Any group administration (add, remove, kick, rename, promote) and any `GetUserInfoAsync` sweep.
