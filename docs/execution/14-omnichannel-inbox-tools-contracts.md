# 14 — Wire contracts for omnichannel inbox tools: routing, availability, tags, quick replies, inbox query, contact profile, rich Zalo replies

> **Type:** feat
> **Scope:** `shared: contracts` (omnichannel band `0x4000–0x4FFF`)
> **Depends on:** none (prompt 7 is merged)
> **Declared paths:**
> - `contracts/Nx.Contracts.Omnichannel/**`
> - `tests/contracts/Nx.Contracts.Tests/wire-manifest.v1.txt`
> - `tests/contracts/Nx.Contracts.Tests/ProtocolContractGuardTests.cs`
> - `tests/contracts/Nx.Contracts.Tests/OmniQuickReplyTemplateTests.cs`
> - `docs/execution/14-omnichannel-inbox-tools-contracts.md`

## Context

Prompts 6/7/9/12 give Nx a working Zalo personal inbox: QR connect, inbound, reply, notes, manual assignees, state, read position. A team inbox in Vietnam is expected to work like Pancake (docs.pancake.biz, "Chế độ xoay vòng", "Bộ lọc hội thoại", "Hỗ trợ trả lời", "Thẻ hội thoại"):

- automatic distribution: weighted round-robin, load-based, self-claim; agent receive status Available / Away / Lock; online-only or prefer-online; shuffle per cycle; maximum unanswered conversations per agent; returning customers stay with their agent; working hours; escalation that adds a second agent after X minutes unread; visibility "only my + unassigned conversations";
- colored conversation tags and bulk tagging;
- quick replies with a `/shortcut`, colored topics, variables and images;
- filters: unread, unreplied (longest waiting first), read-but-not-replied, has / has no phone, assignee, tag, channel account, time range, plus text search;
- a contact profile with an agent-edited name and phone;
- Zalo quote reply, recall, reactions, typing.

This prompt adds **only** the wire contracts for these features, so the server prompts (15–18) can run on a frozen surface. All changes are additive: new packets with new opcodes and new fields appended at higher `SerializeOrder` on two existing wire types. Under `review-gates` "Protocol version rules" this needs no `WireProtocol.Version` bump, and the golden manifest gets appended lines only.

## Findings

- Verified: the packet pattern, opcode conventions (even request / odd `*Reply`, events in `0x48xx`, data-less writes reply with `SharedOpCode.MutationResult = 0x7F00`), and the golden-manifest workflow are the same as in prompt 7 — `docs/execution/7-omnichannel-wire-contracts.md` "Findings"; `contracts/Nx.Contracts.Omnichannel/OmnichannelOpCode.cs`.
- Verified: used opcodes are `0x4000–0x401C` and events `0x4800–0x4803` — `contracts/Nx.Contracts.Omnichannel/OmnichannelOpCode.cs`.
- Verified: the manifest lists only top-level packet fields (`0x4803 …OmniConversationChangedEvent | 0:Conversation:OmniConversationWire`), so appending properties to `OmniConversationWire` / `OmniMessageWire` changes no existing manifest line — `tests/contracts/Nx.Contracts.Tests/wire-manifest.v1.txt`.
- Verified: last `SerializeOrder` of `OmniMessageWire` is `12` (`CreatedAtUnixMs`) — `contracts/Nx.Contracts.Omnichannel/OmniMessageWire.cs`. Check the last order of `OmniConversationWire` (`LastInboundAtUnixMs`, expected `13`) before appending.
- Verified: appending a field is safe while the packet has not shipped in a released protocol — `.agents/skills/nalix-core/SKILL.md:33-34`; `review-gates` table rows "New packet + new opcode" / "New field appended".
- Verified: Zalo.Net exposes `AddReactionAsync(…, ZaloReactionType, …)`, `UndoMessageAsync`, `SendQuoteMessageAsync`, `SendTypingAsync` — `.agents/skills/omnichannel/reference/zalo-personal.md` (API table).
- Decision (coordinator): agents with `omnichannel.conversation.read` may see a contact's **phone** in `OmniContactWire`. The prompt 7 rule ("no phone on the wire") was about channel accounts and external uids; a contact profile without the customer's phone defeats the CRM purpose. Phones still never go into push payloads, logs or NOTIFY.

## Tasks

1. **Enums** (`: byte`, explicit values, XML docs):
   - `OmniRoutingMode { Manual = 1, SelfClaim = 2, RoundRobin = 3, LoadBalanced = 4 }`.
   - `OmniOnlinePolicy { IgnoreOnline = 1, OnlineOnly = 2, PreferOnline = 3 }`.
   - `OmniVisibilityMode { All = 1, AssignedAndUnassigned = 2, AssignedOnly = 3 }`.
   - `OmniOffHoursPolicy { AssignAnyway = 1, OnlineOnly = 2, Queue = 3 }`.
   - `OmniAgentAvailability { Available = 1, Away = 2, Locked = 3 }`.
   - `OmniQuickReplyScope { Organization = 1, Personal = 2 }`.
   - `OmniAssigneeFilter { Any = 0, Me = 1, Unassigned = 2, Member = 3 }`.
   - `OmniReplyFilter { Any = 0, Unreplied = 1, ReadNotReplied = 2 }`.
   - `OmniPhoneFilter { Any = 0, HasPhone = 1, NoPhone = 2 }`.
   - `OmniConversationSort { LastMessageDesc = 1, WaitingLongest = 2 }`.
   - `OmniReaction { None = 0, Like = 1, Heart = 2, Haha = 3, Wow = 4, Cry = 5, Angry = 6 }`.
2. **Wire types** (`[GenerateFormatter]`, explicit layout, `Create()` factory):
   - `OmniRoutingAgentWire(MemberId Guid, Weight int, SortOrder int)`.
   - `OmniWorkingDayWire(DayOfWeek byte /*0 Sunday … 6 Saturday*/, StartMinute short, EndMinute short)`.
   - `OmniRoutingSettingsWire(ChannelAccountId Guid, Mode OmniRoutingMode, OnlinePolicy OmniOnlinePolicy, Visibility OmniVisibilityMode, ShuffleEachCycle bool, AutoAssignFirstReplier bool, MaxUnrepliedPerAgent int, KeepReturningCustomerAgent bool, EscalateUnreadAfterMinutes int, EscalationMaxExtraAgents int, UseWorkingHours bool, UtcOffsetMinutes short, WorkingDays OmniWorkingDayWire[], OffHoursPolicy OmniOffHoursPolicy, Agents OmniRoutingAgentWire[])`. A value of `0` means "off / unlimited" for the int fields.
   - `OmniAgentAvailabilityWire(MemberId, Availability OmniAgentAvailability, IsOnline bool, OpenAssigned int, Unreplied int)`.
   - `OmniTagWire(TagId Guid, Name string, ColorArgb uint, SortOrder int, IsArchived bool)`.
   - `OmniQuickReplyTopicWire(TopicId Guid, Name string, ColorArgb uint, SortOrder int)`.
   - `OmniQuickReplyWire(QuickReplyId Guid, Scope OmniQuickReplyScope, OwnerMemberId Guid, TopicId Guid, Shortcut string, Title string, Body string, AttachmentObjectIds Guid[], SendImmediately bool, SortOrder int, UpdatedAtUnixMs long)`.
   - `OmniConversationQueryWire(ChannelAccountIds Guid[], States OmniConversationState[], Assignee OmniAssigneeFilter, AssigneeMemberId Guid, TagIds Guid[], TagMatchAll bool, UnreadOnly bool, Reply OmniReplyFilter, Phone OmniPhoneFilter, FromUnixMs long, ToUnixMs long, Text string, Sort OmniConversationSort)`.
   - `OmniContactIdentityWire(ChannelAccountId Guid, Channel ChannelKind, ProviderDisplayName string, FirstSeenAtUnixMs long, LastSeenAtUnixMs long)`. Never include the provider uid.
   - `OmniContactWire(ContactId, DisplayName string, ProviderDisplayName string, Phone string, AvatarObjectId Guid, Identities OmniContactIdentityWire[], ConversationIds Guid[], UpdatedAtUnixMs long)`.
   - **Append** to `OmniConversationWire` (next orders): `TagIds Guid[]`, `HasPhone bool`, `WaitingSinceUnixMs long` (the first unreplied inbound time, `0` when the last customer message is answered), `LastOutboundAtUnixMs long`.
   - **Append** to `OmniMessageWire` (orders 13+): `QuotedMessageId Guid`, `IsRecalled bool`, `CustomerReaction OmniReaction`, `AgentReaction OmniReaction`.
3. **Opcodes** (append to `OmnichannelOpCode` with XML docs; "→ MR" means the reply is `MutationResult`):
   - Routing `0x4020–0x402F`:
     - `GetOmniRoutingSettings = 0x4020` / `…Reply = 0x4021`
     - `SetOmniRoutingSettings = 0x4022` → MR
     - `ListOmniAgentAvailability = 0x4024` / `…Reply = 0x4025`
     - `SetOmniAgentAvailability = 0x4026` → MR
     - `TakeOmniConversation = 0x4028` → MR
     - `ResetOmniRoutingCycle = 0x402A` → MR
   - Tags `0x4030–0x403F`:
     - `ListOmniTags = 0x4030` / `…Reply = 0x4031`
     - `UpsertOmniTag = 0x4032` / `…Reply = 0x4033`
     - `ArchiveOmniTag = 0x4034` → MR
     - `SetOmniConversationTags = 0x4036` → MR
     - `BulkTagOmniConversations = 0x4038` / `…Reply = 0x4039`
     - `ReorderOmniTags = 0x403A` → MR
   - Quick replies `0x4040–0x404F`:
     - `ListOmniQuickReplies = 0x4040` / `…Reply = 0x4041`
     - `UpsertOmniQuickReply = 0x4042` / `…Reply = 0x4043`
     - `DeleteOmniQuickReply = 0x4044` → MR
     - `UpsertOmniQuickReplyTopic = 0x4046` / `…Reply = 0x4047`
     - `DeleteOmniQuickReplyTopic = 0x4048` → MR
   - Inbox `0x4050–0x405F`:
     - `QueryOmniConversations = 0x4050` / `…Reply = 0x4051`
     - `GetOmniContact = 0x4052` / `…Reply = 0x4053`
     - `UpdateOmniContact = 0x4054` → MR
     - `BulkMarkOmniConversationsRead = 0x4056` / `…Reply = 0x4057`
   - Rich replies `0x4060–0x406F`:
     - `SendOmniQuotedReply = 0x4060` / `…Reply = 0x4061`
     - `RecallOmniMessage = 0x4062` → MR
     - `ReactOmniMessage = 0x4064` → MR
     - `SendOmniTyping = 0x4066` → MR
   - Events:
     - `OmniAgentAvailabilityChangedEvent = 0x4804`
     - `OmniTagsChangedEvent = 0x4805`
     - `OmniQuickRepliesChangedEvent = 0x4806`
     - `OmniContactChangedEvent = 0x4807`
     - `OmniRoutingSettingsChangedEvent = 0x4808`
4. **Packets** (fields in this order):
   - Routing:
     - `GetOmniRoutingSettings(ChannelAccountId)` → `(Status OpStatus, Settings OmniRoutingSettingsWire)`.
     - `SetOmniRoutingSettings(Settings OmniRoutingSettingsWire, ApplyNewWeightsNow bool)`.
     - `ListOmniAgentAvailability()` → `(Status, Agents OmniAgentAvailabilityWire[])`.
     - `SetOmniAgentAvailability(MemberId Guid /*Empty = self*/, Availability)`.
     - `TakeOmniConversation(ConversationId)`.
     - `ResetOmniRoutingCycle(ChannelAccountId)`.
   - Tags:
     - `ListOmniTags(IncludeArchived bool)` → `(Status, Tags OmniTagWire[])`.
     - `UpsertOmniTag(TagId /*Empty = create*/, Name, ColorArgb)` → `(Status, TagId)`.
     - `ArchiveOmniTag(TagId, Archived bool)`.
     - `SetOmniConversationTags(ConversationId, TagIds Guid[])`.
     - `BulkTagOmniConversations(ConversationIds Guid[], AddTagIds Guid[], RemoveTagIds Guid[])` → `(Status, Updated int)`.
     - `ReorderOmniTags(TagIds Guid[])`.
   - Quick replies:
     - `ListOmniQuickReplies()` → `(Status, Topics OmniQuickReplyTopicWire[], QuickReplies OmniQuickReplyWire[])`.
     - `UpsertOmniQuickReply(QuickReply OmniQuickReplyWire)` → `(Status, QuickReplyId)`.
     - `DeleteOmniQuickReply(QuickReplyId)`.
     - `UpsertOmniQuickReplyTopic(Topic OmniQuickReplyTopicWire)` → `(Status, TopicId)`.
     - `DeleteOmniQuickReplyTopic(TopicId)`.
   - Inbox:
     - `QueryOmniConversations(Query OmniConversationQueryWire, CursorSortKeyUnixMs long, CursorConversationId Guid, Limit int)` → `(Status, Conversations OmniConversationWire[], NextCursorSortKeyUnixMs long, NextCursorConversationId Guid, HasMore bool)`.
     - `GetOmniContact(ContactId)` → `(Status, Contact OmniContactWire)`.
     - `UpdateOmniContact(ContactId, DisplayName string, Phone string)`. An empty string clears the agent override.
     - `BulkMarkOmniConversationsRead(ConversationIds Guid[])` → `(Status, Updated int)`.
   - Rich:
     - `SendOmniQuotedReply(ConversationId, ClientMessageId, Body, QuotedMessageId)` → `(Status, MessageId, Seq long, CreatedAtUnixMs long)`.
     - `RecallOmniMessage(ConversationId, MessageId)`.
     - `ReactOmniMessage(ConversationId, MessageId, Reaction OmniReaction)`.
     - `SendOmniTyping(ConversationId)`.
   - Events:
     - `OmniAgentAvailabilityChangedEvent(Agent OmniAgentAvailabilityWire)`.
     - `OmniTagsChangedEvent(Tags OmniTagWire[])`.
     - `OmniQuickRepliesChangedEvent(Scope OmniQuickReplyScope)`. A hint only; the client refetches.
     - `OmniContactChangedEvent(Contact OmniContactWire)`.
     - `OmniRoutingSettingsChangedEvent(ChannelAccountId)`.
5. **Quick-reply template helper** `contracts/Nx.Contracts.Omnichannel/OmniQuickReplyTemplate.cs`. It is a pure, allocation-light static, shared by server validation and the client composer.
   - Variables (constants): `{{contact.name}}`, `{{contact.first_name}}`, `{{agent.name}}`, `{{account.name}}`.
   - `bool TryValidate(string body, out string? unknownVariable)`.
   - `string Render(string body, string contactName, string agentName, string accountName)`. `first_name` is the last whitespace-separated word, following Vietnamese naming. It must not throw on malformed braces.
   - Limits as constants: shortcut 1–32 chars of `[a-z0-9_-]` after folding; body ≤ 4000; ≤ 5 attachments; tag name 1–40.
   - Tests in `tests/contracts/Nx.Contracts.Tests/OmniQuickReplyTemplateTests.cs`: render each variable; `"Nguyễn Văn An"` → first name `"An"`; an unknown variable is reported; unbalanced braces are left verbatim.
6. **Golden manifest:** regenerate as documented in `WireManifestGoldenTests`. The diff must be added lines only, one per new packet (42 packets). Extend `ProtocolContractGuardTests` only if it lists opcode ranges or packets explicitly.

## Constraints

- `nalix-core`: source-generated serializers only; explicit layout; unique opcodes inside the band; `*Reply` / `*Event` naming; no `WireProtocol.Version` change.
- `omnichannel`:
  - no session material, provider uids or provider URLs on the wire;
  - notes keep their own packet; no packet may express a note as a customer reply;
  - tags and quick replies are Nx data and are never synced to Zalo labels or quick messages.
- `csharp-aot`: file header, explicit types, no reflection in production code, zero warnings. Never prefix type names with `Nx`.
- Plausible wrong fixes:
  - Adding a `Filters` field to the existing `SyncOmniConversations` packet. That changes an existing manifest line; use the new `QueryOmniConversations` instead.
  - Inserting new properties between existing ones. Append only.
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue.

## Definition of done

- [ ] Every opcode in Task 3 exists exactly once; no omnichannel packet uses an opcode outside `0x4000–0x4FFF`.
- [ ] `git diff origin/master -- tests/contracts/Nx.Contracts.Tests/wire-manifest.v1.txt` shows only added lines (42).
- [ ] Existing properties of `OmniConversationWire` / `OmniMessageWire` keep their `SerializeOrder`; new ones are appended after them.
- [ ] `WireProtocol.Version` is unchanged.
- [ ] `OmniQuickReplyTemplateTests`, `WireManifestGoldenTests`, `ProtocolContractGuardTests` pass.
- [ ] All `Verification` commands exit `0` with `0 Warning(s), 0 Error(s)`.

## Verification

```pwsh
# Run sequentially — never run dotnet build/test in parallel, and target .csproj directly:
dotnet build contracts/Nx.Contracts.Omnichannel/Nx.Contracts.Omnichannel.csproj -c Release
dotnet build app/Nx.Socket/Nx.Socket.csproj -c Release
dotnet build server/Nx.Host/Nx.Host.csproj -c Release
dotnet test tests/contracts/Nx.Contracts.Tests/Nx.Contracts.Tests.csproj -c Release --verbosity minimal
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
```

## Out of scope

- Server handling (prompts 15–18), client UI.
- Teams/groups with split ratios, shift schedules, staff statistics, import/export of quick replies, contact merge packets, Messenger-specific packets.
