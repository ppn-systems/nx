# 311 — Render the connector placeholder bodies (`[call.missed]`, `[call.answered]`, `[unsupported]`) as localized system text through one pure mapper

> **Coordinator decisions (binding):**
> - Dev phase; **client only**: no wire change, no DB change, no migration, no new packet, `WireProtocol.Version` stays 1. `contracts/`, `server/`, `satellites/` (including `satellites/Nx.Connector.Zalo`), `wasm/`, `docs/`, `AGENTS.md` and `.agents/` are NOT touched. Prompt 310 owns the Zalo connector; this prompt only READS its classifier.
> - Never write the abbreviation "Org"; no `Nx` prefix on new types; no project or type name with `Admin`/`Core`; no new `partial` file on `WorkspaceViewModel` or `SocketWorkspaceSession`; never add a line-count test or pin. Executor has no Docker: run only the `Verification` commands. Never skip or weaken an existing test.
> - The mapper is keyed on "is this an external-channel room", never on a platform name (`ClientChannelKindGuardTests` forbids naming a platform in `ui/`). Do not use the words `Zalo`/`Facebook` in new `ui/` code.

> **Type:** feat
> **Scope:** `ui/Nx.UI.Core` (mapper + 3 resource strings), `ui/Nx.UI.ViewModels` (call sites), `ui/Nx.UI.Components` (one axaml style), tests. Client only.
> **Depends on:** 304 (merged: `ZaloContentClassifier` stores these tokens) and 306 (merged: `ConversationRoomItem.ExternalChannel`, `ChannelPresentationTable`).
> **Branch:** `feat/311-render-channel-placeholder-bodies`
> **Commit read:** `origin/master` at `3adae7e8`. If master moved, re-run each quoted `grep` before editing.
> **Declared paths:**
> - `ui/Nx.UI.Core/Text/MessageBodyDisplay.cs` (new)
> - `ui/Nx.UI.Core/Resources/Strings.resx`
> - `ui/Nx.UI.Core/Resources/Strings.en.resx`
> - `ui/Nx.UI.ViewModels/Timeline/TimelineEntryProjector.cs`
> - `ui/Nx.UI.ViewModels/Timeline/MessageEntryViewModel.cs`
> - `ui/Nx.UI.ViewModels/Workspace/RoomStateCache.cs`
> - `ui/Nx.UI.ViewModels/Workspace/WorkspaceViewModel.cs`
> - `ui/Nx.UI.ViewModels/Workspace/WorkspaceViewModel.RoomModals.cs`
> - `ui/Nx.UI.ViewModels/Workspace/MessageDetailsModalViewModel.cs`
> - `ui/Nx.UI.ViewModels/Workspace/ShareMessageModalViewModel.cs`
> - `ui/Nx.UI.ViewModels/Workspace/SidebarMessageSearchViewModel.cs`
> - `ui/Nx.UI.ViewModels/Workspace/RoomInChatSearchViewModel.cs`
> - `ui/Nx.UI.Components/Views/ConversationTimelineView.axaml`
> - `tests/app/Nx.UI.Tests/MessageBodyDisplayTests.cs` (new)
> - `tests/app/Nx.UI.Tests/ChannelPlaceholderBodyCallSiteTests.cs` (new)
> - `tests/architecture/Nx.Architecture.Tests/MessageBodyDisplayGuardTests.cs` (new)

## Context

Prompt 304's `ZaloContentClassifier` stores a fixed token as the message body when the provider message is a call or something Nx cannot render. Today the client shows that raw text: the timeline bubble, the room-list preview and the reply quote all print `[call.missed]`. The client must show localized, muted system text instead. There are many places that turn a `ChatMessageItem.Body` into display text, so the rule is: one pure mapper (`MessageBodyDisplay`), every display path calls it, and an architecture test fails if a display path reads `.Body` without it. The client is Avalonia with `vi-VN` default and `en-US` resources (`AGENTS.md` Clients).

## Findings

- Verified: the exact tokens are `CallMissed = "[call.missed]"`, `CallAnswered = "[call.answered]"`, `Unsupported = "[unsupported]"` (also `[sticker]`, `[link]` which are NOT in scope: sticker/link bodies are rendered by other paths) — `satellites/Nx.Connector.Zalo/Inbound/ZaloContentClassifier.cs:45-49`. The classifier is `internal` in the satellite; `ui/` must not reference it, so the client declares its own three string constants in the mapper (a `ui/` -> `satellites/` reference violates layering, `LayerDependencyTests`).
- Verified: the client already has an external-channel flag per room: `ConversationRoomItem.ExternalChannel` (`ChannelKind?`, null for internal chat) — `ui/Nx.UI.Core/Models/ConversationRoomItem.cs:31`. `ChatMessageItem` has no channel field (`ui/Nx.UI.Core/Models/ChatMessageItem.cs`), so the mapper takes the room's `ExternalChannel` as a parameter; every call site below has the room or a room lookup.
- Verified: places that turn a message body into display text (all read `ChatMessageItem.Body`):
  1. Timeline bubble text, accessible summary, reply-draft quote text, in-timeline quote snippet, copy text, mention tokenizing — `ui/Nx.UI.ViewModels/Timeline/TimelineEntryProjector.cs:182,186,199,206,216-218,287,329`, with `room` in scope (`:178-179` uses `room.RoomId`, `:329` `MessageActionPolicy.CanEdit(room, msg)`).
  2. Room-list last-message preview — `ui/Nx.UI.ViewModels/Workspace/RoomStateCache.cs:282` (`RemoveMessageLocal`, `room` in scope `:274`) and `:373` (`AppendOrReplaceMessage`, `room` in scope `:333`).
  3. Pinned banner / pinned preview — `ui/Nx.UI.ViewModels/Workspace/WorkspaceViewModel.RoomModals.cs:170,177,178` (`room` parameter); the design-time twin `ui/Nx.UI.Showcase/ShowcaseWorkspaceSession.Management.cs:392` is allow-listed (see Task 5).
  4. Share modal source preview — `ui/Nx.UI.ViewModels/Workspace/ShareMessageModalViewModel.cs:109-110` (the `rooms` list is passed to `Open`, `:95`; find the source room by `sourceMessage.RoomId`).
  5. Message details modal body — `ui/Nx.UI.ViewModels/Workspace/MessageDetailsModalViewModel.cs:71-73`; it only has `_roomTitleOf` (`:20-24`); constructed once at `ui/Nx.UI.ViewModels/Workspace/WorkspaceViewModel.cs:221` with `_cache.FindRoom`.
  6. Sidebar search result snippet — `ui/Nx.UI.ViewModels/Workspace/SidebarMessageSearchViewModel.cs:142` (`room` resolved at `:130`).
  7. In-chat search result — `ui/Nx.UI.ViewModels/Workspace/RoomInChatSearchViewModel.cs:175` (active room via `_room.ActiveRoom`, `ui/Nx.UI.ViewModels/Abstractions/IActiveRoomContext.cs:19`).
- Verified: the notification/toast path carries NO body: `_onIncomingNotificationCandidate?.Invoke(roomId, roomTitle, message.SenderName)` — `ui/Nx.UI.ViewModels/Workspace/WorkspaceViewModel.Timeline.cs:317-331`, `AppShellViewModel.OnWorkspaceIncomingMessage(scopeKey, roomId, roomTitle, senderName)` at `ui/Nx.UI.ViewModels/Shell/AppShellViewModel.cs:633` (push text-free per `AGENTS.md`). Nothing to map there; the architecture test below keeps it that way.
- Verified: `.Body` reads that are NOT display and stay raw: forward caption `WorkspaceViewModel.Timeline.cs:221`, edit draft `MessageActionsViewModel.cs:75`, URL scan `RoomSharedMediaViewModel.cs:165-167`, system-event bubble `TimelineEntryProjector.cs:128` (internal system events only), design-time search filter `ShowcaseWorkspaceSession.Management.cs:459`, wire-to-model mapping `app/Nx.Shell/Services/WorkspaceModelMapper.cs:54` and `OmnichannelModelMapper.cs:110` (these read the snapshot DTO, not `ChatMessageItem`; the model must keep the raw body so that copy/forward/search semantics stay raw), quick-reply template bodies `QuickReplySessionService.cs:170,214`.
- Verified: the timeline already has a muted italic system look for recalled messages: `<TextBlock Text="{Binding RecalledText}" IsVisible="{Binding IsRecalled}" FontStyle="Italic" FontSize="13.5" Foreground="{DynamicResource Nx.TextMuted}" />` — `ui/Nx.UI.Components/Views/ConversationTimelineView.axaml:599-603` (incoming bubble) and `:986-990` (outgoing bubble). Reuse this exact look; add no icon.
- Verified: `MessageEntryViewModel` computes `BodySpans`, `HasVisibleBodyText`, `HasCopyableText` from the body in its constructor — `ui/Nx.UI.ViewModels/Timeline/MessageEntryViewModel.cs:164-172`; the last optional ctor parameter is `bool isSharingBlocked = false` (`:98`); it is built in 3 places (projector plus 2 test sites).
- Verified: `LocalizationService.Get(key)` reads `Strings.resx`/`Strings.en.resx` per `Locale` (`ui/Nx.UI.Core/Localization/LocalizationService.cs:52-68`); tests switch with `new LocalizationService { Locale = AppLocale.English }` (`tests/app/Nx.UI.Tests/WorkspaceOverseeTests.cs:28`). `Strings.resx` already has a key `ServerAddressPlaceholder`, so the new keys must not be named `*Placeholder*` in a way that collides: use the exact names below.
- Verified: test building blocks — `ChannelRecallMenuTimelineTests.Harness.CreateAsync(message, kind, ...)` is `internal` (same test assembly), builds a `WorkspaceViewModel` with an external-channel room and exposes `Raise(message)` (push through `AppendOrReplaceMessage`) and `Entry()` — `tests/app/Nx.UI.Tests/ChannelRecallMenuTimelineTests.cs:190-240`; `SidebarMessageSearchViewModelTests` and `RoomInChatSearchViewModelTests` show the construction of both search view models; `MessageDetailsModalViewModelTests` constructs the modal directly.
- Decision (documented in the mapper's XML doc): the mapper maps ONLY when the room is an external-channel room (`externalChannel is not null`). In internal chat a member who types exactly `[call.missed]` keeps seeing exactly what they typed, because no connector ever writes these tokens into an internal room. In an external room a customer who types exactly `[unsupported]` is indistinguishable from the connector placeholder (the body is the whole signal); that residual collision is accepted and documented, and is why only whole-body exact matches map.
- Suspected: none.

## Tasks

1. **Strings.** Append to `ui/Nx.UI.Core/Resources/Strings.resx` (vi-VN default) and `Strings.en.resx`, three keys (do not touch other keys):
   - `ChannelBodyCallMissed`: vi `Cuộc gọi nhỡ`, en `Missed call`.
   - `ChannelBodyCallAnswered`: vi `Cuộc gọi`, en `Call`.
   - `ChannelBodyUnsupported`: vi `Tin nhắn chưa hỗ trợ — xem trên điện thoại`, en `Unsupported message — view it on your phone`.
   `LocalizationResxTests` already enforces vi/en parity and non-empty values; keep it green.
2. **Mapper** `ui/Nx.UI.Core/Text/MessageBodyDisplay.cs`: `public static class MessageBodyDisplay` (2-line PPN header, explicit types, no `var`), namespace `Nx.UI.Core.Text`:
   - `public const string CallMissedToken = "[call.missed]"; CallAnsweredToken = "[call.answered]"; UnsupportedToken = "[unsupported]";` (XML doc: mirror of the connector's constants, `satellites/Nx.Connector.Zalo/Inbound/ZaloContentClassifier.cs`).
   - `public static bool IsPlaceholder(string? body, ChannelKind? externalChannel)` — true only when `externalChannel is not null` and `body` equals one of the three tokens with `StringComparison.Ordinal` (whole body, exact: no trimming, no case folding, so `" [call.missed]"`, `"[Call.Missed]"` and `"hi [call.missed]"` are NOT placeholders).
   - `public static string Resolve(string? body, ChannelKind? externalChannel, LocalizationService localization)` — returns the localized string for a placeholder (via `localization.Get(...)` with the three keys above), otherwise `body ?? string.Empty` unchanged. Pure: no static state, no I/O, no logging.
   - XML-document the internal-room decision and the accepted external-room collision from `Findings`.
3. **Timeline** (`TimelineEntryProjector.cs`, `MessageEntryViewModel.cs`, `ConversationTimelineView.axaml`):
   - In the per-message loop compute once, right after the `msg.IsSystem` branch: `bool isPlaceholder = MessageBodyDisplay.IsPlaceholder(msg.Body, room.ExternalChannel); string shownBody = MessageBodyDisplay.Resolve(msg.Body, room.ExternalChannel, loc);` (`loc` is already in scope: `:127`). Use `shownBody` for the accessible summary (`:182`), `bodyForReply` (`:186`), the in-timeline quote snippet (`:216-218`, resolve the QUOTED message's body with its own call, `MessageBodyDisplay.Resolve(quoteTargetMessage.Body, room.ExternalChannel, loc)`, before the truncation) and the `MessageEntryViewModel` body argument (`:287`). When `isPlaceholder`: pass `bodySpans: []` (skip `MentionSpanResolver.Tokenize`) and pass `null` for the copy command (`:329` condition gains `|| isPlaceholder`), and pass the new ctor flag.
   - `MessageEntryViewModel`: add optional ctor parameter `bool isPlaceholderBody = false` as the LAST parameter. Add `public bool IsPlaceholderBody { get; }` and `public string PlaceholderText { get; }` (= `body` when the flag is set, else empty). When the flag is set: `HasVisibleBodyText` is false, `HasCopyableText` is false and `BodySpans` is empty. `Body` stays the mapped text.
   - `ConversationTimelineView.axaml`: next to each of the two recalled `TextBlock`s (`:599` and `:986`) add an identical `TextBlock` bound to `PlaceholderText`, `IsVisible="{Binding IsPlaceholderBody}"`, same `FontStyle="Italic"`, `FontSize="13.5"`, `Foreground="{DynamicResource Nx.TextMuted}"`. Do not touch the internal-note template (`:1114`): notes never carry these tokens.
4. **Room-list preview** (`RoomStateCache.cs`): at `:282` use `MessageBodyDisplay.Resolve(last.Body, room.ExternalChannel, loc)`; at `:373` use `MessageBodyDisplay.Resolve(message.Body, room.ExternalChannel, loc)` (the `room` local is in scope in both). The recalled branch keeps winning.
5. **Pinned banner** (`WorkspaceViewModel.RoomModals.cs`): resolve `pinnedBody` with `room.ExternalChannel` right where it is read (`:170`) so banner text and `PinnedMessagePreview` (`:177-178`) share the mapped text. The design-time Showcase session (`ShowcaseWorkspaceSession.Management.cs:392`) has no `LocalizationService` in scope (verified: no `_loc`/`LocalizationService` in `ui/Nx.UI.Showcase/ShowcaseWorkspaceSession*.cs`) and its seed data never contains these tokens; leave it unchanged and carry an allow-list entry for it in Task 9.
6. **Share modal** (`ShareMessageModalViewModel.cs`): in `Open`, find the source room in `rooms` by `sourceMessage.RoomId` and set `SourcePreviewText` from `MessageBodyDisplay.Resolve(sourceMessage.Body, <that room>?.ExternalChannel, _loc)`; the `Body` fallback to attachment file name stays.
7. **Message details modal** (`MessageDetailsModalViewModel.cs`, `WorkspaceViewModel.cs:221`): add an optional ctor parameter `Func<Guid, ChannelKind?>? externalChannelOf = null` (LAST parameter; existing 2- and 3-arg constructions in tests keep compiling); `Show` resolves the body through the mapper with `externalChannelOf?.Invoke(message.RoomId)`. In `WorkspaceViewModel.cs` pass `roomId => _cache.FindRoom(roomId)?.ExternalChannel`.
8. **Search** (`SidebarMessageSearchViewModel.cs:142`, `RoomInChatSearchViewModel.cs:175`): sidebar passes `MessageBodyDisplay.Resolve(hit.Body, room.ExternalChannel, _loc)` to `SearchSnippetBuilder.Build`; in-chat passes `MessageBodyDisplay.Resolve(hit.Body, _room.ActiveRoom?.ExternalChannel, _loc)` for the hit text. The server still matches on the raw stored body: a query `call` can match `[call.missed]` and then show "Cuộc gọi nhỡ" without a highlight; accepted (snippet builder returns the text with an empty match when the query is not found — keep that behavior, add no workaround).
9. **Tests.**
   - `tests/app/Nx.UI.Tests/MessageBodyDisplayTests.cs`: `Resolve_ExternalRoom_MapsEachToken_Vietnamese` and `..._English` (Theory over the 3 tokens; assert the exact strings from Task 1 using `new LocalizationService { Locale = AppLocale.Vietnamese/English }`), `Resolve_InternalRoom_ReturnsTypedTokenUnchanged` (externalChannel null), `Resolve_NearMisses_AreUnchanged` (Theory: `" [call.missed]"`, `"[call.missed] "`, `"[CALL.MISSED]"`, `"hi [call.missed]"`, `"[sticker]"`, `"[link]"`, `""`, `null`), `IsPlaceholder_MatchesOnlyExactTokensInExternalRooms`, `TokenConstants_MatchTheConnectorClassifier` (read `satellites/Nx.Connector.Zalo/Inbound/ZaloContentClassifier.cs` as text via the repository root and assert it contains each `public const string <Name> = "<token>";` line — this ties the client strings to the connector without referencing it).
   - `tests/app/Nx.UI.Tests/ChannelPlaceholderBodyCallSiteTests.cs`, one test per call site; each asserts the localized text IS shown and the raw token is NOT contained in the shown text, and one control per site where the same token in an internal room stays raw:
     - timeline: `Timeline_Bubble_ShowsLocalizedTextNotToken` via `ChannelRecallMenuTimelineTests.Harness` (kind `ChannelKind.ZaloPersonal`): `entry.Body`, `entry.PlaceholderText`, `entry.IsPlaceholderBody == true`, `entry.HasVisibleBodyText == false`, `entry.HasCopyableText == false`, `entry.AccessibleSummary` has no `[call.missed]`.
     - `Timeline_ReplyQuote_ShowsLocalizedTextNotToken`: a second message with `QuoteReply` to the placeholder message; `entry.QuoteSnippet` is the localized text.
     - `RoomListPreview_ShowsLocalizedTextNotToken`: `Harness.Raise(...)` then the room's `LastMessagePreview`.
     - `PinnedPreview_...`, `ShareModal_SourcePreview_...`, `MessageDetails_Body_...`, `SidebarSearchSnippet_...`, `InChatSearchHit_...`: build each directly as the existing `*Tests` files do.
     - `Notification_CandidateCarriesNoBody`: assert the `_onIncomingNotificationCandidate` callback parameters are `(Guid, string, string)` = room id, room title, sender name only (use the shell/ViewModel test pattern that already observes `OnWorkspaceIncomingMessage`; if none is reachable, assert via the architecture test in the next bullet and say so).
   - `tests/architecture/Nx.Architecture.Tests/MessageBodyDisplayGuardTests.cs` (precise, non-vacuous structural check). Scan every `*.cs` (skipping `obj`/`bin`) under `ui/Nx.UI.ViewModels`, `ui/Nx.UI.Showcase` and `app/Nx.Shell/Services`; for every source line matching `\.Body\b` (a member access, not a declaration), the line must satisfy ONE of: (a) it contains `MessageBodyDisplay.` ; or (b) it matches an entry of the explicit allow-list `(relative file, exact line substring, reason)` of the non-display reads from `Findings` (forward caption, edit draft, URL scan, system-event bubble, design-time search filter, the design-time pin preview `ShowcaseWorkspaceSession.Management.cs:392`, the two wire mappers, quick replies, `MessageDetails.Body` property self-assignment, `MentionSpanResolver` tokenizer input, the `msg.Body` argument to `MessageBodyDisplay.IsPlaceholder` is covered by (a)). Tests: `EveryBodyRead_GoesThroughTheMapper_OrIsAllowListed` (offenders listed in the failure message), `AllowList_EntriesAreLive` (each file exists and still contains its substring, so a stale entry fails), `Scanner_FlagsAnUnmappedBodyRead` (run the same line classifier on a synthetic `string s = msg.Body;` and assert it is flagged, and on `MessageBodyDisplay.Resolve(msg.Body, ...)` and assert it is not — proves the check is not vacuous), `RawTokens_AppearOnlyInTheMapper` (the three token literals occur in exactly one file under `ui/` and `app/`: `ui/Nx.UI.Core/Text/MessageBodyDisplay.cs`, plus the new tests are outside the scanned roots), `ToastAndPushPaths_TakeNoBody` (the `Action<Guid, string, string>`-shaped `_onIncomingNotificationCandidate` declaration in `ui/Nx.UI.ViewModels/Workspace/WorkspaceViewModel.cs` and the `OnWorkspaceIncomingMessage` signature in `AppShellViewModel.cs` contain no `body`/`Body`/`text` parameter) and `DisplaySites_CallTheMapper` (each of `TimelineEntryProjector.cs`, `RoomStateCache.cs`, `WorkspaceViewModel.RoomModals.cs`, `ShareMessageModalViewModel.cs`, `MessageDetailsModalViewModel.cs`, `SidebarMessageSearchViewModel.cs`, `RoomInChatSearchViewModel.cs` contains `MessageBodyDisplay.Resolve(`). No line-count assertions anywhere.

## Constraints

- `avalonia-client`, `csharp-aot`, `testing`, `do-not-do`, `review-gates`: 2-line PPN Systems Apache-2.0 header on new files, explicit types (no `var`), `this.` on instance members, no `Nx`/`Nalix` type prefixes, Native AOT/trim-safe (no reflection in product code; the existing tests may use reflection), `.resx` localization only (no string literals for user-facing text), warnings as errors.
- Most plausible wrong fix 1: rewrite the body inside `WorkspaceModelMapper`/`OmnichannelModelMapper` at ingress. Wrong: it destroys the raw body that copy, forward, edit and search use, and the mapper would run before the room is known. Map at display time only.
- Most plausible wrong fix 2: add a new field or a new packet for "is placeholder" or change the connector/server. Wrong: out of scope; the exact body match is the contract (`ZaloContentClassifier.cs:45-49`).
- Most plausible wrong fix 3: switch on `ChannelKind.ZaloPersonal` in the client. Forbidden by `ClientChannelKindGuardTests`; the mapper only asks `externalChannel is not null`.
- Do not trim, case-fold or `Contains`-match the body; do not add icons; do not change the notification/toast path (it already carries no body).
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue, not an ad-hoc change.

## Definition of done

- [ ] `MessageBodyDisplay.Resolve("[call.missed]", ChannelKind.ZaloPersonal, <vi loc>)` returns exactly `Cuộc gọi nhỡ` and with an English `LocalizationService` returns `Missed call`; `[call.answered]` returns `Cuộc gọi` / `Call`; `[unsupported]` returns `Tin nhắn chưa hỗ trợ — xem trên điện thoại` / `Unsupported message — view it on your phone` (`MessageBodyDisplayTests`).
- [ ] `Resolve("[call.missed]", null, loc)` returns `[call.missed]` unchanged and every near-miss in `Resolve_NearMisses_AreUnchanged` is returned unchanged.
- [ ] A `[call.missed]` message in an external room: the `MessageEntryViewModel` has `IsPlaceholderBody == true`, `PlaceholderText == "Cuộc gọi nhỡ"`, `HasVisibleBodyText == false`, `HasCopyableText == false`, empty `BodySpans`, and the quote snippet of a reply to it, the room `LastMessagePreview`, the pinned preview, the share-modal `SourcePreviewText`, `MessageDetails.Body`, the sidebar search snippet text and the in-chat search hit text each equal the localized text and none contains `[call.missed]` (`ChannelPlaceholderBodyCallSiteTests`, one test per site).
- [ ] The two bubble templates in `ConversationTimelineView.axaml` each show `PlaceholderText` italic in `Nx.TextMuted` at `FontSize="13.5"`, hidden unless `IsPlaceholderBody`.
- [ ] `MessageBodyDisplayGuardTests` passes, including `Scanner_FlagsAnUnmappedBodyRead` (proves it fails on an unmapped read) and `AllowList_EntriesAreLive`.
- [ ] `git diff --stat origin/master` shows no change under `contracts/`, `server/`, `satellites/`, `wasm/`, `docs/`, and `WireProtocol.Version` is still `1`.
- [ ] All `Verification` commands exit `0` with `0 Warning(s), 0 Error(s)`.

## Verification

```pwsh
# Run sequentially — never run dotnet build/test in parallel, and target .csproj directly:
dotnet build ui/Nx.UI.Core/Nx.UI.Core.csproj -c Release
dotnet build ui/Nx.UI.ViewModels/Nx.UI.ViewModels.csproj -c Release
dotnet build ui/Nx.UI.Components/Nx.UI.Components.csproj -c Release
dotnet build ui/Nx.UI.Showcase/Nx.UI.Showcase.csproj -c Release
dotnet build app/Nx.Shell/Nx.Shell.csproj -c Release
dotnet test tests/app/Nx.UI.Tests/Nx.UI.Tests.csproj -c Release --verbosity minimal
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
```

## Out of scope

- The Zalo connector, the classifier, the server, contracts and wire manifest (prompt 310 owns the connector).
- `[sticker]` and `[link]` bodies (rendered by other paths), call duration or direction details, new icons, and any server-side localization of placeholder text.
- Admin portal (`wasm/`), push/FCM text (stays body-free), editing or forwarding a placeholder message (raw body stays).
