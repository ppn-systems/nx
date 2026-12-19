# Wire contracts audit (all `Nx.Contracts.*` packets)

> Read from `origin/master` only (fetched 2026-12-19). File:line references are `git show origin/master:<path>`.
> Scope: 159 manifest packets (`tests/contracts/Nx.Contracts.Tests/wire-manifest.v1.txt`, 159 lines), 5 `*OpCode` classes, 41 enums, 27 `*Wire` DTOs.
> Owner decision (2026-12-19): wire contracts may be changed or deleted freely during development. `WireProtocol.Version` stays `1`.
> In-flight, so Omnichannel is sequenced last: prompt 116 (six Zalo reactions), prompt 117 (deletes `SetConversationState` 0x401A), a later agent-load prompt.

## 0. Headline numbers

| Measure | Count |
|:--|--:|
| Packets in manifest | 159 (Identity 35, Chat 54, Omnichannel 62, Storage 5, Common 3) |
| C2S requests | 98, **all 98 have exactly one `[PacketOpcode]` handler** (`grep -c "\[PacketOpcode" server/Nx.Handlers` = 98) |
| S2C events with a server sender | 15 of 15 |
| Packets with **no client user** (nothing in `client/Nx.Socket`, `client/Nx.Client.Sessions`, `ui/`, `app/`, `wasm/`) | **16**, all Omnichannel |
| Packets named by **no test at all** (no integration/unit test, no round-trip) | **5**: `QueryConversations`, `QueryConversationsReply`, `BulkMarkConversationsRead`, `BulkMarkConversationsReadReply`, `AgentAvailabilityChangedEvent` |
| Packets covered only through their request's client method (no direct name) | 11 replies (`SignInWithPasswordReply`, `ProvisionMemberReply`, ...), fine |
| Handlers missing `[PacketEncryption(true)]` / `[PacketRateLimit]` / `[PacketTimeout]` | 0 / 0 / 0 (the checked 95 of 98 handlers all carry the three) |
| Handlers with no `[RequirePermission]` | 6, intentional: `SignInWithPassword`, `AuthenticateSession`, `WireHello`, and three whose service enforces access and answers with the typed reply (`QueryConversations`, `GetContact`, `BulkMarkConversationsRead`; comment at `OmnichannelInboxHandlers.cs:24`) |
| Distinct `[PacketRateLimit]` pairs | 14 (45 handlers use `(20,10)`, 11 `(30,10)`) |
| `IPacketValidatable` implementations in contracts | **0** (limits live in services, e.g. `AuditLogService.cs:19` `MaxLimit = 100`, `InboxService.cs:55` `MaxLimit = 100`, `PostgresInboxQueryStore.cs:23` `MaxLimit = 100`, `OutboundMessageService.cs:26` `MaxBodyLength = 4000`) |
| `[SerializeOrder]` gaps/ties | 0 (test `ProtocolContractGuardTests.cs:822`) |
| Nullable (`T?`) wire fields | 0 (sentinels: `Guid.Empty`, `0`, `string.Empty`) |
| `DateTime`/`DateTimeOffset` in contracts | 0, all timestamps are `Int64 ...UnixMs` (good, uniform) |

Method: a script (kept in the session scratchpad, not committed) matched each manifest type name against `server/Nx.Handlers`, `server`, `client/Nx.Socket`, `client/Nx.Client.Sessions`, `ui`+`app`, `wasm`, `satellites`, `tests`, with `(Async)?` allowed so client methods such as `OpenDirectRoomAsync` count as test hits. The full matrix is section 9.

## 1. Dead and half-wired packets

### 1.1 The 16 Omnichannel packets with a server handler and no client sender

Verified: every one has a handler, an Application service method and (except two pairs) a raw-wire integration test in `tests/server/Nx.Host.Tests/Omnichannel*WebSocketIntegrationTests.cs`; none has a method on `IOmnichannelSocketClient` (`client/Nx.Socket/Abstractions/IOmnichannelSocketClient.cs`), none is referenced in `ui/`, `app/`, `wasm/`, `satellites/`.

| Packet(s) | Evidence of UI intent | Verdict |
|:--|:--|:--|
| `QueryConversations` 0x4050 / `Reply` 0x4051 (+`ConversationQueryWire`, 13 fields, `AssigneeFilter`/`PhoneFilter`/`ReplyFilter`/`ConversationSort`) | None. `ConversationQuery` appears only in `server/Nx.Domain/Omnichannel/Inbox/InboxQuery.cs`. **Zero tests** by name. Handler `OmnichannelInboxHandlers.cs:43-80`. Duplicates the job of `SyncConversations` (list) with filters nobody sends. | **Delete end-to-end** (packet, reply, `ConversationQueryWire` and the three filter enums if unused after, mapper, handler, test refs). Keep `InboxService.QueryAsync`/`IInboxQueryStore` only if `SyncConversations` or tags still use them (`TagService.cs:43`, `ConversationSummaryPublishing.cs:46` use the store). Needs a one-line owner OK because it is a built feature. |
| `BulkMarkConversationsRead` 0x4056 / `Reply` 0x4057 | `MarkAllReadMenuLabel` menu item exists in `ui/Nx.UI.Components/Views/ConversationListView.axaml:125` and `:303`, localization string `LocalizationService.Strings.cs:227`; no command targets the packet. **Zero tests.** | **Keep** (UI clearly intended), but add the client sender + one integration test in the same prompt that wires the menu item; until then it is the only fully untested C2S pair. |
| `SendTyping` 0x4066 | UI seam exists and is a stub: `IChatWorkspaceSession.cs:56` `SendTypingAsync`; `SocketWorkspaceSession.cs:376-382` returns `Task.CompletedTask`. | **Keep**; wire when the typing indicator ships. |
| `ReactMessage` 0x4064 | `ToggleReactionAsync` stub (`SocketWorkspaceSession.cs:350-361`). | **Owned by prompt 116**; do not touch. |
| `RecallMessage` 0x4062 | No UI action; only `IsRecalled` rendering (`ChatMessageItem.cs`, `MessageEntryViewModel.cs`, `ConversationTimelineView.axaml`). No `Recall` in `IChatWorkspaceSession`. | **Keep, flag**: server side is built and tested; delete if the owner does not plan recall in v1.0 UI. Not speculative by the owner rule (handler + test exist), but unused. |
| `TakeConversation` 0x4028 | No UI hook (`ConversationTakeService` only on the server). | **Keep, flag** (claim-unassigned is a core inbox action; add a "Take" button prompt later). |
| `ListAgentAvailability` 0x4024 / `Reply`, `SetAgentAvailability` 0x4026, `AgentAvailabilityChangedEvent` 0x4804 | Server is complete (`AgentAvailabilityService`, `PostgresAgentAvailabilityStore`, `RoutingEngine` consumes it), no UI; `AgentAvailabilityChangedEvent` has zero test and no subscriber. | **Keep**: routing (`OnlinePolicy`) depends on the state, but the later agent-load prompt will reshape `AgentAvailabilityWire` (`OpenAssigned`, `Unreplied`); re-evaluate there. |
| `ReorderTags` 0x403A | No UI (`TagSessionService.cs:239` only sorts by `SortOrder`). | **Keep, flag**: `UpsertTag` has no order field (`0x4032`: `TagId, Name, ColorArgb`), so `ReorderTags` is the only way to change tag order; delete only if the owner drops manual tag ordering. |
| `UpsertQuickReplyTopic` 0x4046 / `Reply`, `DeleteQuickReplyTopic` 0x4048 | `ListQuickRepliesReply.Topics` is never read by the client (fields scan: `Topics(srv=1,cli=0)`); topics UI absent. | **Keep, flag**: topic CRUD without any topic UI. Candidate delete together with `QuickReplyTopicWire` and `ListQuickRepliesReply.Topics` if the owner drops topics from v1. |

Summary: 1 clear delete (QueryConversations pair), 1 owned elsewhere (ReactMessage), 14 keep-with-flag. Nothing outside Omnichannel is dead: all 98 C2S have a client sender, all 15 events have a subscriber (`MemberPermissionsChanged`, `SessionRevoked` included).

### 1.2 Other half-wired items

- **Chat v1 scope in `AGENTS.md` lists typing, reactions, edit/recall, read receipts, but `Nx.Contracts.Chat` has no such packet.** Correct under the owner rule (no speculative packets); the UI stubs (`ToggleReactionAsync`, `SendTypingAsync`) are the only trace. Not a defect, but the audit report should not suggest adding them now.
- **Fields written by a server but read by no client:** `MemberPermissionsChanged.PermissionEpoch` (server `SessionRealtimeControl.cs:87`; client `SocketSession.Identity.cs:253-258` forwards only the arrays); `MutationResult.RequestOpCode` (client never reads); `ListQuickRepliesReply.Topics`; `ListAgentAvailabilityReply.Agents`; `BulkTagConversationsReply.Updated`. `WireHello.Platform`/`Build` are never read by the server (`WireHelloHandlers.cs:42-70` uses `ProtocolVersion` only) but `WireHello` is frozen on purpose, leave.
- **Fields set by the server and carried to the client but consumed by nothing:** `AuthenticateSessionReply.Role`/`Capabilities` and `SignInWithPasswordReply.Role`/`Capabilities` (documented "legacy ... for compatibility", `SignInWithPasswordReply.cs:51-57`). The client copies them into `SessionAuthOutcome`/`SignInWithPasswordOutcome` (`SocketSession.Identity.cs:47-60, 84-96`), and the Shell adapter then drops them: `SocketSessionTransport.cs:46-58, 60-74` builds `SessionAuthReply` (`client/Nx.Client.Sessions/SessionAuthReply.cs`) from `RoleSlugs`/`EffectivePermissions` only. `HomeNodeWebSocketUrl` is also dropped at the same adapter (no consumer in `app/`, `ui/`, `wasm/`); it is a real server feature (`OrganizationRecord.HomeWebSocketUrl`), so owner decision (section 8, Q3).

## 2. Naming consistency

Verified conventions that already hold (leave): all requests are verb-first; all replies end `Reply` and have `Status:OpStatus` as `[SerializeOrder(0)]`; all nested DTOs end `Wire`; all enums are `: byte` (except flags `OrganizationCapabilities : ushort` and `RoomMemberPermissions`, default int); every Chat/Omnichannel push ends `Event`; C2S/S2C folder placement matches direction in every area; Omnichannel contract types carry no `Omni` prefix (`OmnichannelContractHygieneTests.cs:17`).

Real inconsistencies:

| # | Finding | Evidence | Fix value |
|:--|:--|:--|:--|
| N1 | Identity pushes lack the `Event` suffix, every other area has it | `SessionRevoked` (0x1200), `MemberPermissionsChanged` (0x1202) vs `RoomTimelineEvent`, `ContactsChangedEvent`, `ChannelMessageEvent`... | High, tiny: 2 types, 2 opcode consts, about 20 files |
| N2 | `DeviceId` means three things: client install id (`AuthenticateSession.DeviceId`, `SignInWithPassword.DeviceId`), push registration id (`RegisterPushDeviceReply.DeviceId` `:29`, `UnregisterPushDevice.DeviceId` `:24`), next to `DeviceSessionId` | contract files above, `PushDeviceHandlers.cs:72,88`, `PushDeviceSocketClient.cs:54,61` | High, small: rename the push ones to `PushDeviceId` (4 files + tests) |
| N3 | A request named like a reply: Omnichannel `SendReply` (0x4014) is the "send a message to the customer" request; its response is `PostMessageReply`, shared with `AddInternalNote`. Chat's equivalent is `SendMessage`/`SendMessageReply`. The client already calls it `SendChannelMessageOutcome` (`client/Nx.Socket/Omnichannel/SendChannelMessageOutcome.cs`) | `OmnichannelOpCode.cs:48-55` | Medium (Omnichannel, after 116/117): rename to `SendChannelMessage` |
| N4 | Three words for one concept: Chat uses *room*, Omnichannel uses *conversation*, and Chat also has `ConversationLabel*` (6 packets+1 event+Wire) that label **rooms** (`SetRoomConversationLabels`), while the Shell fills them from Omnichannel tags (`TagSessionService.cs:239-256` builds `ConversationLabelItem` from `TagSnapshot`) | `ChatOpCode.cs:44-62` | Low-medium: rename `ConversationLabel*` to `RoomLabel*` would remove the collision but touches ~35 files (UI strings use "conversation"). Recommend **leave** unless the owner wants the UI wording changed too |
| N5 | Member-id vocabulary: `TargetMemberId` (Identity, Chat), `PeerMemberId` (DM, friends, mutual groups), `InviteeMemberId`, `ManagerMemberId`, `MemberId` (`SetAgentAvailability`), `SubjectId` (`ContactsChangedEvent`), and sender as `SenderId` (`MessageWire`) vs `SenderMemberId` (`ChannelMessageWire`, `SearchRoomMessages`), author as `AuthorId` (`RoomBoardItemWire`) vs `ActorMemberId` (audit) | manifest lines 0x2052, 0x2056-0x2059, 0x2803 | Medium: only `SenderId`->`SenderMemberId` and `AuthorId`->`AuthorMemberId` buy consistency; the rest are role-specific and fine |
| N6 | Boolean-toggle request shapes differ: `ArchiveTag{Archived}`, `SetMemberDisabled{Disabled}`, `SetMessagePinned{IsPinned}`, `RespondFriendRequest{Accept}`, `SetStrangerMessagingPrivacy{AllowStrangerMessages}` | manifest | Low: leave; `ArchiveTag`->`SetTagArchived` only if Omnichannel naming prompt is already open |
| N7 | Near-duplicate list packets in Identity: `ListOrganizationMembers` -> `OrganizationMemberWire` (4 fields) vs `ListMembersForAdmin` -> `AdminMemberWire` (9 fields) | manifest 0x1018/0x1032; permissions differ (`OrganizationMemberRead` vs service-enforced admin check, `IdentityHandlers.cs:441-446`, `MemberAdminHandlers.cs:44-49`) | Leave: different audience and permission model, DTO already slim |
| N8 | `UpsertCustomRole`/`DeleteCustomRole` use "custom role", list uses "organization role" (`ListOrganizationRoles`, `OrganizationRoleDefinitionWire`) | manifest 0x1010-0x1014 | Medium-low: rename to `UpsertOrganizationRole`/`DeleteOrganizationRole`; do it in the roles prompt |
| N9 | Verbs `Sync*` / `List*` / `Get*` overlap: `SyncRooms`, `SyncContacts`, `SyncConversationLabels`, `SyncConversations` return full snapshots like `ListTags`/`ListRoomMembers`; `SyncRoom`/`SyncConversation` are deltas; `GetRoomHistory` is a paged list | manifest | Leave names; **document** the convention (Sync = reconcile after connect, List = on demand, Get = single) in the nalix-core skill |
| N10 | Shared replies break the "request + 1" opcode rule: `OpenRoomReply` (0x2001) answers both `OpenDirectRoom` 0x2000 and `CreateChannel` 0x2002; `PostMessageReply` (0x4015) answers `SendReply` 0x4014 and `AddInternalNote` 0x4016 | computed from manifest; `ChatOpCode.cs:11,17` | Leave, but amend the skill rule to say "or a documented shared reply" |
| N11 | `Upsert*` reply shapes differ: Chat returns the whole entity (`UpsertConversationLabelReply.Label`, `UpsertRoomBoardItemReply.Item`); Identity/Omnichannel return only the id (`UpsertCustomRoleReply.RoleId`, `UpsertTagReply.TagId`, `UpsertQuickReplyReply.QuickReplyId`) | manifest | Leave; each is what its client needs |

## 3. Opcode layout

Verified bands (all inside the documented ranges, enforced by `ProtocolContractGuardTests.cs:66-135, 372-424`): Identity 0x1004-0x103B + events 0x1200/0x1202; Chat 0x2000-0x206E + events 0x2800-0x2803; Omnichannel 0x4000-0x4066 + events 0x4800-0x4808; Storage 0x6000-0x6005; Common 0x7F00-0x7F02.

- Pairing: C2S even, reply +1 holds for every packet except the two shared replies (N10). `WireHello` is the only odd C2S (0x7F01, frozen).
- Gaps are many and deliberate (areas step by 2/0x10 per feature group). Retired values exist only in Omnichannel (0x4017, 0x4060, 0x4061, documented in `.agents/skills/omnichannel/reference/contract-names.md`).
- Event half: Chat 0x2800+, Omnichannel 0x4800+, Identity 0x1200+: consistent.
- **Recommendation: do not renumber.** Renumbering compacts nothing that matters (the manifest is sorted by opcode, no test depends on adjacency, no wire consumer is released), but it would rewrite about 100 handler XML comments that quote hex values (e.g. `OmnichannelInboxHandlers.cs:42,82,139`), four `*OpCode` classes, the manifest and docs, producing a huge conflict magnet for zero behavioural gain. Delete/rename packets freely, **retire** freed opcodes as comments inside the `*OpCode` class, and never reuse a value inside the same dev cycle to keep logs and traces unambiguous (soft rule, owner may waive).
- The `OpCode` class doc comment (`ChatOpCode.cs:8`, `IdentityOpCode.cs:8`, `StorageOpCode.cs:8`, `OmnichannelOpCode.cs:8`: "Values are frozen once shipped; append only") is now wrong in all four.

## 4. Field design

| # | Finding | Evidence | Verdict |
|:--|:--|:--|:--|
| F1 | Parallel arrays that must stay index-aligned: `ProvisionMember.RoleSlugs` + `RoleExpiresAtUnixMs`; same pair on `SetMemberRoles`. Server parses expiries separately (`IdentityWireMapper.cs:17-40`), no length-equality check in the mapper; client passes `roleExpiresAtUnixMs ?? []` (`SocketSession.Identity.cs:147, 271`) | manifest 0x100C, 0x1016 | **Fix**: one `RoleGrantWire { Slug, ExpiresAtUnixMs }[]`. Identity roles prompt |
| F2 | Legacy `Role`+`Capabilities` on both auth replies, consumed by nobody (section 1.2) | `AuthenticateSessionReply.cs:51-57`, `SignInWithPasswordReply.cs:51-57` | **Fix** in prompt 120; the two enums stay in contracts for server-side use (zero-wrapper rule) |
| F3 | `AuthenticateSessionReply` (11 fields) and `SignInWithPasswordReply` (13 fields) repeat the same 9-field principal block (`OrganizationId, MemberId, DeviceSessionId, DisplayName, [Role, Capabilities,] RoleSlugs, EffectivePermissions`) and handlers fill them twice (`IdentityHandlers.cs:128-139, 222-233`); client maps twice (`SocketSession.Identity.cs:47-60, 84-96`) | | Medium: extract `SessionPrincipalWire`; defer until after F2 (prompt 122) |
| F4 | `RoomSummaryWire` has 23 fields and is reused for `ListMutualGroupsReply.Rooms` where only id/name/avatar/member count make sense (`ChatHandlers.Management.cs:301, 437-439`; `ChatWireMapper.cs:75-86`) | | **Fix**: `MutualGroupWire` (Chat prompt) |
| F5 | Attachment metadata flattened into two DTOs: `MessageWire` has `AttachmentObjectId/FileName/ContentType/SizeBytes/Width/Height`; `ChannelMessageWire` has the first four; `SendMessage`/`SendReply` carry `AttachmentObjectId` only | wire DTO files | Medium: shared `AttachmentWire` in `Nx.Contracts.Common`; do Chat now, Omnichannel later |
| F6 | Colour encodings differ: Chat `ConversationLabelWire.ColorIndex:Byte` vs Omnichannel `TagWire.ColorArgb:UInt32`/`QuickReplyTopicWire.ColorArgb`; the Shell converts (`OmnichannelColorMapper.ToIndex`, `TagSessionService.cs:248`) | | Leave (different UI palettes); revisit only if N4 is done |
| F7 | Sequence names: Chat `RoomSeq`/`LastSeq`/`UpToRoomSeq`/`BeforeRoomSeq`/`SinceModSeq`; Omnichannel `Seq`/`LastSeq`/`UpToSeq`/`AfterSeq` | manifest | Leave: names carry real semantics (mod-seq vs room-seq); Omnichannel bare `Seq` could become `ConversationSeq` but it buys little |
| F8 | Paging/"more" vocabulary: `HasMore` (`GetRoomHistoryReply`, `ListAuditLogReply`, `QueryConversationsReply`) vs `Limited` (`SyncRoomReply`, `SyncConversationReply`); cursors `BeforeId:Guid`, `BeforeRoomSeq`, `SinceModSeq`, `AfterSeq`, `CursorSortKeyUnixMs`+`CursorConversationId` | manifest | Rename `Limited` -> `HasMore` (2 fields) in the Chat and Omnichannel prompts; leave cursor names (different keys) |
| F9 | Magic strings on the wire: `SendFriendRequest.Source:String` / `FriendRequestWire.Source`, `AuditEntryWire.Detail`, `ChannelAccountWire.StateReason`, `ZaloQrLoginUpdatedEvent.QrImagePngBase64` | manifest | Fix `Source` (-> byte enum `FriendRequestSource`) in Chat prompt; leave the others (free text/blob) |
| F10 | Booleans that are really enums: none significant (`MentionAll`, `IsPinned`, `Disabled` are true flags) | | Leave |
| F11 | Enums duplicated between contracts and domain: none found; server uses contract enums directly (zero-wrapper rule holds; e.g. `OrganizationRole` used in `MemberRecord`, `RequestContext`) | | Leave |
| F12 | Non-wire enum in the wire assembly: `ServerProbeStatus` (`Nx.Contracts.Common`), used only by `ServerProbeClient` and UI, never serialised | `client/Nx.Socket/Trust/ServerProbeOutcome.cs` | Leave (cheap, shared by client layers) |
| F13 | Correlation: no explicit correlation field anywhere; Nalix `SequenceId` stamped by `ReplyAsync` is the only mechanism, `MutationResult.RequestOpCode` is informational and unread by the client | `nalix-core/SKILL.md` | Leave; consider dropping `RequestOpCode` only if it stays unused (it is the one field of `MutationResult` after `Status`, and the golden tests/handlers set it: low value, high churn, **leave**) |
| F14 | Limits/validation: contracts carry no limit constants or `IPacketValidatable`; each service defines its own (`MaxLimit = 100` x3, `MaxBodyLength = 4000` in Omnichannel only; Chat message length limit lives in `RoomMessagingService`) | section 0 | Medium: add `WireLimits` constants class in `Nx.Contracts.Common` (`MaxPageSize`, `MaxMessageBodyLength`, `MaxNameLength`) consumed by services and by client composers. Part of the guard/limits prompt |
| F15 | Handler policy attributes: all 98 have encryption+timeout+rate limit; 14 distinct rate-limit pairs and two timeouts (5 s x87, 10 s x8) without a documented rule | handlers | Leave; add a table to `handlers-and-middleware.md` only if it drifts |

## 5. Structure, registration, tests

- One type per file, namespaces `Nx.Contracts.<Area>.C2S|S2C` for packets and `Nx.Contracts.<Area>` for DTOs/enums: consistent. Omnichannel groups DTOs in subfolders (`Inbox/`, `Routing/`, ...), others are flat: harmless, leave. `MutationResult` sits at the `Common` root with no `S2C` folder (its manifest line reads `Common.MutationResult`): harmless.
- Registration: packets are source-generated (`[Packet] [GenerateFormatter]`); handlers are registered by a **manual list of 14 `MapHandlers` calls** in `server/Nx.Host/Startup.cs:159-219`, each behind an `is not null` service guard. A new handler class that is not added there is silently dead, and no test asserts "every C2S manifest packet has a mapped handler". Add that parity test (Prompt 121).
- The golden manifest only pins **top-level packet fields**: `WireManifestGoldenTests.cs` iterates `type.GetProperties(... DeclaredOnly)` on packet types (BuildManifest). Nested `*Wire` DTO fields (27 DTOs, e.g. `MessageWire` 22 fields, `RoomSummaryWire` 23) are **not pinned**; a reordered or retyped DTO field passes the golden test. Extend the manifest to list DTOs (Prompt 121).
- Hard rules the manifest tests encode (must be updated in the same PR as any change): golden equality (`WireManifestGoldenTests.cs:18-33`), unique opcodes + contiguous orders (`ProtocolContractGuardTests.cs:66, 822`), band tests (`:109, :135, :290, :372, :398`), per-area round-trip tests (`:161, :316, :424, :882`; there is **no Omnichannel round-trip test**), Omnichannel hygiene (`OmnichannelContractHygieneTests.cs:17, 32`).
- Doc comments: every packet has a summary; wire members are documented. Fine.

## 6. Docs and skills that go stale

| File:line | Stale wording |
|:--|:--|
| `AGENTS.md` (Locked Architecture, "Wire protocol" bullet) | still correct (exact-equality version handshake); no append-only sentence found in the file. `prompt-author/SKILL.md:19` and `prompt-orchestrate/SKILL.md:35` treat the manifest as a shared file: still valid |
| `.agents/skills/do-not-do/SKILL.md:57` | "Reorder, renumber, retype, or remove a shipped `[SerializeOrder]` field, or reuse or change an opcode" |
| `.agents/skills/review-gates/SKILL.md:23, 66-71, 88` | additive-only table, "Golden updated (appends only)", "non-append without the breaking-change process" |
| `.agents/skills/nalix-core/SKILL.md:31-36` and `reference/packets-and-opcodes.md` ("Wire evolution" table, "Never reorder or compact a band", gaps remark) | shipped-frozen rule |
| `.agents/skills/testing/SKILL.md:23, 70` and `reference/wire-and-privacy.md:21-26` | golden = append-only, `NX_UPDATE_GOLDEN` additive regeneration |
| `CONTRIBUTING.md:12`, `.github/pull_request_template.md:26` | "Never reorder, renumber, retype, or remove shipped ... never reuse retired opcodes" |
| `contracts/Nx.Contracts.{Identity,Chat,Storage,Omnichannel}/*OpCode.cs:8` | "Values are frozen once shipped; append only" |
| `.agents/skills/nalix-core/reference/protocol-version.md:12` | "Bump `WireProtocol.Version` when any packet/opcode is added, retired, or replaced" (owner: stays 1 during development) |
| `.agents/skills/testing/reference/wire-and-privacy.md:19` | describes a `RetiredOpcodes` list the test checks; no such list exists in the repo (`grep -rn RetiredOpcodes` finds only this line) |
| `.agents/skills/omnichannel/reference/contract-names.md` | table of the prompt-24 cleanup; add the later renames in the Omnichannel prompts |
| `.agents/skills/admin-portal/SKILL.md`, `identity-and-deployment/reference/sessions-provisioning-authz.md` | cite `SessionRevoked`/`MemberPermissionsChanged` (renamed in prompt 120) |

New rule to write: before the first public release packets, fields, opcodes and names may be removed, renamed or renumbered, provided the manifest, tests, handlers, clients and docs change in the same PR and `WireProtocol.Version` stays 1; `WireHello`, `WireHelloReply` and `MutationResult` stay frozen so version negotiation and generic acks always decode; the strict-append regime returns at the first release tag.

## 7. Prioritised refactor plan (each item = one PR, one contracts area, end to end)

| Prompt | Title | Area | Files (est.) | Sequence |
|:--|:--|:--|--:|:--|
| **120** | Identity wire cleanup: `Event` suffix on the two Identity pushes, drop unread legacy `Role`/`Capabilities` from both auth replies, `PushDeviceId`; flip the append-only policy in docs/skills/OpCode comments | Identity + docs | ~55 | now |
| 121 | Contract guards: manifest also pins nested `*Wire` DTO fields and enums; test "every C2S has exactly one mapped handler and every event has a sender"; Omnichannel round-trip test; `WireLimits` constants | Common + tests | ~12 | now, parallel with 120 (only the manifest/test files overlap: rebase) |
| 122 | Identity roles/principal: `RoleGrantWire` replaces parallel `RoleSlugs`+`RoleExpiresAtUnixMs`; `UpsertCustomRole`/`DeleteCustomRole` -> `...OrganizationRole`; shared `SessionPrincipalWire` for the two auth replies | Identity | ~35 | after 120 |
| 123 | Chat DTOs: `MutualGroupWire` for `ListMutualGroupsReply`; `AttachmentWire` (Common) in `MessageWire`; `SenderId`->`SenderMemberId`, `AuthorId`->`AuthorMemberId`; `Limited`->`HasMore`; `SendFriendRequest.Source` -> enum | Chat (+Common) | ~40 | after 121, parallel with 122 (different areas; both touch manifest lines, rebase) |
| 124 | Omnichannel dead wire: delete `QueryConversations` pair + `ConversationQueryWire` (+unused filter enums); owner decisions on `ReorderTags`, quick-reply topic CRUD, `RecallMessage` | Omnichannel | ~25 | **after 116 and 117 merge** |
| 125 | Omnichannel naming: `SendReply` -> `SendChannelMessage`, `Limited` -> `HasMore`, shared `AttachmentWire` in `ChannelMessageWire`, rewrite `contract-names.md`, Omnichannel OpCode comment | Omnichannel | ~30 | after 124 |
| 126 | Client senders for the kept Omnichannel packets as their UI lands (`BulkMarkConversationsRead` first): one tiny prompt per UI feature, not a contracts prompt | Omnichannel client | ~8 each | with UI work |

Not scheduled: Storage (5 packets, consistent), Common (3 frozen packets).

## 8. Leave as is (and why)

- All opcode values and band layout (section 3): renumbering is churn without a gain.
- `WireHello`, `WireHelloReply`, `MutationResult` shapes (frozen on purpose; `WireHello.Platform/Build` unused by the server is acceptable).
- `Sync*`/`List*`/`Get*` verbs (N9), shared replies `OpenRoomReply`/`PostMessageReply` (N10), `Upsert*` reply shapes (N11), boolean toggles (N6), colour encodings (F6), `ConversationLabel*` vs Omnichannel conversation (N4, unless the owner wants it).
- `ListOrganizationMembers` vs `ListMembersForAdmin` (N7), `ServerProbeStatus` in Common (F12), Omnichannel sub-folders, the Chat/Omnichannel `Seq` names (F7), per-handler rate-limit pairs (F15).
- Cursor field names (different keyset columns), Guid ids, `Int64 ...UnixMs` timestamps, `Guid.Empty`/`0` sentinels instead of nullable: all already uniform and correct.

Owner questions: (Q1) delete `QueryConversations`? (Q2) keep `RecallMessage`, `ReorderTags`, quick-reply topics, `TakeConversation` without UI? (Q3) is `HomeNodeWebSocketUrl` still planned for SaaS sharding (no client consumer today)? (Q4) is `MemberPermissionsChanged.PermissionEpoch` meant for client-side ordering (no reader today)?

## 9. Full matrix

Legend: Server = handler file for C2S, number of server files that send the packet for S2C; Client = referenced under `client/` , `ui/`, `app/` or `wasm/`; Tests: `I(n)` = n test files name the packet (or its `...Async` client method), `R` = named in `ProtocolContractGuardTests` round-trip. Replies are normally exercised through their request.

| Opcode | Packet | Dir | Fields | Server (handler / sender) | Client (Nx.Socket) | Tests (I=integration/unit by name, R=wire round-trip) |
|:--|:--|:--|--:|:--|:--|:--|
| 0x1004 | AuthenticateSession | C2S | 2 | handler `IdentityHandlers.cs` | yes | I(10) R |
| 0x1005 | AuthenticateSessionReply | S2C | 11 | 1 file(s) | yes | R |
| 0x1006 | SignOutSession | C2S | 1 | handler `IdentityHandlers.cs` | yes | I(3) R |
| 0x1008 | RevokeDeviceSession | C2S | 2 | handler `IdentityHandlers.cs` | yes | I(12) R |
| 0x100A | SignInWithPassword | C2S | 5 | handler `IdentityHandlers.cs` | yes | I(23) R |
| 0x100B | SignInWithPasswordReply | S2C | 13 | 1 file(s) | yes | **none** |
| 0x100C | ProvisionMember | C2S | 6 | handler `IdentityHandlers.cs` | yes | I(6) |
| 0x100D | ProvisionMemberReply | S2C | 2 | 1 file(s) | yes | **none** |
| 0x100E | ChangeOwnPassword | C2S | 3 | handler `IdentityHandlers.cs` | yes | I(6) |
| 0x1010 | ListOrganizationRoles | C2S | 1 | handler `OrganizationRbacHandlers.cs` | yes | I(25) |
| 0x1011 | ListOrganizationRolesReply | S2C | 2 | 1 file(s) | yes | **none** |
| 0x1012 | UpsertCustomRole | C2S | 5 | handler `OrganizationRbacHandlers.cs` | yes | I(8) R |
| 0x1013 | UpsertCustomRoleReply | S2C | 2 | 1 file(s) | yes | **none** |
| 0x1014 | DeleteCustomRole | C2S | 1 | handler `OrganizationRbacHandlers.cs` | yes | I(6) |
| 0x1016 | SetMemberRoles | C2S | 3 | handler `OrganizationRbacHandlers.cs` | yes | I(12) R |
| 0x1018 | ListOrganizationMembers | C2S | 1 | handler `IdentityHandlers.cs` | yes | I(13) R |
| 0x1019 | ListOrganizationMembersReply | S2C | 2 | 1 file(s) | yes | I(1) R |
| 0x101A | GetMemberProfile | C2S | 1 | handler `IdentityHandlers.cs` | yes | I(4) R |
| 0x101B | GetMemberProfileReply | S2C | 2 | 1 file(s) | yes | **none** |
| 0x101C | UpdateOwnProfile | C2S | 9 | handler `IdentityHandlers.cs` | yes | I(6) R |
| 0x101D | UpdateOwnProfileReply | S2C | 2 | 1 file(s) | yes | **none** |
| 0x1020 | RegisterPushDevice | C2S | 5 | handler `PushDeviceHandlers.cs` | yes | I(3) |
| 0x1021 | RegisterPushDeviceReply | S2C | 2 | 1 file(s) | yes | I(1) |
| 0x1022 | UnregisterPushDevice | C2S | 1 | handler `PushDeviceHandlers.cs` | yes | I(3) |
| 0x1030 | ListAuditLog | C2S | 7 | handler `AuditLogHandlers.cs` | yes | I(14) |
| 0x1031 | ListAuditLogReply | S2C | 3 | 1 file(s) | yes | I(2) |
| 0x1032 | ListMembersForAdmin | C2S | 1 | handler `MemberAdminHandlers.cs` | yes | I(9) |
| 0x1033 | ListMembersForAdminReply | S2C | 2 | 1 file(s) | yes | I(2) |
| 0x1034 | SetMemberDisabled | C2S | 2 | handler `MemberAdminHandlers.cs` | yes | I(4) |
| 0x1036 | UpdateMemberByAdmin | C2S | 3 | handler `MemberAdminHandlers.cs` | yes | I(2) |
| 0x1038 | ResetMemberPassword | C2S | 2 | handler `MemberAdminHandlers.cs` | yes | I(4) |
| 0x103A | ListMemberDeviceSessions | C2S | 1 | handler `MemberAdminHandlers.cs` | yes | I(2) |
| 0x103B | ListMemberDeviceSessionsReply | S2C | 2 | 1 file(s) | yes | I(1) |
| 0x1200 | SessionRevoked | S2C | 2 | 4 file(s) | yes | I(13) R |
| 0x1202 | MemberPermissionsChanged | S2C | 3 | 4 file(s) | yes | I(3) R |
| 0x2000 | OpenDirectRoom | C2S | 1 | handler `ChatHandlers.cs` | yes | I(5) R |
| 0x2001 | OpenRoomReply | S2C | 6 | 1 file(s) | yes | R |
| 0x2002 | CreateChannel | C2S | 5 | handler `ChatHandlers.cs` | yes | I(20) R |
| 0x2004 | JoinPublicChannel | C2S | 1 | handler `ChatHandlers.cs` | yes | I(4) R |
| 0x2006 | AddRoomMembers | C2S | 2 | handler `ChatHandlers.cs` | yes | I(13) R |
| 0x2008 | LeaveRoom | C2S | 1 | handler `ChatHandlers.cs` | yes | I(7) R |
| 0x2010 | SendMessage | C2S | 7 | handler `ChatHandlers.cs` | yes | I(16) R |
| 0x2011 | SendMessageReply | S2C | 6 | 1 file(s) | yes | R |
| 0x2012 | MarkRoomRead | C2S | 2 | handler `ChatHandlers.cs` | yes | I(7) R |
| 0x2020 | SyncRooms | C2S | 1 | handler `ChatHandlers.cs` | yes | I(11) R |
| 0x2021 | SyncRoomsReply | S2C | 2 | 1 file(s) | yes | R |
| 0x2022 | SyncRoom | C2S | 3 | handler `ChatHandlers.cs` | yes | I(8) R |
| 0x2023 | SyncRoomReply | S2C | 5 | 1 file(s) | yes | R |
| 0x2024 | GetRoomHistory | C2S | 3 | handler `ChatHandlers.cs` | yes | I(3) R |
| 0x2025 | GetRoomHistoryReply | S2C | 4 | 1 file(s) | yes | R |
| 0x2030 | SyncConversationLabels | C2S | 1 | handler `ChatHandlers.cs` | yes | I(2) R |
| 0x2031 | SyncConversationLabelsReply | S2C | 2 | 1 file(s) | yes | R |
| 0x2032 | UpsertConversationLabel | C2S | 5 | handler `ChatHandlers.cs` | yes | I(1) R |
| 0x2033 | UpsertConversationLabelReply | S2C | 2 | 1 file(s) | yes | R |
| 0x2034 | DeleteConversationLabel | C2S | 1 | handler `ChatHandlers.cs` | yes | I(1) R |
| 0x2036 | SetRoomConversationLabels | C2S | 2 | handler `ChatHandlers.cs` | yes | I(1) R |
| 0x2040 | ListRoomMembers | C2S | 1 | handler `ChatHandlers.Management.cs` | yes | I(5) R |
| 0x2041 | ListRoomMembersReply | S2C | 3 | 1 file(s) | yes | **none** |
| 0x2042 | RemoveRoomMember | C2S | 2 | handler `ChatHandlers.Management.cs` | yes | I(4) R |
| 0x2044 | SetRoomMemberRole | C2S | 3 | handler `ChatHandlers.Management.cs` | yes | I(6) R |
| 0x2046 | UpdateRoomProfile | C2S | 4 | handler `ChatHandlers.Management.cs` | yes | I(6) R |
| 0x2048 | UpdateRoomManagement | C2S | 5 | handler `ChatHandlers.Management.cs` | yes | I(10) R |
| 0x204A | DeleteRoom | C2S | 1 | handler `ChatHandlers.Management.cs` | yes | I(7) R |
| 0x204C | SetRoomPreference | C2S | 4 | handler `ChatHandlers.Management.cs` | yes | I(8) R |
| 0x204E | ClearRoomHistory | C2S | 2 | handler `ChatHandlers.Management.cs` | yes | I(9) R |
| 0x2050 | SetMessagePinned | C2S | 3 | handler `ChatHandlers.Management.cs` | yes | I(6) R |
| 0x2052 | SearchRoomMessages | C2S | 6 | handler `ChatHandlers.Management.cs` | yes | I(10) R |
| 0x2053 | SearchRoomMessagesReply | S2C | 3 | 1 file(s) | yes | **none** |
| 0x2054 | ListMutualGroups | C2S | 1 | handler `ChatHandlers.Management.cs` | yes | I(2) R |
| 0x2055 | ListMutualGroupsReply | S2C | 3 | 1 file(s) | yes | **none** |
| 0x2056 | ListRoomBoardItems | C2S | 1 | handler `ChatHandlers.Management.cs` | yes | I(4) R |
| 0x2057 | ListRoomBoardItemsReply | S2C | 3 | 1 file(s) | yes | **none** |
| 0x2058 | UpsertRoomBoardItem | C2S | 7 | handler `ChatHandlers.Management.cs` | yes | I(9) R |
| 0x2059 | UpsertRoomBoardItemReply | S2C | 2 | 1 file(s) | yes | **none** |
| 0x205A | DeleteRoomBoardItem | C2S | 2 | handler `ChatHandlers.Management.cs` | yes | I(5) R |
| 0x2060 | SyncContacts | C2S | 1 | handler `ChatHandlers.Contacts.cs` | yes | I(4) R |
| 0x2061 | SyncContactsReply | S2C | 6 | 1 file(s) | yes | R |
| 0x2062 | SendFriendRequest | C2S | 3 | handler `ChatHandlers.Contacts.cs` | yes | I(6) R |
| 0x2063 | SendFriendRequestReply | S2C | 3 | 1 file(s) | yes | R |
| 0x2064 | RespondFriendRequest | C2S | 2 | handler `ChatHandlers.Contacts.cs` | yes | I(9) R |
| 0x2066 | CancelFriendRequest | C2S | 1 | handler `ChatHandlers.Contacts.cs` | yes | I(8) R |
| 0x2068 | RemoveFriend | C2S | 1 | handler `ChatHandlers.Contacts.cs` | yes | I(6) R |
| 0x206A | SendRoomInvitation | C2S | 2 | handler `ChatHandlers.Contacts.cs` | yes | I(6) R |
| 0x206C | RespondRoomInvitation | C2S | 2 | handler `ChatHandlers.Contacts.cs` | yes | I(9) R |
| 0x206E | SetStrangerMessagingPrivacy | C2S | 1 | handler `ChatHandlers.Contacts.cs` | yes | I(6) R |
| 0x2800 | RoomTimelineEvent | S2C | 4 | 1 file(s) | yes | I(3) R |
| 0x2801 | RoomListChangedEvent | S2C | 5 | 1 file(s) | yes | I(1) R |
| 0x2802 | ConversationLabelsChangedEvent | S2C | 1 | 1 file(s) | yes | I(1) R |
| 0x2803 | ContactsChangedEvent | S2C | 2 | 1 file(s) | yes | I(1) R |
| 0x4000 | StartZaloQrLogin | C2S | 1 | handler `OmnichannelHandlers.cs` | yes | I(6) |
| 0x4001 | StartZaloQrLoginReply | S2C | 2 | 1 file(s) | yes | I(2) |
| 0x4002 | CancelZaloQrLogin | C2S | 1 | handler `OmnichannelHandlers.cs` | yes | I(5) |
| 0x4004 | ListChannelAccounts | C2S | 1 | handler `OmnichannelHandlers.cs` | yes | I(12) |
| 0x4005 | ListChannelAccountsReply | S2C | 3 | 1 file(s) | yes | I(5) |
| 0x4006 | DisconnectChannelAccount | C2S | 1 | handler `OmnichannelHandlers.cs` | yes | I(5) |
| 0x4008 | ReconnectChannelAccount | C2S | 1 | handler `OmnichannelHandlers.cs` | yes | I(4) |
| 0x400A | SetChannelAccountManager | C2S | 2 | handler `OmnichannelHandlers.cs` | yes | I(10) |
| 0x4010 | SyncConversations | C2S | 1 | handler `OmnichannelHandlers.cs` | yes | I(10) |
| 0x4011 | SyncConversationsReply | S2C | 2 | 1 file(s) | yes | I(2) |
| 0x4012 | SyncConversation | C2S | 3 | handler `OmnichannelHandlers.cs` | yes | I(7) |
| 0x4013 | SyncConversationReply | S2C | 5 | 1 file(s) | yes | I(2) |
| 0x4014 | SendReply | C2S | 5 | handler `OmnichannelHandlers.cs` | yes | I(6) |
| 0x4015 | PostMessageReply | S2C | 4 | 1 file(s) | yes | I(1) |
| 0x4016 | AddInternalNote | C2S | 3 | handler `OmnichannelHandlers.cs` | yes | I(4) |
| 0x4018 | SetConversationAssignees | C2S | 2 | handler `OmnichannelHandlers.cs` | yes | I(13) |
| 0x401A | SetConversationState | C2S | 2 | handler `OmnichannelHandlers.cs` | yes | I(8) |
| 0x401C | MarkConversationRead | C2S | 2 | handler `OmnichannelHandlers.cs` | yes | I(11) |
| 0x4020 | GetRoutingSettings | C2S | 1 | handler `OmnichannelRoutingHandlers.cs` | yes | I(3) |
| 0x4021 | GetRoutingSettingsReply | S2C | 2 | 1 file(s) | yes | I(2) |
| 0x4022 | SetRoutingSettings | C2S | 2 | handler `OmnichannelRoutingHandlers.cs` | yes | I(3) |
| 0x4024 | ListAgentAvailability | C2S | 1 | handler `OmnichannelRoutingHandlers.cs` | **NONE** | I(1) |
| 0x4025 | ListAgentAvailabilityReply | S2C | 2 | 1 file(s) | **NONE** | I(1) |
| 0x4026 | SetAgentAvailability | C2S | 2 | handler `OmnichannelRoutingHandlers.cs` | **NONE** | I(1) |
| 0x4028 | TakeConversation | C2S | 1 | handler `OmnichannelRoutingHandlers.cs` | **NONE** | I(2) |
| 0x402A | ResetRoutingCycle | C2S | 1 | handler `OmnichannelRoutingHandlers.cs` | yes | I(2) |
| 0x4030 | ListTags | C2S | 1 | handler `OmnichannelTagHandlers.cs` | yes | I(5) |
| 0x4031 | ListTagsReply | S2C | 2 | 1 file(s) | yes | I(2) |
| 0x4032 | UpsertTag | C2S | 3 | handler `OmnichannelTagHandlers.cs` | yes | I(5) |
| 0x4033 | UpsertTagReply | S2C | 2 | 1 file(s) | yes | I(2) |
| 0x4034 | ArchiveTag | C2S | 2 | handler `OmnichannelTagHandlers.cs` | yes | I(5) |
| 0x4036 | SetConversationTags | C2S | 2 | handler `OmnichannelTagHandlers.cs` | yes | I(12) |
| 0x4038 | BulkTagConversations | C2S | 3 | handler `OmnichannelTagHandlers.cs` | yes | I(5) |
| 0x4039 | BulkTagConversationsReply | S2C | 2 | 1 file(s) | yes | I(1) |
| 0x403A | ReorderTags | C2S | 1 | handler `OmnichannelTagHandlers.cs` | **NONE** | I(1) |
| 0x4040 | ListQuickReplies | C2S | 1 | handler `OmnichannelQuickReplyHandlers.cs` | yes | I(5) |
| 0x4041 | ListQuickRepliesReply | S2C | 3 | 1 file(s) | yes | I(2) |
| 0x4042 | UpsertQuickReply | C2S | 1 | handler `OmnichannelQuickReplyHandlers.cs` | yes | I(7) |
| 0x4043 | UpsertQuickReplyReply | S2C | 2 | 1 file(s) | yes | I(2) |
| 0x4044 | DeleteQuickReply | C2S | 1 | handler `OmnichannelQuickReplyHandlers.cs` | yes | I(6) |
| 0x4046 | UpsertQuickReplyTopic | C2S | 1 | handler `OmnichannelQuickReplyHandlers.cs` | **NONE** | I(1) |
| 0x4047 | UpsertQuickReplyTopicReply | S2C | 2 | 1 file(s) | **NONE** | I(1) |
| 0x4048 | DeleteQuickReplyTopic | C2S | 1 | handler `OmnichannelQuickReplyHandlers.cs` | **NONE** | I(1) |
| 0x4050 | QueryConversations | C2S | 4 | handler `OmnichannelInboxHandlers.cs` | **NONE** | **none** |
| 0x4051 | QueryConversationsReply | S2C | 5 | 1 file(s) | **NONE** | **none** |
| 0x4052 | GetContact | C2S | 1 | handler `OmnichannelInboxHandlers.cs` | yes | I(9) |
| 0x4053 | GetContactReply | S2C | 2 | 1 file(s) | yes | I(1) |
| 0x4054 | UpdateContact | C2S | 3 | handler `OmnichannelInboxHandlers.cs` | yes | I(7) |
| 0x4056 | BulkMarkConversationsRead | C2S | 1 | handler `OmnichannelInboxHandlers.cs` | **NONE** | **none** |
| 0x4057 | BulkMarkConversationsReadReply | S2C | 2 | 1 file(s) | **NONE** | **none** |
| 0x4062 | RecallMessage | C2S | 2 | handler `OmnichannelMessageActionHandlers.cs` | **NONE** | I(2) |
| 0x4064 | ReactMessage | C2S | 3 | handler `OmnichannelMessageActionHandlers.cs` | **NONE** | I(2) |
| 0x4066 | SendTyping | C2S | 1 | handler `OmnichannelMessageActionHandlers.cs` | **NONE** | I(4) |
| 0x4800 | ZaloQrLoginUpdatedEvent | S2C | 6 | 1 file(s) | yes | I(3) |
| 0x4801 | ChannelAccountStatusChangedEvent | S2C | 1 | 1 file(s) | yes | I(4) |
| 0x4802 | ChannelMessageEvent | S2C | 1 | 1 file(s) | yes | I(4) |
| 0x4803 | ConversationChangedEvent | S2C | 1 | 1 file(s) | yes | I(2) |
| 0x4804 | AgentAvailabilityChangedEvent | S2C | 1 | 1 file(s) | **NONE** | **none** |
| 0x4805 | TagsChangedEvent | S2C | 1 | 1 file(s) | yes | I(1) |
| 0x4806 | QuickRepliesChangedEvent | S2C | 1 | 1 file(s) | yes | I(2) |
| 0x4807 | ContactChangedEvent | S2C | 1 | 1 file(s) | yes | I(3) |
| 0x4808 | RoutingSettingsChangedEvent | S2C | 1 | 1 file(s) | yes | I(4) |
| 0x6000 | RequestObjectUpload | C2S | 7 | handler `StorageHandlers.cs` | yes | I(3) R |
| 0x6001 | RequestObjectUploadReply | S2C | 5 | 1 file(s) | yes | R |
| 0x6002 | CompleteObjectUpload | C2S | 1 | handler `StorageHandlers.cs` | yes | I(3) R |
| 0x6004 | RequestObjectDownload | C2S | 1 | handler `StorageHandlers.cs` | yes | I(2) R |
| 0x6005 | RequestObjectDownloadReply | S2C | 8 | 1 file(s) | yes | R |
| 0x7F00 | MutationResult | S2C | 2 | 2 file(s) | yes | I(7) R |
| 0x7F01 | WireHello | C2S | 3 | handler `WireHelloHandlers.cs` | yes | I(3) R |
| 0x7F02 | WireHelloReply | S2C | 2 | 1 file(s) | yes | I(1) R |
