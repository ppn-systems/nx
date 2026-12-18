# 16 — Omnichannel conversation tags, bulk tagging, quick replies with topics and variables

> **Type:** feat
> **Scope:** `server/omnichannel` tags + quick replies (shared: SQL migrations, host composition, realtime publisher)
> **Depends on:** 15
> **Declared paths:**
> - `server/Nx.Infrastructure/Migrations/Scripts/0006_omnichannel_tags_quick_replies.sql`
> - `server/Nx.Abstractions/Persistence/IOmniTagStore.cs`
> - `server/Nx.Abstractions/Persistence/IOmniQuickReplyStore.cs`
> - `server/Nx.Abstractions/Omnichannel/**`
> - `server/Nx.Domain/Omnichannel/Tags/**`
> - `server/Nx.Domain/Omnichannel/QuickReplies/**`
> - `server/Nx.Infrastructure/Persistence/OmniTagSql.cs`
> - `server/Nx.Infrastructure/Persistence/OmniQuickReplySql.cs`
> - `server/Nx.Infrastructure/Persistence/PostgresOmniTagStore.cs`
> - `server/Nx.Infrastructure/Persistence/PostgresOmniQuickReplyStore.cs`
> - `server/Nx.Infrastructure/Persistence/OmnichannelSql.cs`
> - `server/Nx.Infrastructure/Persistence/PostgresOmnichannelStore*.cs`
> - `server/Nx.Application/Omnichannel/Tags/**`
> - `server/Nx.Application/Omnichannel/QuickReplies/**`
> - `server/Nx.Application/Omnichannel/OmnichannelService*.cs`
> - `server/Nx.Handlers/Omnichannel/OmnichannelTagHandlers.cs`
> - `server/Nx.Handlers/Omnichannel/OmnichannelQuickReplyHandlers.cs`
> - `server/Nx.Handlers/Internal/OmnichannelWireMapper.cs`
> - `server/Nx.Handlers/Realtime/RealtimePublisher.cs`
> - `server/Nx.Abstractions/Realtime/IRealtimePublisher.cs`
> - `server/Nx.Host/Startup.cs`
> - `server/Nx.Host/Program.cs`
> - `tests/server/Nx.Application.Tests/OmniTag*Tests.cs`
> - `tests/server/Nx.Application.Tests/OmniQuickReply*Tests.cs`
> - `tests/server/Nx.Application.Tests/BaselineSchemaMigrationTests.cs`
> - `tests/server/Nx.Application.Tests/SqlTenantIsolationGuardTests.cs`
> - `tests/server/Nx.Server.TestDoubles/**`
> - `.agents/skills/omnichannel/reference/routing-and-inbox.md`
> - `server/Nx.Domain/Omnichannel/OmniConversationSummary.cs`
> - `server/Nx.Infrastructure/Persistence/OmnichannelDataReaderMapper.cs`
> - `tests/server/Nx.Application.Tests/PostgresOmnichannelStoreIntegrationTests.cs`
> - `tests/server/Nx.Host.Tests/Omnichannel*WebSocketIntegrationTests.cs`
> - `docs/execution/16-omnichannel-tags-and-quick-replies.md`

## Context

Two Pancake inbox tools are still missing in Nx: conversation tags ("Thẻ hội thoại": colored tags, bulk tagging under "Công cụ → Gắn thẻ hàng loạt") and quick replies ("Hỗ trợ trả lời"). Pancake's quick replies have:

- a `/shortcut` with suggestions while typing;
- colored topics with drag-reorder;
- content made of text, images and variables;
- a "send immediately when chosen" option.

This prompt implements both on the server for the prompt 14 opcodes `0x4030–0x4048` and the events `0x4805`/`0x4806`. It also fills `OmniConversationWire.TagIds` everywhere conversations are returned or published. Sending a quick reply stays a normal `SendOmniReply` from the client. Images in quick replies are stored as storage-object ids; outbound images are sent once prompt 18 lands.

## Findings

- Verified: the skill rules for tags and quick replies:
  - org-scoped tag catalog (`name`, `color`, `archived`), unique on folded lowercase name;
  - quick replies are org-wide (admin) or personal, with `/` prefix search, `unaccent`, and insert-for-editing;
  - neither is synced with Zalo labels or quick messages.
  - Source: `.agents/skills/omnichannel/reference/routing-and-inbox.md` "Tags", "Quick replies".
- Verified: `nx_unaccent(text)` and `pg_trgm` exist; the precedent is a generated folded column plus a GIN trigram index — `server/Nx.Infrastructure/Migrations/Scripts/0001_initial_schema.sql:3-30,54,76`.
- Verified: `storage_object(organization_id, id, uploader_id, purpose, content_type, status 1 pending / 2 committed, …)` — `0001_initial_schema.sql:358-375`. Quick-reply attachments must be committed objects of the same org with an image content type.
- Verified: `omnichannel.quick_reply.manage` exists for org quick replies — `server/Nx.Domain/Identity/Permissions.cs:89-105`. There is no tag-specific permission. Decision: manage the catalog with `omnichannel.conversation.assign`; apply or remove tags with `omnichannel.conversation.handle`, plus conversation visibility from prompt 15.
- Verified: `OmniQuickReplyTemplate` (variables, limits, `TryValidate`) lives in contracts from prompt 14 — use it for validation; do not duplicate it.

## Tasks

1. **Migration `0006_omnichannel_tags_quick_replies.sql`** (forced RLS, org-first keys):
   - `omni_tag(organization_id, id, name, name_folded GENERATED (lower(nx_unaccent(name))) STORED, color_argb bigint, sort_order int, archived bool DEFAULT false, created_at, updated_at, created_by)`, with a unique index on `(organization_id, name_folded) WHERE NOT archived`.
   - `omni_conversation_tag(organization_id, conversation_id, tag_id, added_by, added_at, PK(org, conversation, tag))`, with FKs and an index on `(organization_id, tag_id)`.
   - `omni_quick_reply_topic(organization_id, id, name, color_argb bigint, sort_order int, created_at, updated_at)`.
   - `omni_quick_reply(organization_id, id, scope smallint /*1 org, 2 personal*/, owner_member_id uuid NULL, topic_id uuid NULL, shortcut text, shortcut_folded GENERATED STORED, title text, title_folded GENERATED STORED, body text, attachment_object_ids uuid[] NOT NULL DEFAULT '{}', send_immediately bool, sort_order int, created_at, updated_at, updated_by)`.
     - Constraint: `CHECK ((scope = 1 AND owner_member_id IS NULL) OR (scope = 2 AND owner_member_id IS NOT NULL))`.
     - Unique `(organization_id, shortcut_folded) WHERE scope = 1` and `(organization_id, owner_member_id, shortcut_folded) WHERE scope = 2`.
     - A GIN trigram index on `title_folded`.
   - Deleting a topic sets `topic_id = NULL` on its quick replies (`ON DELETE SET NULL` via composite FK, or explicit SQL in the store).
2. **Domain + stores:**
   - Domain records under `server/Nx.Domain/Omnichannel/Tags/**` and `QuickReplies/**`.
   - `IOmniTagStore` / `PostgresOmniTagStore` operations: list, upsert (create/rename/recolor), archive/unarchive, reorder (one statement with `unnest(@ids) WITH ORDINALITY`), set conversation tags (replace set), bulk add/remove (≤ 100 conversations × ≤ 10 tags, one transaction, returns affected conversations), and tag ids per conversation set.
   - `IOmniQuickReplyStore` / `PostgresOmniQuickReplyStore` operations: list visible (org rows + caller's personal rows), upsert, delete, topic upsert/delete.
   - Every query carries `organization_id`.
   - Extend the prompt 12/15 conversation list/sync queries in `PostgresOmnichannelStore*` to return `tag_ids` (`array_agg` / lateral subquery). Archived tags remain attached and are returned; clients render them greyed.
3. **Application:**
   - **Tags:**
     - name 1–40 after trim; color is any ARGB;
     - duplicate folded name → `OpStatus` conflict;
     - ≤ 200 active tags per org;
     - conversation tag changes require visibility on every conversation, and are fail-closed for bulk: if any conversation is not visible, nothing changes;
     - after commit, publish `OmniTagsChangedEvent` (catalog) and `OmniConversationChangedEvent` for each changed conversation, honouring prompt 15 per-connection visibility.
   - **Quick replies:**
     - org scope requires `omnichannel.quick_reply.manage`; personal scope requires `conversation.handle` and owner = caller (server forces `OwnerMemberId` = caller and ignores the wire value);
     - shortcut normalized: trim, drop a leading `/`, then fold; it must match the contract limits;
     - body validated with `OmniQuickReplyTemplate.TryValidate`; unknown variable → invalid;
     - ≤ 5 attachments, each a committed `storage_object` of the org with `content_type` starting `image/`;
     - topic must exist in the org;
     - ≤ 500 org and ≤ 200 personal quick replies;
     - after commit, publish `OmniQuickRepliesChangedEvent(scope)`: org scope to `omni:<org>`, personal only to the owner's connections.
4. **Handlers** `OmnichannelTagHandlers.cs`, `OmnichannelQuickReplyHandlers.cs`: one per opcode in `0x4030–0x4048`, with the attribute set from prompt 12 and `[RequirePermission]` per Task 3. Register in `Startup.cs`, compose in `Program.cs`, map in `OmnichannelWireMapper`.
5. **Tests:**
   - `OmniTagServiceTests`: permission matrix; duplicate name with different diacritics (`"Khách VIP"` vs `"khach vip"`) → conflict; bulk with one invisible conversation changes nothing; reorder persists.
   - `OmniQuickReplyServiceTests`: personal owner forced; another agent cannot see or edit my personal reply; unknown variable refused; non-image or foreign-org attachment refused; `/chao` and `chao` are the same shortcut.
   - `OmniTagStoreIntegrationTests` / `OmniQuickReplyStoreIntegrationTests` (Testcontainers): CRUD; `tag_ids` returned in conversation lists; topic delete nulls `topic_id`; org B can't see org A rows; `0006` applies twice idempotently.
   - Update `BaselineSchemaMigrationTests` and `SqlTenantIsolationGuardTests`.
6. **Skill** `routing-and-inbox.md`: update "Tags" and "Quick replies" to the implemented rules: variables, limits, permissions, attachment rule, `SendImmediately` as a client-side hint only (the server never auto-sends).

## Constraints

- `AGENTS.md`: per-org isolation (fail-closed), Native AOT, no `System.Security.Cryptography` in `server/`.
- `omnichannel`:
  - tags and quick replies are never pushed to Zalo;
  - the server never auto-sends a quick reply, because `SendImmediately` only tells the client to submit without editing;
  - notes are unaffected.
- `chat-domain`: commit, then fan out.
- Privacy: logs carry ids/counts; never log tag names or quick-reply bodies (they may contain customer data).
- Plausible wrong fix: storing tags as `text[]` on `omni_conversation`. That makes rename/archive and the tag filter in prompt 17 inconsistent. Use the join table.
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue.

## Definition of done

- [ ] All 11 request opcodes in `0x4030–0x4048` have handlers with `[RequirePermission]` and allow/deny tests.
- [ ] Conversation lists and `OmniConversationChangedEvent` carry `TagIds`.
- [ ] A personal quick reply is invisible to other members (test).
- [ ] Bulk tagging is all-or-nothing across visibility (test).
- [ ] `dotnet publish server/Nx.Host/Nx.Host.csproj -c Release -r linux-x64` succeeds with 0 warnings; `Nx.Architecture.Tests` passes.
- [ ] All `Verification` commands exit `0` with `0 Warning(s), 0 Error(s)`.

## Verification

```pwsh
# Run sequentially — never run dotnet build/test in parallel, and target .csproj directly:
dotnet build server/Nx.Host/Nx.Host.csproj -c Release
dotnet test tests/server/Nx.Application.Tests/Nx.Application.Tests.csproj -c Release --verbosity minimal
dotnet test tests/server/Nx.Host.Tests/Nx.Host.Tests.csproj -c Release --verbosity minimal
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
dotnet publish server/Nx.Host/Nx.Host.csproj -c Release -r linux-x64
```

## Out of scope

- Import/export of quick replies, sharing libraries between orgs, Zalo label sync.
- Tags on contacts (conversation tags only in v1).
- Activity timeline rows for tag changes.
- Client UI (composer `/` popup, tag chips).
