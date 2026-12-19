# 186 — Retire Omnichannel packets no client sends or reads, and trim unread Omnichannel wire fields

> **Coordinator decisions (binding):**
> - Retire `BulkMarkConversationsRead`, `ReorderTags`, quick-reply topics, `TakeConversation`, Omnichannel `RecallMessage` and `SendTyping`, and the listed unused fields; rename `PostMessageReply` to `SendChannelMessageReply`. Also delete the now-dead Zalo connector recall/typing command handlers instead of listing them.
> - KEEP agent availability (`ListAgentAvailability`, `SetAgentAvailability`, `AgentAvailabilityChangedEvent`, `AgentAvailabilityWire`, `AgentAvailabilityService`): load-based distribution needs it; a later prompt adds the UI.
> - Dev phase: add migration `0018` dropping `quick_reply_topic` and `quick_reply.topic_id`, and update the migration-list tests and the schema-catalog snapshot. `OmnichannelSql` may be edited only for the topic SQL.
> - Starts only after 182, 187 and 190 are merged; WireProtocol.Version stays 1; golden manifests updated in the same PR.
> - Never rebase: wherever this prompt says "rebase", merge origin/master instead. Re-measure line counts on current master (183 and possibly 182 have merged).
> - Never raise a budget (new or lowered budgets are fine); never write the abbreviation "Org"; no `Nx` type prefix.


> **Type:** refactor
> **Scope:** `shared: wire contracts / Omnichannel` — `contracts/Nx.Contracts.Omnichannel` (9 C2S + 4 S2C packets, 3 DTOs deleted; 1 reply renamed; 8 fields removed), the server chain behind them (`server/Nx.{Abstractions,Domain,Application,Infrastructure,Handlers,Host}`), `client/Nx.Socket` (field mapping only), `app/Nx.Shell` (compile fixes only), tests, golden manifests, skill text.
> **Depends on:** **182** (`fix/182-chat-reactions-and-mentions-followups`, must be merged first: it creates `tests/app/Nx.UI.Tests/ClientGuardCoverageTests.cs` which exempts `BulkMarkConversationsRead` and `ReorderTags` as "no client caller on master", and edits `ComposerLimitsTests.cs` line 79 that references `BulkMarkConversationsRead.MaxConversationIds`). Independent of **183** and **185** (no shared file, see Constraints). Runs in parallel with **186b** (Chat/Identity/Storage contracts only; golden-file hunks do not overlap, rebase the later one on conflict).
> **Branch:** `refactor/186-retire-unused-omnichannel-wire`
> **Migration:** none. Do NOT add or edit anything under `server/Nx.Infrastructure/Migrations/` (0017 belongs to prompt 183). Orphaned tables/columns (`quick_reply_topic`, `quick_reply.topic_id`) are left in the baseline and listed in the PR description. **Contracts / wire:** yes, deliberate breaking change (owner policy 2026-12-19: wire contracts and DB may change freely in development; `WireProtocol.Version` stays `1`). **New packages:** none.
> **Declared paths:**
> - `contracts/Nx.Contracts.Omnichannel/**`
> - `server/Nx.Abstractions/Omnichannel/**`
> - `server/Nx.Abstractions/Persistence/Omnichannel/{IInboxQueryStore,IQuickReplyStore,ITagStore,IAgentAvailabilityStore,IMessageActionStore}.cs`
> - `server/Nx.Domain/Omnichannel/QuickReplies/QuickReplyRecords.cs`
> - `server/Nx.Application/Omnichannel/{Inbox/InboxService.cs,QuickReplies/QuickReplyService.cs,Tags/TagService.cs,OmnichannelService.cs}`
> - `server/Nx.Application/Omnichannel/Routing/{AgentAvailabilityService,ConversationTakeService,RoutingService,RoutingEventPublisher}.cs`
> - `server/Nx.Application/Omnichannel/Messaging/MessageActionService.cs`
> - `server/Nx.Infrastructure/Persistence/Omnichannel/{InboxQuerySql,PostgresInboxQueryStore,QuickReplySql,PostgresQuickReplyStore,PostgresTagStore,TagSql,PostgresAgentAvailabilityStore,RoutingSql,PostgresMessageActionStore}.cs`
> - `server/Nx.Handlers/Omnichannel/{OmnichannelHandlers,OmnichannelInboxHandlers,OmnichannelQuickReplyHandlers,OmnichannelRoutingHandlers,OmnichannelTagHandlers,OmnichannelMessageActionHandlers}.cs`
> - `server/Nx.Handlers/Internal/OmnichannelWireMapper.cs`
> - `server/Nx.Handlers/Realtime/{OmnichannelRealtimeNotifier,RealtimePublisher,RealtimeFailureLog}.cs`
> - `server/Nx.Host/Composition/OmnichannelComposition.cs`
> - `client/Nx.Socket/Session/{SocketSession.Omnichannel,SocketSession.QuickReplies,SocketSession.ChannelContacts}.cs`
> - `client/Nx.Socket/Omnichannel/{QuickReplies,ChannelContacts,ConversationSnapshot,SyncConversationOutcome}.cs`
> - `app/Nx.Shell/Services/{OmnichannelModelMapper,SocketWorkspaceSession.Omnichannel,ChannelContactSessionService}.cs` (compile fixes for removed snapshot fields only)
> - `tests/contracts/Nx.Contracts.Tests/{wire-manifest.v1.txt,wire-dto-manifest.v1.txt,c2s-bounds.v1.txt,ProtocolContractGuardTests.cs,WireNamingConventionTests.cs,OmnichannelContractHygieneTests.cs}`
> - `tests/server/**` (only the files named in Task 9)
> - `tests/client/Nx.Socket.Tests/**`, `tests/app/Nx.UI.Tests/{ComposerLimitsTests.cs,ClientGuardCoverageTests.cs,Session/ChannelContactSessionServiceTests.cs,Session/ChannelContactAndAccountBehaviourTests.cs,Session/SessionTestDoubles.cs,Session/ChannelRoomStateBehaviourTests.cs,SocketWorkspaceOmnichannelTests.cs}`
> - `.agents/skills/omnichannel/reference/{contract-names.md,routing-and-inbox.md}`, `.agents/skills/nalix-core/reference/packets-and-opcodes.md`

## Context

Prompt 115 (Finding "Out of scope") and 126 explicitly parked 16 packets that have a server handler but no client sender or receiver; the owner has now ruled that wire contracts and DB may change freely, so they are retired. Each retired packet is verified below as never constructed or consumed by `client/`, `ui/`, `app/`, `wasm/` or `satellites/`. Same prompt also removes Omnichannel wire fields that the client maps into a snapshot but no UI, app or portal code ever reads, and renames the one reply that breaks the `<Request>Reply` convention. `AGENTS.md`: "no speculative packets" — a packet is re-added in the prompt that ships its UI. Per-verb write packets are unchanged (no verb is merged).

## Findings

All verified on `origin/master` @ `8fc28717`.

**A. Packets with a server handler and no client sender (namespace-aware: grep over `client ui app wasm satellites` returns 0 for the Omnichannel type).**

| Packet (opcode) | Evidence of no caller | Server chain to delete |
|:--|:--|:--|
| `C2S.BulkMarkConversationsRead` 0x4056 + `S2C.BulkMarkConversationsReadReply` 0x4057 | only `server/Nx.Handlers/Omnichannel/OmnichannelInboxHandlers.cs`, `ComposerLimitsTests.cs:79`, bounds tests; `ClientGuardCoverageTests` (182) exempts it as "no client caller on master"; the client marks read with `MarkConversationRead` 0x401C (`SocketSession.Omnichannel.cs:97`, `SocketWorkspaceSession.Omnichannel.cs:284`) | `IInboxService.BulkMarkReadAsync` (`IInboxService.cs:45`), `InboxService.cs:184`, `IInboxQueryStore.cs:85`, `PostgresInboxQueryStore.cs:147`, `InboxQuerySql.cs:118` (`BulkMarkRead`), `BulkReadOutcome`, `InMemoryInboxQueryStore` |
| `C2S.ReorderTags` 0x403A | only `OmnichannelTagHandlers.cs`, tests; 182 exempts it | `ITagService.ReorderAsync` (`ITagService.cs:45`), `TagService.cs:135`, `ITagStore.cs:46`, `PostgresTagStore.cs:151`, its SQL in `TagSql`, `InMemoryTagStore` |
| `C2S.UpsertQuickReplyTopic` 0x4046 + `S2C.UpsertQuickReplyTopicReply` 0x4047, `C2S.DeleteQuickReplyTopic` 0x4048, `ListQuickRepliesReply.Topics` (field 1), `QuickReplyTopicWire`, `QuickReplyWire.TopicId` (field 3) | client never sends topic CRUD; `client/Nx.Socket/Session/SocketSession.QuickReplies.cs:52,87` and `Omnichannel/QuickReplies.cs:16` only round-trip `TopicId`; no AXAML/ViewModel/portal reads a topic (grep `Topic` in `ui app wasm` returns only chat-room topics) | `IQuickReplyService.UpsertTopicAsync/DeleteTopicAsync` (`IQuickReplyService.cs:78,87`), `QuickReplyTopicUpsertOutcome` (`:32`), `QuickReplyService.cs:220,258` + topic checks at `:149,:324`, `IQuickReplyStore.cs:45,52` (+ `GetTopicAsync`, `ListTopicsAsync`), `PostgresQuickReplyStore.cs:172,197` + topic reader at `:292` + `AddNullable(..TopicId..)` at `:104,:120`, `QuickReplySql.UpsertTopic/DeleteTopic/...Topic*`, `QuickReplyRecords.cs:39` (`TopicId`), `OmnichannelWireMapper.cs:327,360,391`, `InMemoryQuickReplyStore` |
| `C2S.ListAgentAvailability` 0x4024 + `S2C.ListAgentAvailabilityReply` 0x4025, `C2S.SetAgentAvailability` 0x4026, `S2C.AgentAvailabilityChangedEvent` 0x4804, `AgentAvailabilityWire` | zero client/ui/app/wasm refs; **needs coordinator decision D1** | `IAgentAvailabilityService`, `AgentAvailabilityService.cs`, `IRoutingService.cs:30,33`, `RoutingService.cs:57-62`, `RoutingEventPublisher.PublishAvailabilityChangedAsync` (`:72`), `IOmnichannelRealtimeNotifier.PublishAgentAvailabilityChangedAsync` (`:35`), `RealtimePublisher.cs:159`, `OmnichannelRealtimeNotifier.cs`, `RealtimeFailureLog.cs:25` (`AgentAvailabilityChanged`), `AgentAvailabilityResult` (`RoutingResults.cs:28`), `OmnichannelComposition.cs:~166` (`new AgentAvailabilityService(...)`), store writes `IAgentAvailabilityStore.SetAvailabilityAsync/GetAvailabilityAsync` + Postgres + `RoutingSql` + `InMemoryRoutingStore` (keep `ListAvailabilityAsync` and `GetLoadsAsync`: `RoutingEngine.cs:191,382` read them) |
| `C2S.TakeConversation` 0x4028 | zero client refs | `IConversationTakeService`, `ConversationTakeService.cs`, `IRoutingService.cs:36`, `RoutingService.cs:65`, `OmnichannelComposition.cs:174`. **Keep** `ConversationClaim` (used by `OutboundMessageService.cs:173`) |
| `C2S.RecallMessage` 0x4062 (Omnichannel), `C2S.SendTyping` 0x4066 (Omnichannel) | the name matches the *Chat* `RecallMessage` and `Presence.SendTyping` (Chat `SetTyping`), but `client/Nx.Socket/Session/SocketSession.ChatMessageActions.cs:7` imports `Nx.Contracts.Chat.C2S`; the only Omnichannel message-action sender is `ReactMessageAsync` (`SocketSession.Omnichannel.cs:110`) | `IOmnichannelService.RecallMessageAsync/SendTypingAsync` (`:73,:84`), `OmnichannelService.cs:119,132`, `IMessageActionService.cs:19,30`, `MessageActionService.cs:75,194` (+ `_typingSent` cache, `_seenSent` only if solely used by typing), handlers at `OmnichannelMessageActionHandlers.cs:34-89` (keep `ReactMessage` handler) |

**B. Wire fields mapped by server + client but read by no `ui/`, `app/`, `wasm/` code** (grep `\bName\b` over `ui app wasm` returns 0 for each; domain properties stay):

- `ConversationWire.HasPhone` (`OmnichannelWireMapper.cs:128`, `SocketSession.Omnichannel.cs:214`), `LastInboundAtUnixMs` (`:125` / `:212`), `WaitingSinceUnixMs` (`:127` / `:215`), `LastOutboundAtUnixMs` (`:129` / `:216`). `ConversationWire.ContactAvatarObjectId` IS used (`OmnichannelModelMapper.cs:53`) — keep.
- `ContactWire.Identities` (`OmnichannelWireMapper.cs:149-175`), `ContactIdentityWire` (whole DTO), `ContactWire.ProviderDisplayName` (`SocketSession.ChannelContacts.cs:62`, `ChannelContacts.cs:14`).
- `SyncConversationReply.HeadSeq` (`SocketSession.Omnichannel.cs:41`; `SocketWorkspaceSession.Omnichannel.cs` never reads it; the Chat sibling is handled in 186b).

**C. Naming.** `S2C.PostMessageReply` (0x4015) answers both `SendChannelMessage` (0x4014) and `AddInternalNote` (0x4016); its name is the only Omnichannel S2C type not `<Request>Reply`. Rename to `SendChannelMessageReply` (opcode and fields unchanged). Referenced in `OmnichannelHandlers.cs`, `SocketSession.Omnichannel.cs`, `OmnichannelWebSocketIntegrationTests.cs`, `wire-manifest.v1.txt`, skill docs. No `Org`/`Nx`/`Omni` prefixed Omnichannel contract type exists (`OmnichannelContractHygieneTests` already guards it).

**D. Suspected, verify before editing:** `OmnichannelDeferredSessionAdoptionIntegrationTests.cs` (7 hits), `RoutingSweepCharacterizationTests.cs`/`RoutingSweepSnapshotTests.cs` (9 hits each) and `SqlTenantIsolationGuardTests.cs` may reference deleted store methods only through the in-memory doubles; run `git grep -nwE "BulkMarkReadAsync|ReorderAsync|UpsertTopicAsync|DeleteTopicAsync|ListTopicsAsync|GetTopicAsync|SetAvailabilityAsync|GetAvailabilityAsync|TakeConversationAsync|ListAvailabilityAsync"` and fix every hit that is not `RoutingEngine`'s read path.

## Tasks

1. **Contracts, delete** (`contracts/Nx.Contracts.Omnichannel/`): `C2S/{BulkMarkConversationsRead,ReorderTags,UpsertQuickReplyTopic,DeleteQuickReplyTopic,ListAgentAvailability,SetAgentAvailability,TakeConversation,RecallMessage,SendTyping}.cs`; `S2C/{BulkMarkConversationsReadReply,UpsertQuickReplyTopicReply,ListAgentAvailabilityReply,AgentAvailabilityChangedEvent}.cs`; `QuickReplies/QuickReplyTopicWire.cs`; `Routing/AgentAvailabilityWire.cs`; `Contacts/ContactIdentityWire.cs`. Delete the matching `const ushort` lines from `OmnichannelOpCode.cs` (0x4024, 0x4025, 0x4026, 0x4028, 0x403A, 0x4046, 0x4047, 0x4048, 0x4056, 0x4057, 0x4062, 0x4066, 0x4804). Do not renumber or reuse any opcode.
2. **Contracts, fields** (renumber `[SerializeOrder]` contiguously from 0; `AllPackets_HaveUniqueStaticOpCodesAndContiguousExplicitSerializeOrders` enforces it):
   - `ListQuickRepliesReply`: `Status`, `QuickReplies` (was 0,1,2).
   - `QuickReplyWire`: remove `TopicId`; fields `QuickReplyId, Scope, OwnerMemberId, Shortcut, Title, Body, AttachmentObjectIds, SendImmediately, SortOrder, UpdatedAtUnixMs`.
   - `ConversationWire`: remove `HasPhone, LastInboundAtUnixMs, WaitingSinceUnixMs, LastOutboundAtUnixMs`.
   - `ContactWire`: remove `ProviderDisplayName, Identities`.
   - `SyncConversationReply`: remove `HeadSeq` (fields `Status, ConversationId, HasMore, Messages`).
   - Rename `S2C/PostMessageReply.cs` → `S2C/SendChannelMessageReply.cs` (`git mv`, class name, XML doc; update the `<see cref>` in `SendChannelMessage.cs`/`AddInternalNote.cs`).
   - Remove now-dead `Max*` bound constants and `IsWithinBounds` branches for deleted packets (`BulkMarkConversationsRead.MaxConversationIds`, `ReorderTags.MaxTagIds`, `QuickReplyTopicWire.MaxName`).
3. **Handlers.** Delete the handler methods and `[PacketOpcode]` for each deleted C2S in `OmnichannelInboxHandlers.cs`, `OmnichannelTagHandlers.cs`, `OmnichannelQuickReplyHandlers.cs` (`HandleUpsertQuickReplyTopicAsync`, `HandleDeleteQuickReplyTopicAsync`), `OmnichannelRoutingHandlers.cs` (`:97-166`), `OmnichannelMessageActionHandlers.cs` (`:34-49`, `:73-89`; keep `ReactMessage`). In `OmnichannelWireMapper.cs` delete: `QuickReplyTopicWire` mapping (`:327`), `TopicId` mapping (`:360,:391`), `AgentAvailabilityWire` mapping, the `ContactIdentityWire[]` block (`:149-175`), the four `ConversationWire` assignments (`:125-129`), `ProviderDisplayName`. Update `ListQuickReplies` handler to stop filling `Topics`. Update `OmnichannelHandlers.cs` for the `SendChannelMessageReply` rename and drop the `HeadSeq` assignment in the `SyncConversation` handler.
4. **Application + abstractions.** Delete the service members, outcomes and classes listed in Findings A (`AgentAvailabilityService.cs`, `ConversationTakeService.cs`, `IAgentAvailabilityService.cs`, `IConversationTakeService.cs`, `AgentAvailabilityResult`, `BulkReadOutcome`, `QuickReplyTopicUpsertOutcome`, `UpsertQuickReplyTopic*Command` if present). `IRoutingService`/`RoutingService` shrink to settings + reset-cycle (+ whatever else survives): constructor loses `availability` and `take`. Remove `TopicId` from `QuickReplyCommand` (`IQuickReplyService.cs:44`) and the topic validation at `QuickReplyService.cs:324`. Remove `RoutingEventPublisher.PublishAvailabilityChangedAsync` and `IOmnichannelRealtimeNotifier.PublishAgentAvailabilityChangedAsync` + implementers (`OmnichannelRealtimeNotifier.cs`, `RealtimePublisher.cs`, `RealtimeFailureLog.AgentAvailabilityChanged`, and the test double `RecordingOmnichannelRealtimeNotifier.cs`).
5. **Infrastructure.** Delete, only when `git grep -nw` shows zero remaining non-test references: the Postgres methods and SQL constants for the deleted store methods (Findings A). `PostgresQuickReplyStore` insert/update stop writing `topic_id` (column stays, always `NULL`); the reader stops reading column index 3 `TopicId` — adjust `QuickReplySql` column lists and positional reader indexes together and keep the tenant-isolation `WHERE organization_id = $1` guard on every statement (`SqlTenantIsolationGuardTests` must still pass). Do not touch `OmnichannelSql.cs`, `IOutboundMessageStore.cs`, `PostgresOutbound*Store.cs` (183). `IMessageActionStore`: delete `Enqueue*Recall*` / typing members only if now unreferenced; leave `satellites/**` and `connector_command` kinds untouched and list the leftover connector handlers in the PR description.
6. **Composition.** `OmnichannelComposition.cs`: remove the `AgentAvailabilityService`/`ConversationTakeService` construction (`:~166-174`); `new RoutingService(settings, engine)` (adjust to the new constructor).
7. **Client.** `SocketSession.QuickReplies.cs:52,87`, `Omnichannel/QuickReplies.cs:16` (`QuickReplySnapshot` loses `TopicId`), `Omnichannel/ConversationSnapshot.cs` (lose `HasPhone, LastInboundAtUnixMs, WaitingSinceUnixMs, LastOutboundAtUnixMs`) and its `ToSnapshot` at `SocketSession.Omnichannel.cs:~205-216`, `Omnichannel/ChannelContacts.cs` + `SocketSession.ChannelContacts.cs:~55-70` (lose `ProviderDisplayName`), `Omnichannel/SyncConversationOutcome.cs` + `SocketSession.Omnichannel.cs:41` (lose `HeadSeq`), `PostMessageReply` → `SendChannelMessageReply` at `SocketSession.Omnichannel.cs` (all `RequestAsync<…>` call sites). Fix `app/Nx.Shell` constructor calls and the `tests/app/Nx.UI.Tests` files in Declared paths (`SocketWorkspaceOmnichannelTests.cs:108-131` constructs `SyncConversationOutcome`) that construct these records. No new partials on `SocketWorkspaceSession`/`WorkspaceViewModel`.
8. **Golden manifests + guards** (`tests/contracts/Nx.Contracts.Tests/`): regenerate `wire-manifest.v1.txt` (remove 13 lines; update `0x4015` type name, `0x4011`-`0x4013` field lists, `0x4041`), `wire-dto-manifest.v1.txt` (remove `AgentAvailabilityWire`, `ContactIdentityWire`, `QuickReplyTopicWire` lines; update `ContactWire`, `ConversationWire`, `QuickReplyWire`; **keep** `enum AgentAvailability` line while the enum stays, see D1), `c2s-bounds.v1.txt` (remove lines 50, 58, 65 equivalents: `BulkMarkConversationsRead.ConversationIds`, `ReorderTags.TagIds`, `QuickReplyTopicWire.Name`). Edit the golden text by hand against `WireManifestGoldenTests`/`WireDtoManifestGoldenTests` output; do not paste output you did not diff. In `WireNamingConventionTests.cs` add `RetiredOmnichannelPackets_StayRetired`: asserts no type named any of the 17 deleted/renamed names (Task 1 + `PostMessageReply`) exists in `Nx.Contracts.Omnichannel.dll`. Remove/adjust round-trip blocks in `ProtocolContractGuardTests.cs` for deleted packets.
9. **Server and other tests.** Delete or trim tests that exist only for the removed chain: `C2SBoundsDomainTieTests.cs:65,72,113` rows; `ComposerLimitsTests.cs:79` line (after 182) and the `BulkMarkConversationsRead`/`ReorderTags` entries in `ClientGuardCoverageTests.s_exempt`; `InboxServiceTests`, `InboxServiceVisibilityBatchTests`, `InboxQueryStoreIntegrationTests`, `QuickReplyServiceTests`, `QuickReplyStoreIntegrationTests`, `TagServiceTests`, `TagStoreIntegrationTests`, `TagConversationPublishTests`, `RoutingServiceTests`, `RoutingStoreIntegrationTests`, `OmnichannelMessageActionServiceTests` (drop only the Recall/SendTyping tests, keep React), `OmnichannelDeferredSessionAdoptionIntegrationTests` (all under `tests/server/Nx.Application.Tests/`); `OmnichannelTagsWebSocketIntegrationTests`, `OmnichannelRoutingWebSocketIntegrationTests`, `OmnichannelWebSocketIntegrationTests.cs:906,917` (Recall/SendTyping cases), `:1055` (`sync.HeadSeq` assertion, delete) and the `PostMessageReply` rename (`tests/server/Nx.Host.Tests/`); `InMemoryInboxQueryStore`, `InMemoryQuickReplyStore`, `InMemoryRoutingStore`, `InMemoryTagStore`, `RecordingOmnichannelRealtimeNotifier` (`tests/server/Nx.Server.TestDoubles/`; **do not edit `InMemoryOmnichannelStore.cs`**, it belongs to 183); `SocketSessionRoutingTests.cs` only if it names a deleted type. Keep every test that covers a surviving behaviour; never delete a test just to make the build pass without noting why in the PR.
10. **Docs.** Update `.agents/skills/omnichannel/reference/contract-names.md` (remove the deleted packets, rename `PostMessageReply`), `routing-and-inbox.md` (drop `TakeConversation`, availability, bulk-read rows) and `.agents/skills/nalix-core/reference/packets-and-opcodes.md` (`PostMessageReply` mention). Do not edit historical `docs/execution/*.md`.

## Constraints

- Skills: `nalix-core` (opcodes unique, contiguous `SerializeOrder`, `Reply`/`Event` suffix), `omnichannel`, `csharp-aot` (2-line PPN Systems Apache-2.0 header, explicit types, `this.` on instance members, no `Nx`/`Omni` type prefix), `testing`, `review-gates`, `do-not-do`. Never write "Org" abbreviations.
- Plausible wrong fix 1: keeping a packet "because a future UI will need it". The owner rule is no speculative packets; the PR that ships the UI re-adds it.
- Plausible wrong fix 2: deleting `IAgentAvailabilityStore` or `ConversationClaim` wholesale. `RoutingEngine.cs:191,382` and `OutboundMessageService.cs:173` still use them.
- Plausible wrong fix 3: reusing a freed opcode for another packet. Retired opcodes stay unused.
- Do not touch prompt-owned files: **183** (`OutboundMessageService`, `OmnichannelSql.cs`, `IOutboundMessageStore`, `PostgresOutbound*Store`, `0017_*.sql`, connector outbound senders, `AttachmentSessionService`, `ChannelAttachmentCapabilities`, `InMemoryOmnichannelStore`); **185** (`SystemRoleCatalog`, `IdentitySql`, role tests). `182` files may only be edited after 182 is merged (Depends on).
- Do not touch `satellites/**`, `server/Nx.Infrastructure/Migrations/**`, architecture budgets in `tests/architecture/**` (only lowering is allowed; if a budget test fails because a file shrank, lower the constant, never raise it). No new partial of `WorkspaceViewModel` or `SocketWorkspaceSession`.
- Stay strictly inside `Declared paths`; any other required edit is a blocker issue.

## Definition of done

- [ ] `OmnichannelOpCode` contains none of 0x4024, 0x4025, 0x4026, 0x4028, 0x403A, 0x4046, 0x4047, 0x4048, 0x4056, 0x4057, 0x4062, 0x4066, 0x4804; `wire-manifest.v1.txt` has 13 fewer lines and `0x4015` reads `Nx.Contracts.Omnichannel.S2C.SendChannelMessageReply | 0:Status:OpStatus | 1:MessageId:Guid | 2:Seq:Int64 | 3:CreatedAtUnixMs:Int64`.
- [ ] `0x4011`-style manifest lines: `0x4013` is `SyncConversationReply | 0:Status:OpStatus | 1:ConversationId:Guid | 2:HasMore:Boolean | 3:Messages:ChannelMessageWire[]`; `0x4041` is `ListQuickRepliesReply | 0:Status:OpStatus | 1:QuickReplies:QuickReplyWire[]`.
- [ ] `wire-dto-manifest.v1.txt`: `ConversationWire` has no `HasPhone`, `LastInboundAtUnixMs`, `WaitingSinceUnixMs`, `LastOutboundAtUnixMs`; `ContactWire` is `0:ContactId | 1:DisplayName | 2:Phone | 3:AvatarObjectId | 4:ConversationIds | 5:UpdatedAtUnixMs`; `QuickReplyWire` has no `TopicId`; the three deleted DTOs are gone.
- [ ] `WireNamingConventionTests.RetiredOmnichannelPackets_StayRetired` passes; `WireHandlerParityTests` (every C2S has exactly one handler, every S2C reply is used by a handler, every S2C event has a server sender) passes.
- [ ] `git grep -nwE "AgentAvailabilityService|ConversationTakeService|BulkMarkReadAsync|UpsertTopicAsync|DeleteTopicAsync|PostMessageReply|QuickReplyTopicWire|ContactIdentityWire" -- server client app ui wasm tests contracts .agents` returns no hit outside `docs/execution`.
- [ ] `RoutingEngine` still compiles unchanged in behaviour: existing `RoutingSweepCharacterizationTests` and `RoutingSweepSnapshotTests` pass without expectation edits.
- [ ] All Verification commands exit `0` with `0 Warning(s), 0 Error(s)`.

## Verification

```pwsh
# Run sequentially, never in parallel; target .csproj files, never Nx.sln.
dotnet build contracts/Nx.Contracts.Omnichannel/Nx.Contracts.Omnichannel.csproj -c Release
dotnet build server/Nx.Host/Nx.Host.csproj -c Release
dotnet build client/Nx.Socket/Nx.Socket.csproj -c Release
dotnet build app/Nx.Shell/Nx.Shell.csproj -c Release
dotnet test tests/contracts/Nx.Contracts.Tests/Nx.Contracts.Tests.csproj -c Release --verbosity minimal
dotnet test tests/server/Nx.Application.Tests/Nx.Application.Tests.csproj -c Release --verbosity minimal
dotnet test tests/server/Nx.Host.Tests/Nx.Host.Tests.csproj -c Release --verbosity minimal
dotnet test tests/client/Nx.Socket.Tests/Nx.Socket.Tests.csproj -c Release --verbosity minimal
dotnet test tests/app/Nx.UI.Tests/Nx.UI.Tests.csproj -c Release --verbosity minimal
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
```

## Out of scope

- Domain-only leftovers made dead by this prompt (`ConversationSummary.HasPhone`, `ConversationSummary.LastOutboundAt`, `ContactProfile.Identities`, `AgentAvailability.Away`, `ConversationState.Pending/Resolved` which only SQL literals use), the `quick_reply_topic` table and `quick_reply.topic_id` column, connector/satellite handlers for Zalo recall and typing commands, and the `AgentAvailability` enum staying in `Nx.Contracts.Omnichannel` while no packet carries it. List them in the PR description; a later schema/satellite prompt removes them after 183 merges.
- `ChannelMessageWire.QuotedMessageId`/`CustomerReaction`/`AgentReaction` (client carries them; display is a UI follow-up, not dead by design).
- Renaming `StorageObjectPurpose.OmniMedia`, `AuditTargetKind.OmniContact`, `OrganizationCapabilities.Omni*` (touch 183's files; separate prompt after 183).
- Any change to Chat, Identity, Storage or Common contracts (186b).
