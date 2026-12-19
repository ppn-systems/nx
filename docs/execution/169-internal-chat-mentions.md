# 169 — Complete internal-chat `@user` / `@all` mentions end to end (client composer, highlighting, live badge, server and push regression gates)

> **Coordinator decisions (binding):**
> - **D1–D9 are accepted as written.** This prompt is client-side plus regression tests only.
>   - It adds no packet, opcode, migration, permission or `AuditAction`.
>   - It changes no `server/`, `contracts/`, `client/` or `satellites/` source. A failing server regression test means STOP and open a `blocked` issue.
>   - The one new resx key, `ComposerMentionAllHint`, is approved; append it at the end of both files.
> - **Start condition:** start only once PR #222 (157) is on master, and branch from that master. If 168 (reactions) has landed, reuse its "genuinely new" RoomSeq predicate instead of writing a second one.
> - **Architecture budgets** (issue #211 rule):
>   - no new partials on pinned types;
>   - never raise any numeric budget;
>   - pinned files may only shrink or swap lines in place;
>   - edit architecture test files only to register new collaborator names.
> - **Merging:** merge origin/master often and never rebase.


> **Decisions (D1–D9 are recommended defaults; the owner may overrule them before or during review, record the outcome in the PR description):**
> - **D1 — no new wire contract.** The wire, server and push paths for mentions already exist on `origin/master` (see Findings). This prompt adds **no packet, no opcode, no `ChatOpCode` entry, no `RoomTimelineEventKind` value, no migration, no permission and no `AuditAction`**. The numbers the coordinator reserved (migration `0010`, opcodes outside `0x2070`–`0x2076`/`0x2014`/`0x2016`, `AuditAction` above 40) stay **unused**. Alternative not built: a `ListMyMentions` inbox packet or a per-message "mentioned" push kind (speculative; `feedback_no_speculative_contracts`).
> - **D2 — `@all` authorization: keep the existing rule, do not invent a new one.** `@all` is allowed when the sender holds `chat.mention.all` (`Permissions.ChatMentionAll`, in the default Member role), the room is not a DM, and, in a room with `>= ChatDomainPolicy.LargeChannelMemberThreshold` (500) members, the sender is room Moderator/Owner or org Admin/Owner (`RoomAuthorizer.CanMentionAll`, `RoomMessagingService.cs:144-160`). Justification: it is already implemented, tested and role-configurable (a custom role can drop `chat.mention.all`), it bounds the notification fan-out of one message to a room the sender administers once the room is large, and a room-role gate alone would not let an org turn the feature off. Alternative not built: a per-room "who may @all" setting (needs a schema column and a management packet). The client offers `@all` in every non-DM, non-omnichannel room and lets the server be authoritative (no client copy of the 500 threshold, no permission mirror); a `Forbidden` reply surfaces through the existing failed-send state.
> - **D3 — the server never parses the body for mentions.** Ids and the `MentionAll` flag arrive structured (chat-domain `SKILL.md:98`). The server does not check that `@Name` text exists in the body. The client is responsible for sending only ids whose token is still in the final text (Task 3). Alternative not built: server-side display-name matching (breaks on renames and Vietnamese folding, and leaks name lookups into the hot send path).
> - **D4 — non-room-member mention targets: dropped silently, not rejected.** Unknown, other-organization or malformed ids fail the whole send with `OpStatus.Invalid` (service-level, `RoomMessagingService.cs:162-177`). An existing org member who is not a member of THIS room is skipped by the store (`PostgresRoomTimelineStore.cs:124-137`): no `message_mention` row, no outbox row, no badge, and the id is absent from the echoed `MessageWire.MentionIds`. This mirrors the chat-domain rule "non-members are not added" and avoids a send failure on a leave race. Alternative not built: `Invalid` for non-room members.
> - **D5 — one mention badge, kept merged.** `ConversationRoomItem.MentionCount = MentionCount + AllMentionCountCapped` (`WorkspaceModelMapper.cs:141`) stays; the list shows one badge capped by `BadgeTextFormatter` (`99+`). It is made live: a genuinely new incoming message that mentions the caller increments it locally (Task 6). Alternative not built: two separate badges (`@` and `@all`).
> - **D6 — push stays id-only.** No change to `PushPayloadBuilder`; this prompt only adds regression gates (Task 8). Muted room: no push, badge still counts (chat-domain matrix, `message-lifecycle.md:84-90`).
> - **D7 — autocomplete matching:** word-prefix match on the Vietnamese-folded name (`VietnameseTextFolder.Fold`: NFD, marks stripped, `đ`→`d`, case folded), not substring. `@ngu` matches `Nguyễn Văn A`; `@van` matches it (second word); `@an` does NOT match `Nguyễn Văn Bình` through the middle of `Văn`. Results are ordered: whole-name prefix first, then word-prefix; ties alphabetical by folded name; at most **8** items; the caller is excluded; `@all` is one extra item (first when the query is a prefix of `all`). Alternative not built: keep substring matching (noisy in 500-member channels).
> - **D8 — highlight only structured mentions in internal rooms.** A `@token` span is highlighted as a mention only when it resolves to an id in the message's `MentionedMemberIds` (through the room member directory + the signed-in account) or is `@all` on a message with `MentionAll == true`. Typed `@Foo` text with no structured mention is plain text (it did not notify anyone, so it must not look like it did). Omnichannel messages keep the current heuristic tokenizer unchanged. Ids that do not resolve (member left the room) are not highlighted. Alternative not built: keep the Title-Case heuristic for internal rooms.
> - **D9 — no per-room notify level on the client.** The client has no `NotifyLevel` (grep of `contracts/client/ui/app` finds none), so desktop "incoming message" candidates still fire for every unmuted message even in `mentions`-level channels. That is a pre-existing gap needing a contract change; it is a follow-up, not built here.

> **Type:** feat
> **Scope:** `chat: mentions` (`ui/Nx.UI.ViewModels` composer + timeline, `ui/Nx.UI.Core`, `app/Nx.Shell`, server/satellite regression tests)
> **Depends on:**
> - **157 (internal chat edit/recall, PR #222), not yet merged.** It edits `ChatMessageItem.cs`, `WorkspaceModelMapper.cs`, `RoomStateCache.cs`, `TimelineEntryProjector.cs` and `SocketWorkspaceSession.cs`, all of which this prompt edits. Start only once 157 is on `origin/master`; base the branch on that master. 157 deliberately does not re-parse mentions on edit (`EditMessage.cs` doc: "Mentions are not re-parsed in v1"), so an edited message keeps its original structured mentions; D8 makes the highlight tolerate a token removed by an edit.
> - **168 (reactions)** also rewrites `RoomStateCache.AppendOrReplaceMessage` (a "genuinely new" predicate: `existingIdx < 0 && (RoomSeq == 0 || RoomSeq > room.LastSeq)`). If 168 is merged, reuse its local variable; if not, keep the plain `existingIdx < 0` and the `RoomSeq > room.LastSeq` guard added in Task 6. Merge `origin/master` (never rebase) before starting and before the final push; on a conflict keep BOTH sides.
> - 163 (PR #224) already batched mention hydration for search (`ChatSql.ListMessageMentionsForRoomSeqs`); this prompt does not touch search or `ChatSql*`.
> **Declared paths:**
> - `ui/Nx.UI.Core/Abstractions/IChatWorkspaceSession.cs` (add `bool mentionAll = false` to `SendMessageAsync`)
> - `ui/Nx.UI.Core/Models/ChatMessageItem.cs` (two init-only properties)
> - `ui/Nx.UI.Core/Resources/Strings.resx`, `ui/Nx.UI.Core/Resources/Strings.en.resx`, `ui/Nx.UI.Core/Localization/LocalizationService.Strings.cs` (exactly one new key, `ComposerMentionAllHint`)
> - `ui/Nx.UI.Showcase/ShowcaseWorkspaceSession.cs` (signature only)
> - `ui/Nx.UI.ViewModels/Workspace/ComposerMentionTracker.cs` (new)
> - `ui/Nx.UI.ViewModels/Workspace/ComposerAutocompleteEngine.cs`
> - `ui/Nx.UI.ViewModels/Workspace/ComposerSuggestionKind.cs` (add `MentionAll = 2`)
> - `ui/Nx.UI.ViewModels/Workspace/WorkspaceViewModel.cs` (ONLY the `_pendingMentionIds` field line, in place, same line count)
> - `ui/Nx.UI.ViewModels/Workspace/WorkspaceViewModel.Composer.cs` (net line DECREASE only)
> - `ui/Nx.UI.ViewModels/Workspace/WorkspaceViewModel.Timeline.cs` (net line DECREASE only)
> - `ui/Nx.UI.ViewModels/Workspace/RoomStateCache.cs`
> - `ui/Nx.UI.ViewModels/Timeline/MentionSpanResolver.cs` (new)
> - `ui/Nx.UI.ViewModels/Timeline/TimelineEntryProjector.cs`
> - `app/Nx.Shell/Services/SocketWorkspaceSession.cs` (ONLY two in-place line edits in `SendMessageAsync`; line count must stay 559)
> - `app/Nx.Shell/Services/WorkspaceModelMapper.cs`
> - `tests/architecture/Nx.Architecture.Tests/WorkspaceViewModelStructureTests.cs` (ADD `ComposerMentionTracker.cs` to `s_collaboratorFiles`; you may LOWER a measured number to the new exact count, never raise one)
> - `tests/app/Nx.UI.Tests/ComposerMentionTests.cs` (new)
> - `tests/app/Nx.UI.Tests/MentionTimelineTests.cs` (new)
> - `tests/app/Nx.UI.Tests/MentionBadgeTests.cs` (new)
> - `tests/app/Nx.UI.Tests/MessageActionsAndMentionTests.cs` (only if an existing assertion breaks because of D7/D8; keep intent)
> - `tests/server/Nx.Application.Tests/MentionSendPathTests.cs` (new)
> - `tests/server/Nx.Application.Tests/MentionOrgIsolationIntegrationTests.cs` (new)
> - `tests/server/Nx.Application.Tests/NotificationPolicyMentionTests.cs` (new)
> - `tests/server/Nx.Host.Tests/ChatMentionWebSocketIntegrationTests.cs` (new)
> - `tests/satellites/Nx.FCM.Tests/MentionPushPayloadTests.cs` (new)
> - any other file under `tests/app/**` that implements `IChatWorkspaceSession`/`IWorkspaceSession` by hand and stops compiling (compile-fix only: add the `mentionAll` parameter)
> - `.agents/skills/chat-domain/reference/message-lifecycle.md` (only the `## Mentions and notifications` section)

## Context

Internal chat mentions are mostly built. The wire carries structured `MentionIds[]` + `MentionAll`, the server validates them, stores one `message_mention` row per applied member, bumps `room_member.mention_count`, computes a capped `@all` count in `SyncRooms`, and writes `DirectMention`/`MentionAll` outbox rows that the FCM satellite turns into an id-only push. What is missing or wrong is on the client and in test coverage: the composer can never send `@all` (the shell hard-codes `mentionAll: false`), the composer attaches EVERY member whose display name merely appears as a substring after `@` (so `@Anh` also mentions `Anh Tuấn`) and keeps ids for tokens the user later deleted, autocomplete is substring-based and has no `@all` entry, the timeline highlights any `@Word` as a mention whether or not it notified anyone, and the room-list mention badge does not move when a mention arrives live. Locked decisions that apply: `AGENTS.md` (structured `@user`/`@all` in v1 scope, intra-organization only, individual per-verb packets, push payloads never contain message text, Vietnamese unaccented search first-class, no type name prefixed `Nx`), `chat-domain` (mentions arrive as structured ids; `@all` not fanned into per-member rows), `avalonia-client` (diacritic-insensitive popup; mention of the current user or `@all` highlights the whole row; budgets).

## Findings

**Already on `origin/master` (do NOT rebuild; verified at `ea15605` and by `git grep -il mention` on `origin/feat/157-*`, `origin/feat/163-*`, `origin/feat/168-*`: the three branches add no mention feature beyond 163's search batching):**

- Verified: wire. `SendMessage.MentionIds (Guid[])` + `MentionAll` (`contracts/Nx.Contracts.Chat/C2S/SendMessage.cs:39-45`); `MessageWire.MentionIds` + `MentionAll` (`MessageWire.cs:55-61`); `RoomSummaryWire.MentionCount` + `AllMentionCountCapped` (`RoomSummaryWire.cs:59-69`); `RoomListChangedEvent.MentionCount` for `ReadStateUpdated` (`S2C/RoomListChangedEvent.cs:34-36`). The client SDK already exposes `SendMessageAsync(..., Guid[]? mentionIds, bool mentionAll, ...)` (`client/Nx.Socket/Session/SocketSession.Chat.cs:129-143`, `Abstractions/IChatSocketClient.cs:50-51`) and maps both fields back (`SocketSession.Chat.cs:417-432`, `Chat/ChatMessageSnapshot.cs:23-24`). No `client/Nx.Socket` change is needed.
- Verified: server validation. `RoomMessagingService.cs:82` rejects `> ChatDomainPolicy.MaxMentionsPerMessage` (50); `:93-104` collects non-empty ids; empty id => `Invalid` (`:162`); `:144-160` `@all`: DM => `Invalid`, then `RoomAuthorizer.CanMentionAll` (permission + large-room role rule, `server/Nx.Domain/Chat/RoomAuthorizer.cs:61-95`, threshold `ChatDomainPolicy.cs:49`) => else `Forbidden`; `:167-176` `OrganizationMemberValidator.ValidateTargetMembers(..., rejectInactiveTargets: false)` against the precheck's org-scoped member statuses (`PostgresRoomSendPrecheckStore.cs:37-45`): unknown/other-org id => `Invalid`, disabled member => dropped. Existing tests: `RoomSendPrecheckStatusTests` (`SendMessage_MentionAllInDirectRoom_ReturnsInvalid`, `SendMessage_MentionAllWithoutPermission_ReturnsForbidden`, `SendMessage_UnknownMention_ReturnsInvalid`, `SendMessage_DisabledMention_IsDroppedAndSendSucceeds`, `SendMessage_DuplicateMentionIds_AppliedOnce`).
- Verified: server persistence. `PostgresRoomTimelineStore.cs:122-137` applies a mention only if it is not the sender, is in the room's member map and is unique; `ChatSql.Send.cs:64-75` `FanOutMessage` inserts `message_mention` rows, increments `room_member.mention_count` for exactly those ids, and inserts `notification_outbox` rows; `ChatSql.cs:136-208` (`ListMessageMentionsForSeqs`, `MarkRoomRead` recomputes `mention_count` excluding recalled/expired/cleared rows, `SyncRooms` computes `all_mentions_capped` with `LIMIT 100` from `message.mention_all`). `message_mention` has forced RLS (`0001_baseline.sql:543-546`). Existing tests: `PostgresChatStoreIntegrationTests`, `ChatSendPathIntegrationTests.AppendMessage_Mentions_InsertRowsAndIncrementCountsExactlyOnce`, `ChatReadVisibilityStoreIntegrationTests` (mention counts exclude expired/cleared), `ChatRoomServiceTests.MentionsNotificationOutbox_AndMarkRoomRead_EnforcePrivacyAndMonotonicity`.
- Verified: notification rules and push. `NotificationPolicy.EvaluateReason` (`server/Nx.Domain/Chat/NotificationPolicy.cs:17-59`): direct mention always wins and pushes even at `NotifyLevel.None`; `@all` => `MentionAll` unless `None`; muted recipients are skipped in the store loop (`PostgresRoomTimelineStore.cs:~148`) so a muted member gets the badge but no outbox row. `satellites/Nx.FCM/Payload/PushPayloadBuilder.cs` emits only the keys `v, kind, org, room, seq, reason` and fixed vi/en strings per reason (`AllowedKeys`); `ProviderTests.PayloadBuilder_EmitsOnlyAllowedKeys_ForEveryReasonAndLocale` guards the keys. There is NO pure unit test of `NotificationPolicy` for the mention matrix (`grep -rIl NotificationReason.MentionAll tests` finds only `ChatRoomServiceTests` and `ProviderTests`): Task 8 adds it.
- Verified: client pieces. `ComposerAutocompleteEngine.BuildSuggestions` (`ui/Nx.UI.ViewModels/Workspace/ComposerAutocompleteEngine.cs:51-77`) already uses `VietnameseTextFolder.ContainsFolded` (unaccented works) but substring-matches, has no cap, no `@all`, no self-exclusion; `ApplySuggestion` records the picked id in `_pendingMentionIds` (`WorkspaceViewModel.Composer.cs:~399-425`); `MessageRichTextTokenizer` already recognises `@all` and known display names (`MessageRichTextTokenizer.cs:201-243`); `ChatMessageItem.MentionsMe` is computed from ids + `MentionAll` (`WorkspaceModelMapper.cs:34-41`) and drives the row highlight (`ConversationTimelineView.axaml` `Classes.mentioned="{Binding MentionsMe}"`); `ConversationListItemViewModel.HasMention` shows the badge (`ConversationListView.axaml:564`); `UserPreferences.EnableMentionSuggestions` exists.

**Gaps this prompt closes (all verified by code read unless marked suspected):**

- Verified: `@all` can never be sent. `SocketWorkspaceSession.SendMessageAsync` passes `mentionAll: false` (`app/Nx.Shell/Services/SocketWorkspaceSession.cs:322`) and `IChatWorkspaceSession.SendMessageAsync` has no `mentionAll` parameter (`ui/Nx.UI.Core/Abstractions/IChatWorkspaceSession.cs:36-43`). Omnichannel and `RoomManagementSessionService.cs:253-254` keep `mentionAll: false` (correct, out of scope).
- Verified: over-mentioning. `WorkspaceViewModel.Composer.cs:46-60` adds every active member whose `"@" + DisplayName` is a case-insensitive substring of the body: typing `@Anh Tuấn` also adds a member named `Anh`; two members with the same display name are both added though one was picked; ids picked from the popup stay in `_pendingMentionIds` after the user deletes the token (only cleared on send/draft change, `:71`, `:572`). A hostile or buggy client can also send ids with no token (D3: the server accepts that by design).
- Verified: highlight is not tied to a real mention. `TimelineEntryProjector.cs:178` tokenizes every body with `MessageRichTextTokenizer.Tokenize(msg.Body, knownMentionNames)`, whose last fallbacks highlight any `@Capitalised Words` or `@token`; `@all` is highlighted even when `MentionAll` is false. `ChatMessageItem` carries only the boolean `MentionsMe`, not the ids.
- Verified: the room-list mention badge never moves on a live push. `RoomStateCache.AppendOrReplaceMessage` (`RoomStateCache.cs:~234-296`) updates `UnreadCount` only; `MentionCount` changes only through `UpdateRoomReadState` (`:317-330`) and `SyncRooms` mapping.
- Verified: budgets. `WorkspaceViewModel.Composer.cs` is at its measured 588 lines and `WorkspaceViewModel.Timeline.cs` at 360 (`tests/architecture/Nx.Architecture.Tests/WorkspaceViewModelStructureTests.cs:20-35`, checks are `>` the measured value), `SocketWorkspaceSession.cs` is at 559 and any new `SocketWorkspaceSession*.cs` file is rejected. Every edit to those three files must be a line-neutral swap or a net decrease, which the extraction in Tasks 3-4 provides.
- Suspected: the incoming-message path may be fed by `SyncRoom` delta replays as well as pushes, which would double-count a live mention increment on top of `SyncRooms` counts. Task 6 therefore increments only when `message.RoomSeq > room.LastSeq`, and `SyncRoomDeltaReplay_DoesNotDoubleCountMentions` pins it. Confirm by reading `SocketWorkspaceSession`'s delta-apply path before writing the test.
- Suspected: `ShowcaseWorkspaceSession` and a few hand-written `IWorkspaceSession` test doubles (known pattern: `tests/app/Nx.UI.Tests/SettingsViewModelTests.cs`, `Session/SocketWorkspaceSessionContractTests.cs`) implement `SendMessageAsync`; confirm by building and fix only the signature.
- Suspected: `ComposerSuggestionItemViewModel` is bound in `ConversationTimelineView.axaml` (~line 1197) using `Title`/`Subtitle`; the `@all` item needs no AXAML change if it reuses those. Confirm; do NOT edit AXAML (out of scope), a layout problem is a blocker.

## Key decisions (record them in the PR description)

1. **D1–D9** as in the header block, each with the alternative that was not built.
2. **Where logic lives.** New behaviour goes into `ComposerMentionTracker` (send-time resolution and picked-token bookkeeping), `ComposerAutocompleteEngine` (matching), `MentionSpanResolver` (per-message spans) and `RoomStateCache` (badge), never into new partials of `WorkspaceViewModel`/`SocketWorkspaceSession` (issue #211 rule). The three pinned files only shrink or swap lines in place.
3. **Token boundary rule (one definition, shared):** a mention token is `@` preceded by start-of-text, whitespace, `(`, `[` or `"` (same as `MessageRichTextTokenizer.IsMentionBoundaryBefore`) and followed by end-of-text or a non-letter-or-digit (`IsMentionBoundaryAfter`). `ComposerMentionTracker` and `MentionSpanResolver` must apply exactly this rule; make the two helpers `internal` in `Nx.UI.Core` (`MessageRichTextTokenizer`) only if needed, otherwise copy them into one `internal static` helper inside `MentionSpanResolver` and call it from the tracker. Do not duplicate it a third time.
4. **Cap.** The client trims resolved mention ids to the first 50 (mirrors `ChatDomainPolicy.MaxMentionsPerMessage`; add a comment naming the server constant, the server stays authoritative and returns `Invalid` above it).
5. **Self.** The sender's own id is never sent and never suggested (the server drops it anyway, `PostgresRoomTimelineStore.cs:127`).

## Tasks

Implement in this order, one commit per numbered group, building after each.

1. **Session plumbing for `@all` (line-neutral).**
   1. `IChatWorkspaceSession.SendMessageAsync`: add `bool mentionAll = false,` on its own line between `IReadOnlyList<Guid> mentionIds,` and `CancellationToken ct = default` (the interface file is not pinned); update the `<param>` docs.
   2. `SocketWorkspaceSession.cs`: two in-place edits so the file stays at 559 lines. Change the line `IReadOnlyList<Guid> mentionIds,` (about line 300) to `IReadOnlyList<Guid> mentionIds, bool mentionAll = false,` and the line `mentionAll: false,` (about line 322) to `mentionAll: mentionAll,`. Verify with a `'\n'` count that the file is still 559. If an analyzer rejects the two-parameter line, STOP and file a blocker rather than adding a line. The omnichannel branch (`SendOmnichannelMessageAsync`) ignores `mentionAll`.
   3. `ShowcaseWorkspaceSession.cs` and any hand-written implementer under `tests/app/**`: add the parameter (compile-fix only; the showcase echoes `MentionAll` onto the returned `ChatMessageItem`).
2. **Message model.** `ChatMessageItem`: add `public IReadOnlyList<Guid> MentionedMemberIds { get; init; } = [];` and `public bool MentionAll { get; init; }` (keep `MentionsMe`). `WorkspaceModelMapper.MapMessage`: set both from `ChatMessageSnapshot.MentionIds`/`MentionAll` (clone the list; recalled messages get `[]`/`false`, matching the server redaction `ChatDomainPolicy.cs:122-147`). `ChatMessageItem` round-trips in the local store through the source-generated JSON context, so no schema change; confirm `LocalWorkspaceStoreTests` still pass. The sent-message path in `SocketWorkspaceSession.SendMessageAsync` (the `ChatMessageItem sent = new() {...}` block) must also set both properties from the arguments and from the outcome: do this with one object-initializer line each ONLY if the 559-line budget allows; otherwise set them in a `with` applied inside `WorkspaceViewModel`'s send flow (Task 3) so the shell file does not grow.
3. **`ComposerMentionTracker` (collaborator).** New `internal sealed class` in `ui/Nx.UI.ViewModels/Workspace/` (no `Dispatcher`/`Task.Run`/`ILogger`/`Subscribe`/reflection; follow the forbidden-token rules of its sibling collaborators). API: `void Pick(Guid memberId, string token)` (token is the exact inserted text, e.g. `@Nguyễn Văn A`); `void PickAll()`; `MentionResolution Resolve(string body, IReadOnlyList<ConversationMemberItem> members, Guid selfId, bool allowAll)`; `void Clear()`. `MentionResolution` is a `readonly record struct (IReadOnlyList<Guid> MemberIds, bool MentionAll)`. `Resolve` rules, in order: (a) a picked id is kept only if its exact token occurs in `body` under the boundary rule (ordinal, case-insensitive); (b) for each remaining boundary-valid `@` in `body`, take the longest active-member display name that matches case-insensitively at that point with a valid right boundary; add it only if that name is unique among `members` (ambiguous names are skipped, never guessed) and the member is not `selfId`; (c) a boundary-valid `@all` token sets `MentionAll` only when `allowAll`; (d) ids are de-duplicated, order of first appearance, trimmed to 50. `WorkspaceViewModel.cs`: replace the field `private readonly List<Guid> _pendingMentionIds = [];` with `private readonly ComposerMentionTracker _mentions = new();` (same line, no new line). `WorkspaceViewModel.Composer.cs`: delete the member-scan loop (`:46-60`) and replace with one `ComposerMentionTracker.MentionResolution mentions = _mentions.Resolve(normalizedBody, _cache.ActiveMembers, this.Account.MemberId, allowAll: room.Kind != ConversationKind.Direct && !this.IsOmnichannelRoom);`, pass `mentions.MemberIds` and `mentions.MentionAll` to both `_session.SendMessageAsync` calls (the attachments loop passes them only for `i == 0`, as it does for ids today), replace the three `_pendingMentionIds` uses (`Add` in `ApplySuggestion`, the two `Clear()` calls) with `_mentions.Pick(...)`/`_mentions.Clear()`, and `ApplySuggestion` calls `_mentions.PickAll()` for `ComposerSuggestionKind.MentionAll`. The `ReplyAutoMention` code at `:467-477` that adds the quoted author uses `_mentions.Pick(senderId, mentionToken)`. The file must end with FEWER lines than 588; lower `["WorkspaceViewModel.Composer.cs"]` and, if applicable, `MeasuredTotalLines` to the exact new counts. Add `ComposerMentionTracker.cs` to `s_collaboratorFiles`.
4. **Autocomplete engine.** `ComposerAutocompleteEngine.BuildSuggestions` (keep its public-to-assembly signature; add one optional trailing parameter `Guid selfId = default` and one `bool allowMentionAll = false`; update the single caller `UpdateSuggestions` at `WorkspaceViewModel.Composer.cs:~516` in place): implement D7 (fold both sides once per member, word-prefix test = `folded.StartsWith(q) || folded.Contains(" " + q)`, order key = (prefix rank, folded name), cap 8, skip `selfId` and `MemberId == Guid.Empty`); when `allowMentionAll` and `"all".StartsWith(foldedQuery)` (an empty query counts) add a `ComposerSuggestionItemViewModel(ComposerSuggestionKind.MentionAll, "@", "@all", <localized hint>, "@all", null)` first. Add `MentionAll = 2` to `ComposerSuggestionKind`. Add the localized hint through ONE new key `ComposerMentionAllHint` (vi: `Thông báo cho mọi người trong phòng`, en: `Notify everyone in this room`) in `Strings.resx`, `Strings.en.resx` and `LocalizationService.Strings.cs`, appended at the end of each (so a merge conflict is a pure "keep both"); `LocalizationResxTests` must stay green. The engine stays stateless and static; it receives the hint string as an argument if it cannot reach `LocalizationService`.
5. **Timeline highlighting.** New `MentionSpanResolver` (`internal static`, `ui/Nx.UI.ViewModels/Timeline/`): `IReadOnlyList<MessageTextSpan> Tokenize(ChatMessageItem msg, ConversationRoomItem room, IReadOnlyDictionary<Guid, string> directory, IReadOnlyList<string>? legacyKnownNames)`. Internal rooms (`room.Section == WorkspaceSection.InternalChat`): build the name list from `msg.MentionedMemberIds` resolved through `directory` (skip unresolved ids), add `"all"` handling only when `msg.MentionAll`, and tokenize with a mode that highlights ONLY those names (and `@all` only when allowed): add an optional `MessageRichTextTokenizer.Tokenize(..., bool structuredMentionsOnly = false)` parameter that disables fallbacks 3 and the `@all` shortcut unless the caller passes `allowAllToken: true`; URL/e-mail spans are unchanged. Omnichannel rooms: call the current overload with `legacyKnownNames` exactly as today. `TimelineEntryProjector.cs`: replace the `knownMentionNames` parameter type in place with `IReadOnlyDictionary<Guid, string>? mentionDirectory` ONLY IF that does not add parameters (it must not); keep `knownMentionNames` for omnichannel by deriving it inside the resolver from the dictionary values. `WorkspaceViewModel.Timeline.cs:61-70`: replace the 10-line `knownMentionNames` builder with one static helper call `MentionSpanResolver.BuildDirectory(_cache.ActiveMembers, this.Account.MemberId, this.Account.DisplayName)` (net decrease; lower the measured number). Do NOT edit any AXAML: the whole-row highlight already follows `MentionsMe`.
6. **Live mention badge.** `RoomStateCache.AppendOrReplaceMessage`: when the snapshot is genuinely new (`existingIdx < 0`; reuse 168's predicate if present), `!message.IsMine`, `message.MentionsMe`, `message.RoomSeq > room.LastSeq` (so a delta replay of history never double counts) and the message is not already read (`activeRoomId != roomId || !isAtBottom`, the same condition as `incrementUnread`), set `MentionCount = room.MentionCount + 1` in the `updated` record. A muted room still counts (badge only, D6). `UpdateRoomReadState` stays the only place that sets it to the server value. No change to `UnreadCount` logic.
7. **Docs.** Rewrite only the `## Mentions and notifications` section of `message-lifecycle.md` to the as-built behaviour: structured ids, D3/D4 (silent drop for non-room members, `Invalid` for unknown/other-org), D2 `@all` rule with the 500 threshold, `@all` not fanned into per-member rows, D5 merged badge, D6 matrix unchanged, edits do not re-parse mentions in v1.
8. **Regression gates (server and satellite, tests only; if one fails, STOP and file a blocker: this prompt does not edit `server/**` or `satellites/**` source).** See the Tests section.

## Tests (names are binding)

Pure domain (`tests/server/Nx.Application.Tests/NotificationPolicyMentionTests.cs`, `[Theory]` over `NotifyLevel` x `RoomKind`):
- `DirectMention_NotifyLevelNone_StillReturnsDirectMention`
- `DirectMention_BeatsQuoteReplyAndMentionAll`
- `MentionAll_NotifyLevelMentions_ReturnsMentionAll`
- `MentionAll_NotifyLevelNone_ReturnsNull`
- `ChannelMessageWithoutMention_NotifyLevelMentions_ReturnsNull`
- `DefaultLevel_PublicChannel_BehavesAsMentions_PrivateChannelAndDirect_BehaveAsAll`

Server service/in-memory (`tests/server/Nx.Application.Tests/MentionSendPathTests.cs`; do not duplicate the five `RoomSendPrecheckStatusTests` cases):
- `SendMessage_MentionOfOrgMemberNotInRoom_IsDroppedFromRowsOutboxAndEchoedMentionIds`
- `SendMessage_MentionAllInLargeChannel_ByPlainMember_ReturnsForbidden` (room at the threshold)
- `SendMessage_MentionAllInLargeChannel_ByRoomModerator_ReturnsOk`
- `SendMessage_MentionAllInLargeChannel_ByOrgAdminWhoIsRoomMember_ReturnsOk`
- `SendMessage_MoreThanFiftyMentions_ReturnsInvalid`
- `SendMessage_MentionAll_MemberAlsoDirectlyMentioned_GetsSingleDirectMentionOutboxRow`
- `SendMessage_MentionedMemberWithMutedRoom_GetsMentionRowAndBadgeButNoOutboxRow`
- `SendMessage_MentionAll_DoesNotCreateMessageMentionRowsOrBumpMentionCount`
- `SendMessage_SenderMentionsSelf_SelfIsDroppedAndNotNotified`

Store integration, Testcontainers (`MentionOrgIsolationIntegrationTests`, `[Trait("Category","Integration")]`, pattern `ChatSendPathIntegrationTests`/`SendPathHarness`):
- `SendMessage_MentionIdFromOtherOrganization_ReturnsInvalidAndWritesNothing` (org A room, org B member id: no `message`, `message_mention`, `notification_outbox` row; `room.last_seq` and every `room_member.mention_count` unchanged)
- `MessageMention_ForcedRls_OrgBSessionSeesZeroOfOrgAMentions` (org-B `OrganizationDbSession` sees 0 rows; no GUC fails closed)
- `SyncRooms_MentionAndAllMentionCounts_AreScopedToCallerAndOrganization`

Wire/host (`ChatMentionWebSocketIntegrationTests`):
- `SendMessage_WithMentionIdsAndMentionAll_OtherClientReceivesStructuredMentionsInTimelineEvent` (`MessageWire.MentionIds` equals the applied ids, `MentionAll == true`)
- `SendMessage_MentionAllByPlainMember_InLargeChannel_ReturnsForbiddenOverTheWire`

Push privacy (`tests/satellites/Nx.FCM.Tests/MentionPushPayloadTests.cs`):
- `PayloadBuilder_MentionReasons_UseFixedStringsAndNeverContainRoomOrMemberText`
- `PayloadBuilder_MentionReasons_CarryOnlyAllowedKeysWithGuidAndNumericValues`

UI / app (`tests/app/Nx.UI.Tests`):
- `ComposerMentionTests.PickedMemberWithTokenKept_PickedMemberWithTokenDeleted_IsDropped`
- `ComposerMentionTests.TypedFullNameWithoutPicking_ResolvesWhenUnique`
- `ComposerMentionTests.TypedAmbiguousDisplayName_ResolvesNobody`
- `ComposerMentionTests.ShortNameDoesNotMentionLongerNamedMember` (`@Anh Tuấn` does not add member `Anh`)
- `ComposerMentionTests.TwoMembersSameNameOnlyPickedOneIsSent`
- `ComposerMentionTests.AtAllToken_SetsMentionAllInGroupRoom_NotInDirectOrOmnichannelRoom`
- `ComposerMentionTests.MoreThanFiftyMentions_AreTrimmedToFifty`
- `ComposerMentionTests.SendFlow_PassesIdsAndMentionAllToSession` (fake `IWorkspaceSession` records `mentionIds`/`mentionAll`)
- `ComposerMentionTests.Autocomplete_Unaccented_ngu_MatchesNguyen_AndDj_MatchesDinhViaDStroke` (`@ngu` => `Nguyễn Văn A`, `@dinh` => `Đinh Văn B`)
- `ComposerMentionTests.Autocomplete_WordPrefixOnly_AnDoesNotMatchMiddleOfVan`
- `ComposerMentionTests.Autocomplete_OrdersWholeNamePrefixBeforeWordPrefix_CapsAtEight_ExcludesSelf`
- `ComposerMentionTests.Autocomplete_AtAllOfferedInGroupRoom_NotInDirectRoom_AndAppliesAsMentionAllSuggestion`
- `ComposerMentionTests.Autocomplete_EmailLikeTextBeforeAt_DoesNotTrigger` (`a@b` no popup)
- `ComposerMentionTests.Autocomplete_DisabledByPreference_ReturnsNothing`
- `MentionTimelineTests.StructuredMention_IsHighlighted_UntaggedAtWordIsPlainText`
- `MentionTimelineTests.AtAll_HighlightedOnlyWhenMessageHasMentionAll`
- `MentionTimelineTests.MentionOfMemberWhoLeft_IsNotHighlightedAndDoesNotThrow`
- `MentionTimelineTests.OmnichannelMessage_KeepsLegacyHeuristicTokenizer`
- `MentionTimelineTests.MessageMentioningMeOrAll_SetsMentionedRowClass` (`MessageEntryViewModel.MentionsMe`)
- `MentionTimelineTests.MapMessage_FillsMentionedMemberIdsAndMentionAll_AndRecalledClearsThem`
- `MentionBadgeTests.LiveMentionInInactiveRoom_IncrementsMentionCountOnce`
- `MentionBadgeTests.LiveMentionInActiveRoomAtBottom_DoesNotIncrementMentionCount`
- `MentionBadgeTests.LiveMentionInMutedRoom_StillIncrementsBadge`
- `MentionBadgeTests.SyncRoomDeltaReplay_DoesNotDoubleCountMentions`
- `MentionBadgeTests.ReadStateUpdated_ResetsMentionCountToServerValue`
- `MentionBadgeTests.MessageWithoutMention_DoesNotChangeMentionCount`

Existing tests that must keep passing unchanged in intent: `MessageActionsAndMentionTests`, `SettingsViewModelTests` (mention suggestions toggle), `WorkspaceViewModelTests`, `LocalizationResxTests`, `RoomSendPrecheckStatusTests`, `ProviderTests`, the architecture project.

## Constraints

- **Architecture budgets (`avalonia-client`, `review-gates`, issue #211).** Do NOT add any `SocketWorkspaceSession*.cs` partial or any `WorkspaceViewModel*.cs` file/property/command, and NEVER raise a number in `tests/architecture/**`. `SocketWorkspaceSession.cs` must still be exactly 559 lines; `WorkspaceViewModel.Composer.cs` (588) and `WorkspaceViewModel.Timeline.cs` (360) may only shrink; `WorkspaceViewModel.cs` keeps 1201 lines; the only architecture-test edits allowed are adding `ComposerMentionTracker.cs` to the collaborator list and LOWERING measured numbers. The plausible wrong fix, a `WorkspaceViewModel.Mentions.cs` partial or logic added inline to `Composer.cs`, fails `WorkspaceViewModelStructureTests`. Check forbidden tokens in collaborators before writing them.
- **No speculative contracts (`feedback_no_speculative_contracts`, D1).** No packet, opcode, enum value, wire field, migration, permission or `AuditAction` is added. `git diff origin/master -- contracts/ server/Nx.Infrastructure/Migrations server/Nx.Domain/Identity client/` must be empty. `WireProtocol.Version` stays `1`; both golden manifests are untouched. If a gap seems to need a new wire field (for example a client-visible `NotifyLevel`, D9), STOP and file a blocker.
- **Prefer standard Nalix components (`feedback_prefer_nalix_standard`).** No new rate limiter, permission mechanism or custom serializer; mentions reuse `SendMessage`'s existing `PacketRateLimit`/`RequirePermission`.
- **Org isolation (`chat-domain`, `identity-and-deployment`, `do-not-do`).** Mentions are strictly intra-organization (`organization_id` in every query, fail-closed); the cross-org tests in Task 8 are mandatory. Never accept a member id the caller's organization does not own. No cross-org mention suggestions: the autocomplete only ever lists the active room's members.
- **Privacy (`chat-domain`, PDP Law 91/2025).** Push payloads carry ids, a numeric reason and a fixed string only; never message text, sender names, room names. Client logs and exceptions must not include the message body or display names.
- **Vietnamese (`avalonia-client`).** All matching goes through `VietnameseTextFolder` (NFD, `đ`/`Đ`, marks stripped); outbound text is NFC (`NormalizeForSend`, already applied before the tracker runs, so tokens are compared against the NFC body). Never mutate the composer text while an IME preedit is active (the engine only reads `ComposerText`). Plausible wrong fix: comparing raw strings with `OrdinalIgnoreCase` for matching, which fails `@ngu` vs `Nguyễn`.
- **`@all` (D2).** Do not duplicate the 500 threshold or the permission list on the client; do not hide `@all` based on a guessed role. Plausible wrong fix: letting the client send `mentionAll` for DMs or omnichannel rooms (server returns `Invalid`/the omnichannel session ignores it).
- **C# 14 / Native AOT (`csharp-aot`).** PPN Systems Apache-2.0 two-line header, explicit types (no `var`), no `Nx`/`Nalix`/`Avalonia` type prefixes and no `Core`/`Admin` in new names (`feedback_project_naming`), no reflection, no regex that needs runtime codegen (use span scanning), allocations kept low in the per-keystroke autocomplete path (fold each name once per call, no LINQ in the hot loop).
- **Localization.** Exactly one new key, in both `.resx` files and `LocalizationService.Strings.cs`; no other resource edits.
- **Testing (`testing`).** Testcontainers for isolation tests, `[Trait("Category","Integration")]`, in-process Nalix test for the wire test; UI tests follow `WorkspaceViewModelTests`/`SettingsViewModelTests`.
- Stay strictly inside `Declared paths`; any required edit outside them (in particular `server/**`, `contracts/**`, `client/**`, `satellites/**` source or AXAML) is a blocker issue, not an ad-hoc change.

## Definition of done

- [ ] `ChatMessageItem` for a message whose snapshot has `MentionIds = [A, B]` and `MentionAll = true` maps to `MentionedMemberIds == [A, B]`, `MentionAll == true`, and `MentionsMe == true` for member A and for any member (via `MentionAll`); a recalled snapshot maps to `[]`/`false` (`MentionTimelineTests.MapMessage_...`).
- [ ] Typing `@ngu` in a group room whose members include `Nguyễn Văn A` shows that member as the first suggestion; `@dinh` shows `Đinh Văn B`; `@an` does not list `Nguyễn Văn Bình`; at most 8 items; the signed-in member is never listed; `a@b` shows no popup; with `EnableMentionSuggestions == false` there is no popup (`ComposerMentionTests.Autocomplete_*`).
- [ ] In a group room (`ConversationKind` not `Direct`, not omnichannel) typing `@a` offers a first item `@all` with Kind `MentionAll`, applying it inserts `@all ` and the next send calls `IChatWorkspaceSession.SendMessageAsync` with `mentionAll == true`; in a DM and in an omnichannel room the item is never offered and `mentionAll == false` even if the text contains `@all` (`ComposerMentionTests.SendFlow_...`, `AtAllToken_...`).
- [ ] The ids passed to `SendMessageAsync` equal exactly the members whose `@DisplayName` token is in the final body: a picked member whose token was deleted is not sent; `@Anh Tuấn` does not add a member named `Anh`; two members with the same display name yield only the picked one (or none when typed and ambiguous); the list is trimmed to 50 (`ComposerMentionTests.*`).
- [ ] `SocketWorkspaceSession.SendMessageAsync` forwards the `mentionAll` argument to `ISocketSession.SendMessageAsync(..., mentionAll: mentionAll, ...)` (recorded by the fake socket in `SendFlow_PassesIdsAndMentionAllToSession` or a `SocketWorkspace*` test); `app/Nx.Shell/Services/SocketWorkspaceSession.cs` still has exactly 559 `'\n'`.
- [ ] Server: a mention of an org member who is not in the room produces no `message_mention` row, no `notification_outbox` row, no `mention_count` change, and is absent from the committed `MessageRecord.MentionIds` (`SendMessage_MentionOfOrgMemberNotInRoom_...`); a mention id belonging to another organization returns `OpStatus.Invalid` and leaves `message`, `message_mention`, `notification_outbox`, `room.last_seq` and all `mention_count` unchanged (`SendMessage_MentionIdFromOtherOrganization_...`); an org-B session sees 0 org-A `message_mention` rows (`MessageMention_ForcedRls_...`).
- [ ] `@all` rule (D2): plain member in a room at the 500-member threshold gets `OpStatus.Forbidden`; a room Moderator and an org Admin who is a room member get `OpStatus.Ok`; in a DM `OpStatus.Invalid`; `@all` creates no `message_mention` row and no `mention_count` increment but creates `MentionAll` outbox rows for non-muted, non-`None` recipients (`MentionSendPathTests.*`, `ChatMentionWebSocketIntegrationTests.*`).
- [ ] Notification matrix: `NotificationPolicy.EvaluateReason` returns `DirectMention` for a direct mention at every `NotifyLevel` including `None`, `MentionAll` for `@all` at `All`/`Mentions`/`Default(public)`, `null` for `@all` at `None`, and `null` for a plain channel message at `Mentions` (`NotificationPolicyMentionTests.*`); a muted recipient gets a badge but no outbox row (`SendMessage_MentionedMemberWithMutedRoom_...`).
- [ ] Push privacy: for every `NotificationReason` mention value and both locales the `PushMessage` data keys equal `PushPayloadBuilder.AllowedKeys`, values are GUID/numeric strings, and the visible title/body are the fixed strings (`MentionPushPayloadTests.*`); `git diff origin/master -- satellites/` is empty.
- [ ] Timeline: in an internal room a body `Chào @Nguyễn Văn A, @Foo và @all` with `MentionedMemberIds = [A]`, `MentionAll == false` yields exactly one `MessageTextSpanKind.Mention` span (`@Nguyễn Văn A`); with `MentionAll == true` it yields two (the second is `@all`); an omnichannel message with the same body still yields the legacy spans (`MentionTimelineTests.*`); no AXAML file changed.
- [ ] Badge: a live message with `MentionsMe == true`, `RoomSeq > LastSeq`, in an inactive room increments `ConversationRoomItem.MentionCount` by exactly 1 and `ConversationListItemViewModel.HasMention` is true; the same message in the active room at the bottom, a replayed `RoomSeq <= LastSeq` message, and a message without a mention change nothing; `ReadStateUpdated` resets the count to the server value (`MentionBadgeTests.*`).
- [ ] `git diff origin/master -- contracts/ client/ satellites/ server/ app/Nx.Shell/Services/SocketWorkspaceSession.cs` shows no change other than the two in-place lines in `SocketWorkspaceSession.cs`; no new migration file exists; `AuditAction` and `ChatOpCode` are unchanged; both golden manifests are unchanged.
- [ ] Architecture: `WorkspaceViewModel.Composer.cs` and `WorkspaceViewModel.Timeline.cs` have fewer lines than before, `WorkspaceViewModel.cs` has exactly 1201, no number in `tests/architecture/**` increased, `ComposerMentionTests`-adjacent collaborator is registered, and `Nx.Architecture.Tests` passes.
- [ ] The PR description records D1-D9 with the alternatives not built, the unused reserved numbers (migration `0010`, opcodes, `AuditAction`), and the follow-ups: client-visible `NotifyLevel` (D9), mention re-parse on edit, per-room `@all` policy, `mention_count` correction on recall/purge, "mentioned me" filter/inbox.
- [ ] All `Verification` commands exit `0` with `0 Warning(s), 0 Error(s)` and zero test failures.

## Verification

```pwsh
# Run sequentially — never run dotnet build/test in parallel, and target .csproj directly:
dotnet build ui/Nx.UI.ViewModels/Nx.UI.ViewModels.csproj -c Release
dotnet build ui/Nx.UI.Showcase/Nx.UI.Showcase.csproj -c Release
dotnet build app/Nx.Shell/Nx.Shell.csproj -c Release
dotnet build server/Nx.Host/Nx.Host.csproj -c Release
dotnet test tests/app/Nx.UI.Tests/Nx.UI.Tests.csproj -c Release --verbosity minimal
dotnet test tests/server/Nx.Application.Tests/Nx.Application.Tests.csproj -c Release --verbosity minimal
dotnet test tests/server/Nx.Host.Tests/Nx.Host.Tests.csproj -c Release --verbosity minimal
dotnet test tests/satellites/Nx.FCM.Tests/Nx.FCM.Tests.csproj -c Release --verbosity minimal
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
# Contracts and client SDK must be untouched; prove it:
git diff --stat origin/master -- contracts client satellites server
# Budget proof (counts of '\n'): SocketWorkspaceSession.cs must print 559
wc -l app/Nx.Shell/Services/SocketWorkspaceSession.cs ui/Nx.UI.ViewModels/Workspace/WorkspaceViewModel*.cs
```

## Out of scope

- Any new wire contract: a mentions inbox/list packet, a per-room `@all` policy setting, a client-visible `NotifyLevel` (D9), a `RoomTimelineEventKind` for mentions.
- Re-parsing mentions on edit (157 keeps original structured mentions), correcting `room_member.mention_count` on recall or retention purge (chat-domain notes it as uncorrected), notifying newly added mentions on edit.
- Server-side body/token validation (D3), changing `NotificationPolicy`, `PushPayloadBuilder`, `RoomAuthorizer.CanMentionAll` or any `server/**`/`satellites/**`/`contracts/**`/`client/**` source.
- Omnichannel (Zalo/Messenger) mentions, search-result mention rendering (163), reactions (168), oversee reads, the Blazor portal (`wasm/Nx.Web`).
- Mention chips as inline UI containers (resolved-name chip rendering), mobile-specific popup layout, a "mentioned me" room filter, and any AXAML, `Strings*.resx` key other than `ComposerMentionAllHint`.
- Any change to `Startup.cs`, `Program.cs`, `Directory.Packages.props`, `Nx.sln`, `WireProtocol.Version`, or any number in `tests/architecture/**` other than lowering a measured value.
