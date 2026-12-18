# 12 — Wire omnichannel into `Nx.Host`: Zalo QR login relay, inbound processing, agent handlers, realtime events

> **Type:** feat
> **Scope:** `server/omnichannel` application + handlers + host workers (shared: SQL migrations, host composition)
> **Depends on:** 6, 7, 9
> **Declared paths:**
> - `server/Nx.Infrastructure/Migrations/Scripts/0004_omnichannel_realtime.sql`
> - `server/Nx.Abstractions/Persistence/IOmnichannelStore.cs`
> - `server/Nx.Abstractions/Omnichannel/**`
> - `server/Nx.Domain/Omnichannel/**`
> - `server/Nx.Infrastructure/Persistence/OmnichannelSql.cs`
> - `server/Nx.Infrastructure/Persistence/OmnichannelDataReaderMapper.cs`
> - `server/Nx.Infrastructure/Persistence/PostgresOmnichannelStore*.cs`
> - `server/Nx.Application/Omnichannel/**`
> - `server/Nx.Handlers/Omnichannel/**`
> - `server/Nx.Handlers/Internal/OmnichannelWireMapper.cs`
> - `server/Nx.Handlers/Realtime/RealtimePublisher.cs`
> - `server/Nx.Abstractions/Realtime/IRealtimePublisher.cs`
> - `server/Nx.Host/Startup.cs`
> - `server/Nx.Host/Program.cs`
> - `server/Nx.Host/Omnichannel/**`
> - `tests/server/Nx.Application.Tests/Omnichannel*Tests.cs`
> - `tests/server/Nx.Application.Tests/PostgresOmnichannelStoreIntegrationTests.cs`
> - `tests/server/Nx.Application.Tests/BaselineSchemaMigrationTests.cs`
> - `tests/server/Nx.Application.Tests/SqlTenantIsolationGuardTests.cs`
> - `tests/server/Nx.Host.Tests/OmnichannelWebSocketIntegrationTests.cs`
> - `tests/server/Nx.Server.TestDoubles/**`
> - `docs/execution/12-host-omnichannel-pipeline-and-handlers.md`

## Context

After prompts 6 (schema/store/listener), 7 (wire contracts `0x4000`–`0x4803`) and 9 (Zalo connector satellite), the pieces exist but nothing connects agents to them. This prompt makes `Nx.Host`: accept omnichannel packets from authorized members; create Zalo QR login commands and push QR updates **only to the requesting admin's connections**; process `omni_inbound_event` rows into conversations/messages and push them to agents; create outbound jobs for replies (never for notes); relay account status and delivery-state changes; manage assignment, state and read position. Auto-distribution, tags and quick replies remain later work.

## Findings

- Verified: handlers are attribute-based Nalix handler classes mapped in `Startup.BuildCore` (`server/Nx.Host/Startup.cs:110-130`) with `[PacketOpcode]`, `[PacketPermission(PermissionLevel.GUEST)]`, `[PacketEncryption(true)]`, `[PacketRateLimit]`, `[PacketTimeout]`, `[RequirePermission(Permissions.X)]` — e.g. `server/Nx.Handlers/Chat/ChatHandlers.Management.cs:27-32`; middleware order fixed at `Startup.cs:137-146`.
- Verified: omnichannel permissions already exist: `omnichannel.conversation.read`, `.conversation.handle`, `.conversation.assign`, `omnichannel.note.write`, `omnichannel.quick_reply.manage`, `omnichannel.channel_account.manage` — `server/Nx.Domain/Identity/Permissions.cs:89-105`.
- Verified: realtime fan-out goes through `RealtimePublisher` (groups per org/room; `JoinAuthenticatedGroupsAsync`, `PublishRoomListChangedAsync`, …) and `ConnectionRegistry.FindConnectionsByMember` — `server/Nx.Handlers/Realtime/RealtimePublisher.cs:26-313`, `server/Nx.Handlers/Session/ConnectionRegistry.cs:151-190`.
- Verified: the composition root builds Postgres stores and services in `server/Nx.Host/Program.cs:58-110`; there is no background worker pattern yet.
- Verified: prompt 6 NOTIFY channels: `nx_omni_inbound`, `nx_omni_outbound`, `nx_omni_command`, `nx_omni_command_result`; there is **no** notification when a connector changes `omni_channel_account.state` or completes an outbound job — this prompt adds them (`0004`).
- Verified: prompt 9 shares `ZaloInboundPayload` and `ConnectorCommandResultPayload` (+ `OmnichannelPayloadJsonContext`) in `server/Nx.Infrastructure/Omnichannel/`; the QR image is in the command result only while the command is `running`.
- Verified: skill rules — derived effects (push, unread) only when the inbound insert created the row; notes never outbound; ToS warning acknowledgement by an org admin before connecting a personal Zalo account — `.agents/skills/omnichannel/SKILL.md`, `reference/zalo-personal.md` "ToS risk".
- Suspected: the ToS acknowledgement has no field in prompt 7's `StartZaloQrLogin()` packet. Check the merged contract; if absent, persist the acknowledgement server-side as "admin started a login after the client showed warning version N" using a constant `ZaloTosWarningVersion = 1` and record it on the command row's `result`/account; do **not** change the wire packet here (that would need a contract prompt) — open a `blocked` issue only if the reviewer requires an explicit field.

## Tasks

1. **Migration** `0004_omnichannel_realtime.sql`: `omni_conversation_read(organization_id, conversation_id, member_id, last_read_seq bigint NOT NULL DEFAULT 0, updated_at, PK(organization_id, conversation_id, member_id))` with forced RLS; triggers `pg_notify('nx_omni_account', org || ':' || id)` on `UPDATE OF state, state_reason, display_name` of `omni_channel_account`, and `pg_notify('nx_omni_delivery', org || ':' || conversation_id || ':' || seq)` on `UPDATE OF delivery_state` of `omni_message`. Ids only.
2. **Store additions** (`IOmnichannelStore` + Postgres partials): `MarkConversationReadAsync(org, conversationId, memberId, upToSeq)` (monotonic `GREATEST`), `ListConversationsForMemberAsync(org, memberId, limit)` returning per-member `LastReadSeq`/unread count and last-message preview (first 120 chars of the last non-note message body), `SetConversationAssigneesAsync`, `SetConversationStateAsync`, `GetMessageBySeqAsync`. All org-scoped, `organization_id` in every query; integration tests for each, including cross-org isolation.
3. **Application** `server/Nx.Application/Omnichannel/OmnichannelService.cs` (+ `IOmnichannelService` in `server/Nx.Abstractions/Omnichannel/`): one method per packet in prompt 7. Rules:
   - Account management (`StartZaloQrLogin`, `CancelZaloQrLogin`, `Disconnect…`, `Reconnect…`, `ListChannelAccounts`) requires `omnichannel.channel_account.manage`; start creates `omni_connector_command(kind = start_qr_login, expires_at = now + 3 min)` and returns its id as `LoginId`.
   - Read/sync requires `omnichannel.conversation.read`; reply requires `omnichannel.conversation.handle` **and** (caller is an assignee **or** has `omnichannel.conversation.assign`); notes require `omnichannel.note.write`; assignees/state require `omnichannel.conversation.assign` (state also allowed to assignees with `handle`). Assignees must be active members of the same org.
   - Reply → `AppendOutboundMessageAsync` (dedupe by `ClientMessageId`); refuse with a clear status when the channel account is not `active`; note → `AppendInternalNoteAsync`.
   - Bodies trimmed, 1–4000 chars; attachments refused for now (`AttachmentObjectId != Guid.Empty` → `OpStatus` invalid) until media prompts land.
4. **Handlers** `server/Nx.Handlers/Omnichannel/OmnichannelHandlers.cs` + `Internal/OmnichannelWireMapper.cs`: one handler per request packet with the same attribute set and rate limits as comparable chat handlers; map domain ↔ wire; never put session material, external uid, or phone into wire types.
5. **Realtime** (`IRealtimePublisher` + `RealtimePublisher`): an org-level omnichannel group `omni:<org>` joined at authentication for members holding `omnichannel.conversation.read` (and re-evaluated by the existing permission-change path); methods `PublishOmniMessageAsync`, `PublishOmniConversationChangedAsync`, `PublishChannelAccountStatusChangedAsync` (group), and `PublishZaloQrLoginUpdatedAsync(org, memberId, event)` which sends **only** to `FindConnectionsByMember(requestedByMemberId)`. Internal notes are published to the group like other messages (agents only).
6. **Host workers** `server/Nx.Host/Omnichannel/`:
   - `OmnichannelInboundWorker`: one `IPostgresNotificationListener` on `nx_omni_inbound`, sweep on connect and every 30 s over `ListOrganizationIdsAsync`; claim events; parse `ZaloInboundPayload` with `OmnichannelPayloadJsonContext` (unknown `V` → mark failed `unsupported_payload_version`); map to `InboundMessageInput` (text or a `"[<MsgType>]"` placeholder body when `Text` is null); `ApplyInboundMessageAsync`; **only if `Created`** publish `OmniMessageEvent` + `OmniConversationChangedEvent`; mark processed; failures retry up to 5 times.
   - `OmnichannelEventRelay`: listens on `nx_omni_command_result`, `nx_omni_account`, `nx_omni_delivery`; maps command results to `ZaloQrLoginUpdatedEvent` (status mapping per prompt 7's `ZaloQrLoginStatus`; QR image only while pending), account rows to `ChannelAccountStatusChangedEvent`, delivery updates to `OmniMessageEvent` with the new `DeliveryState`.
   - Started from `Program.cs` after the store is built; stopped on shutdown with the host's cancellation token; skipped when Postgres is not configured (in-memory dev host).
7. **Tests**:
   - `OmnichannelServiceTests` (in-memory fakes in `Nx.Server.TestDoubles`): permission matrix for every operation; reply by a non-assignee without `assign` is refused; note never creates an outbound job; reply to a non-`active` account is refused; attachments refused.
   - `OmnichannelInboundWorkerTests` (Testcontainers): an inbound event becomes one message and one published event; replaying the same event publishes nothing; payload with unknown `V` is marked failed.
   - `OmnichannelWebSocketIntegrationTests` (`Nx.Host.Tests`, real Nalix WebSocket like the existing integration tests): an admin starts a QR login and, after a fake connector writes a `running` result with a QR, only that admin's connection receives `ZaloQrLoginUpdatedEvent` (a second agent in the same org does not); an agent with `conversation.read` receives `OmniMessageEvent` for a new inbound message; an agent of another org receives nothing.
   - Update `BaselineSchemaMigrationTests` and `SqlTenantIsolationGuardTests` for `0004`.

## Constraints

- `AGENTS.md`: all application commands travel over Nalix packets; satellites are reached only via PostgreSQL; strict per-org isolation (fail-closed); no `System.Security.Cryptography` in `server/`; Native AOT.
- `omnichannel`: exactly-once effects (publish only when `Created`); notes never outbound; QR images are credentials — sent only to the requesting admin, never logged, never persisted beyond the command's running state.
- `chat-domain`: commit, then fan out — never publish before the transaction commits.
- `identity-and-deployment`: permissions checked server-side for every packet; `compliance.oversee.read` does not grant omnichannel writes.
- Privacy: logs carry ids and counts only — no bodies, names, phones, QR data.
- Plausible wrong fix: broadcasting `ZaloQrLoginUpdatedEvent` to the whole org group — anyone could log in as the business account. Another: making the Host call Zalo.Net — the Host must never reference `Zalo.Net` (architecture test).
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue, not an ad-hoc change.

## Definition of done

- [ ] Every request opcode in `OmnichannelOpCode` has a handler with `[RequirePermission]` and a test covering allow and deny.
- [ ] QR updates reach only the requesting admin's connections (integration test).
- [ ] Replaying an inbound event produces exactly one message and one `OmniMessageEvent`.
- [ ] `AddOmniInternalNote` never results in an `omni_outbound_job` row.
- [ ] A member of org B never receives org A omnichannel events or rows.
- [ ] `dotnet publish server/Nx.Host/Nx.Host.csproj -c Release -r linux-x64` succeeds with 0 warnings; `Nx.Architecture.Tests` passes.
- [ ] All `Verification` commands exit `0` with `0 Warning(s), 0 Error(s)`.

## Verification

```pwsh
# Run sequentially — never run dotnet build/test in parallel, and target .csproj directly:
dotnet build server/Nx.Host/Nx.Host.csproj -c Release
dotnet test tests/server/Nx.Application.Tests/Nx.Application.Tests.csproj -c Release --verbosity minimal
dotnet test tests/server/Nx.Host.Tests/Nx.Host.Tests.csproj -c Release --verbosity minimal
dotnet test tests/contracts/Nx.Contracts.Tests/Nx.Contracts.Tests.csproj -c Release --verbosity minimal
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
dotnet publish server/Nx.Host/Nx.Host.csproj -c Release -r linux-x64
```

## Out of scope

- Client UI and `SocketWorkspaceSession.Omnichannel` wiring (next prompt).
- Auto-distribution (round-robin / load-based), tags, quick replies, contact merge UI, Messenger.
- Media: inbound attachment re-hosting, outbound images/files, avatars.
- Omnichannel push notifications via `Nx.FCM`.
