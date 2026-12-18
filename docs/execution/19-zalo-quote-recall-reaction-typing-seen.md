# 19 — Zalo interactions: quote reply, recall, reactions, typing and seen

> **Type:** feat
> **Scope:** `satellites/Nx.Connector.Zalo` actions + `server/omnichannel` handlers (shared: SQL migrations, host composition)
> **Depends on:** 18, 24
> **Renamed by prompt 24:** omnichannel contract types no longer carry the `Omni` prefix (e.g. `OmniConversationWire` → `ConversationWire`, `OmniMessageWire` → `ChannelMessageWire`); `SendOmniQuotedReply`/`SendOmniQuotedReplyReply` are gone (use `SendReply.QuotedMessageId`), replies to `SendReply`/`AddInternalNote` are `PostMessageReply`, `OmniQuickReplyTemplate` is `server/Nx.Application/Omnichannel/QuickReplyTemplateRenderer.cs`, and Domain uses the contract enums directly. Read `.agents/skills/omnichannel/reference/contract-names.md` and translate every contract name in this prompt through it.
> **Declared paths:**
> - `server/Nx.Infrastructure/Migrations/Scripts/0009_omnichannel_message_actions.sql`
> - `server/Nx.Domain/Omnichannel/**`
> - `server/Nx.Abstractions/Persistence/IOmnichannelStore.cs`
> - `server/Nx.Abstractions/Omnichannel/**`
> - `server/Nx.Infrastructure/Persistence/OmnichannelSql.cs`
> - `server/Nx.Infrastructure/Persistence/OmnichannelDataReaderMapper.cs`
> - `server/Nx.Infrastructure/Persistence/PostgresOmnichannelStore*.cs`
> - `server/Nx.Infrastructure/Omnichannel/**`
> - `server/Nx.Application/Omnichannel/**`
> - `server/Nx.Handlers/Omnichannel/OmnichannelMessageActionHandlers.cs`
> - `server/Nx.Handlers/Internal/OmnichannelWireMapper.cs`
> - `server/Nx.Host/Startup.cs`
> - `server/Nx.Host/Program.cs`
> - `server/Nx.Host/Omnichannel/**`
> - `satellites/Nx.Connector.Zalo/**`
> - `tests/satellites/Nx.Connector.Zalo.Tests/**`
> - `tests/server/Nx.Application.Tests/Omnichannel*Tests.cs`
> - `tests/server/Nx.Application.Tests/PostgresOmnichannelStoreIntegrationTests.cs`
> - `tests/server/Nx.Application.Tests/BaselineSchemaMigrationTests.cs`
> - `tests/server/Nx.Server.TestDoubles/**`
> - `.agents/skills/omnichannel/reference/zalo-personal.md`
> - `docs/execution/19-zalo-quote-recall-reaction-typing-seen.md`
> - Coordinator amendment (issue #70):
> - `server/Nx.Handlers/Omnichannel/OmnichannelHandlers.cs`
> - `tests/server/Nx.Host.Tests/**`
>
> **Coordinator decision (issue #70):** (1) remove the "quoted replies are not implemented" rejection in `OmnichannelHandlers.cs` so `QuotedMessageId` reaches the service, with a WebSocket-level test (quote accepted; quote of a message from another conversation, a note or a recalled message rejected). (2) Add the wire-level allow/deny tests for `0x4062`, `0x4064`, `0x4066` and the V3 inbound-worker tests in `tests/server/Nx.Host.Tests`. (3) Do not special-case a V3 payload with an empty kind as `unsupported_payload_version` to keep an old test green: change `InboundWorker_UnknownPayloadVersion_IsMarkedFailedWithoutAMessage` to use a genuinely unknown version (for example 99), keep all its assertions, and give a malformed V3 payload its own explicit failure reason and test.

## Context

Vietnamese customers on Zalo expect the conversation to behave like the Zalo app:

- the agent quotes ("trả lời") a specific message;
- the agent recalls ("thu hồi") a wrong message;
- the agent reacts with a heart;
- the customer sees "đang soạn tin…" and "đã xem".

Prompt 14 defined `SendOmniQuotedReply` (`0x4060`), `RecallOmniMessage` (`0x4062`), `ReactOmniMessage` (`0x4064`) and `SendOmniTyping` (`0x4066`), and appended `QuotedMessageId`, `IsRecalled`, `CustomerReaction` and `AgentReaction` to `OmniMessageWire`. This prompt implements them end to end through the outbox to the Zalo connector. It also maps the customer's inbound recalls and reactions when Zalo.Net surfaces them.

## Findings

- Verified: Zalo.Net calls (all `static`, on a session):
  - `SendQuoteMessageAsync(session, threadId, type, text, quoteMsgId, quoteCliMsgId, quoteSenderUid, quoteContent, quoteTs, ct)`;
  - `UndoMessageAsync(session, threadId, msgId, cliMsgId, type, ct)`;
  - `AddReactionAsync(session, threadId, msgId, cliMsgId, type, ZaloReactionType, ct)`;
  - instance `SendTypingAsync(session, threadId, type, ct)` and `SendSeenV2Async(session, threadId, type, lastMsgId, ct)`.
  - Default Nx policy: send seen only when an agent actually opens the conversation; typing is throttled to ≥ 3 s.
  - Source: `.agents/skills/omnichannel/reference/zalo-personal.md` (API table), `reference/routing-and-inbox.md` "Typing, read state, unread".
- Verified: quote and recall need **both** `MsgId` and `CliMsgId` of the target message; the inbound payload carries `CliMsgId` (prompt 9) and the send result returns it — `zalo-personal.md` "Reply" row, `docs/execution/9-zalo-connector-satellite.md:48`.
- Verified: `omni_message` stores only `provider_message_id` — `0002_omnichannel.sql`. There is no cli id, quote, recall or reaction column.
- Verified: `omni_outbound_job` references a message and has a `BEFORE INSERT` trigger refusing notes — `docs/execution/6-omnichannel-schema-and-store.md:47`.
- Suspected: whether `ZaloMessageEvent` surfaces the customer's undo (`chat.undo`-like `MsgType`) and reactions as events. Check the referenced Zalo.Net package (`MsgType` values, any `ReactionReceived` event). Map them if present; otherwise record "not surfaced" in the skill and skip, without blocking.
- Suspected: `ZaloReactionType` member names. Map `OmniReaction` Like / Heart / Haha / Wow / Cry / Angry to the closest members; unmapped values are refused with `OpStatus` invalid.

## Tasks

1. **Migration `0009_omnichannel_message_actions.sql`:**
   - `omni_message`: add `provider_cli_message_id text NULL`, `quoted_message_id uuid NULL`, `recalled_at timestamptz NULL`, `customer_reaction smallint NOT NULL DEFAULT 0`, `agent_reaction smallint NOT NULL DEFAULT 0`.
   - `omni_outbound_job`: add `kind smallint NOT NULL DEFAULT 1` (`1 send, 2 recall, 3 react`) and `reaction smallint NOT NULL DEFAULT 0`.
   - Recall and react jobs reference the **target** message. The existing note-refusing trigger already blocks actions on notes; extend it, or add a check, so that recall and react also require `direction = 2` for recall, and inbound or outbound for react.
   - Ephemeral actions (typing, seen) use `omni_connector_command` with kinds `typing = 10`, `seen = 11` and `expires_at = now() + 10 s`. Add the kinds to the domain enum and the command CHECK if one exists.
   - Update the `nx_omni_delivery` trigger (prompt 12) to also fire on `UPDATE OF recalled_at, customer_reaction, agent_reaction`.
2. **Store:**
   - Persist `provider_cli_message_id` from inbound (`ZaloInboundPayload.CliMsgId`) and from `CompleteOutboundJobAsync` (add a `providerCliMessageId` parameter).
   - `AppendOutboundMessageAsync` gains `quotedMessageId`. The quoted message must be in the same conversation, not a note, not recalled, and have a provider id.
   - `EnqueueRecallAsync(org, conversationId, messageId, memberId)` and `EnqueueReactionAsync(...)`.
   - `GetQuoteDispatchAsync` / `GetActionDispatchAsync` return thread id, target ids (msg, cli), sender uid, short quote content (≤ 200 chars) and timestamp **to the connector only**.
   - `MarkRecalledAsync`, `SetReactionAsync`.
   - All org-scoped, with integration tests.
3. **Application** (`OmnichannelService` or a new `OmniMessageActionService`). Permissions follow prompt 12's reply rule plus prompt 15 visibility.
   - `SendOmniQuotedReply` follows the same rules as `SendOmniReply`, plus a valid quoted message.
   - `RecallOmniMessage`:
     - only outbound messages sent from Nx;
     - by the original sender, or a member with `conversation.assign`;
     - only while `delivery_state = sent`;
     - only within 24 h of sending; this is Nx's conservative limit, and the exact Zalo window is unknown.
     - Idempotent once recalled.
   - `ReactOmniMessage`: any non-note message with provider ids; `None` removes the reaction if Zalo supports removal, otherwise `OpStatus` invalid.
   - `SendOmniTyping`: throttled server-side at ≤ 1 per 3 s per (conversation, member); drops silently when throttled (`MutationResult` ok); account must be `active`.
   - Seen: after `MarkOmniConversationRead` advances past an inbound message, enqueue one `seen` command for the latest inbound provider id. Do this at most once per 5 s per conversation, and only when the caller is an assignee or holds `assign`, so supervisors browsing do not mark customers' messages seen.
   - Events: changes surface via the existing `OmniMessageEvent` (relay on `nx_omni_delivery`), carrying the new wire fields.
4. **Connector** (`satellites/Nx.Connector.Zalo`):
   - Outbound sender switches on `kind`: send (text/image, with quote when `quoted_message_id` is set → `SendQuoteMessageAsync`), recall (`UndoMessageAsync` → `MarkRecalledAsync`), react (`AddReactionAsync` → `SetReactionAsync`). Keep the same retry policy and per-account rate limit.
   - Command processor handles `typing` and `seen`. Expired commands are dropped without a call; failures are not retried.
   - Inbound: map customer undo and reaction events when surfaced (see Findings) to `MarkRecalledAsync` / `SetReactionAsync(customer)` through a new payload kind in `ZaloInboundPayload` (`V = 3`: `Kind` = message / recall / reaction). The Host accepts V1–V3.
5. **Handlers** `OmnichannelMessageActionHandlers.cs` for the 4 opcodes; register in `Startup.cs`. `OmnichannelWireMapper` fills the appended `OmniMessageWire` fields. A recalled message's body is still returned to agents (they need the history), and clients render it struck out.
6. **Tests:**
   - Server unit tests: the permission/visibility matrix; quoting a note or a message of another conversation is refused; recall by a non-sender without `assign` is refused; recall after 24 h is refused; typing throttle; seen is enqueued once on read by an assignee and not on read by a supervisor-only viewer.
   - Store integration tests: a recall job on a note or an inbound message fails at the DB level; cli id persisted on inbound and outbound; reaction update fires `nx_omni_delivery`.
   - Connector tests (fake `IZaloClient` seam from prompt 9):
     - a quote job calls the quote API with both quoted ids;
     - a recall job calls `UndoMessageAsync` and marks the message recalled;
     - an expired typing command makes no call;
     - V3 inbound recall maps correctly, or is skipped when not surfaced.
   - Update `BaselineSchemaMigrationTests`.
7. **Skill** `zalo-personal.md`: record the verified reaction mapping, whether inbound undo/reaction events are surfaced, the recall window, and the typing/seen policy.

## Constraints

- `AGENTS.md`: satellites only via PostgreSQL; per-org isolation; Native AOT; no `System.Security.Cryptography` in `server/`.
- `omnichannel`:
  - notes never produce any provider call (send, recall or react);
  - seen only on a real open by a handling agent;
  - typing is best-effort and never queued durably;
  - derived effects only on first creation.
- Privacy: the quote content passed to the connector is minimal (≤ 200 chars); never log bodies or quote content.
- Plausible wrong fixes:
  - sending seen on inbound receipt;
  - making typing an `omni_outbound_job` (durable retries would send stale typing indicators minutes later);
  - recalling by deleting the Nx row (history must remain for agents and audit).
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue.

## Definition of done

- [ ] The 4 request opcodes `0x4060–0x4066` have handlers with `[RequirePermission]` and allow/deny tests.
- [ ] Quote, recall and react reach the corresponding Zalo.Net calls with both message ids (connector tests).
- [ ] A note can never be the target of a recall or react job (DB-level test).
- [ ] Seen and typing follow the policy (tests).
- [ ] `dotnet publish` for `Nx.Host` and `Nx.Connector.Zalo` (`-r linux-x64`) succeed with 0 warnings; `Nx.Architecture.Tests` passes.
- [ ] All `Verification` commands exit `0` with `0 Warning(s), 0 Error(s)`.

## Verification

```pwsh
# Run sequentially — never run dotnet build/test in parallel, and target .csproj directly:
dotnet build server/Nx.Host/Nx.Host.csproj -c Release
dotnet build satellites/Nx.Connector.Zalo/Nx.Connector.Zalo.csproj -c Release
dotnet test tests/satellites/Nx.Connector.Zalo.Tests/Nx.Connector.Zalo.Tests.csproj -c Release --verbosity minimal
dotnet test tests/server/Nx.Application.Tests/Nx.Application.Tests.csproj -c Release --verbosity minimal
dotnet test tests/server/Nx.Host.Tests/Nx.Host.Tests.csproj -c Release --verbosity minimal
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
dotnet publish server/Nx.Host/Nx.Host.csproj -c Release -r linux-x64
dotnet publish satellites/Nx.Connector.Zalo/Nx.Connector.Zalo.csproj -c Release -r linux-x64
```

## Out of scope

- Customer typing indicator to agents, message editing (Zalo personal has none), stickers outbound.
- Group threads, Messenger equivalents.
- Client UI.
