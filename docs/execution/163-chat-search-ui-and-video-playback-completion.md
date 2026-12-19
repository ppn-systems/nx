# 163 — Complete chat search (prefix, paging, all-chats, jump) and video open/play

> **Coordinator decisions (binding):**
> - **D1 = yes:** all-chats search in v1, using `RoomId == Guid.Empty`, with the membership join and `organization_id` scope in every query.
> - **D2 = download, then open in the OS default player** through Avalonia `ILauncher`.
>   - No new package.
>   - LibVLC, native players and posters are deferred.
>   - Mobile falls back to the Save dialog.
> - **D3 = plaintext temp copies** go in a per-scope temp folder that is swept on app start and sign-out.
>   - Only these ephemeral plaintext copies are deleted.
>   - Sign-out must NOT delete any other local data (the cache, the SQLite store, keys).
> - **Size limits:** the 50 MB cap stays; there is no video-specific cap and no mkv.
> - **Architecture budgets:** no new partials on pinned types, and never raise `tests/architecture/**` budgets. Open a blocker issue instead.
> - **Wire contracts:** may change in dev; update the golden manifests in the same PR. `WireProtocol.Version` stays 1.
> - **Merging:** merge origin/master often and never rebase; prompts 157, 160 and 162 are in flight.


> **Coordinator decisions (binding unless the owner overrides):**
> - **D1 (owner decision, recommended = yes):** "All chats" search is delivered by extending the existing `SearchRoomMessages` packet (`RoomId == Guid.Empty` means every room the caller is a member of). No new opcode. If the owner says no, drop tasks 4 and 8 and the "All chats" tests.
> - **D2 (owner decision, recommended = OS player):** Video playback in v1 is "download to a per-scope temp file, then open it in the OS default player" through Avalonia's `ILauncher`. No native media library is added. In-app playback and poster/thumbnail extraction are deferred (see Findings, Media library evaluation).
> - **D3 (owner decision, recommended = temp file with sweep):** Opening in the OS player needs a plaintext copy of the video on disk (the `MediaDiskCache` copy is encrypted). The copy lives in a per-scope temp folder and is deleted on app start and on sign-out. Say so in the PR body.
> - **Architecture budgets:** `WorkspaceViewModel*` and `SocketWorkspaceSession*` are pinned by `tests/architecture/**`. Do NOT add a new partial to either, and do NOT raise any numeric budget. Edits to an existing pinned file must be net-zero lines or negative. New client logic goes into new collaborator classes. `tests/architecture/**` may be edited only to register new collaborator file names.
> - **Parallel prompts:** 157 (edit/recall) and 160 (oversee) are in flight and edit `server/Nx.Handlers/Chat/*`, `server/Nx.Application/Chat/ChatRoomService.cs`, `server/Nx.Abstractions/Chat/IChatRoomService.cs`, `ChatOpCode.cs`, both wire manifests and `tests/architecture/**`. Merge `origin/master` into the branch before the first commit and again before the final push; never rebase; on a conflict in a shared file keep both sides.
> - **Numbers:** this prompt adds no opcode and expects no migration. If one turns out to be needed, take the next free number at merge time, never a number reserved in advance.

> **Type:** feat
> **Scope:** `shared: chat search + video` (`contracts/chat`, `server/chat`, `client/socket`, `app/shell`, `ui/viewmodels`, `ui/components`)
> **Depends on:** none to start. Declared overlap with 157 and 160 (see above).
> **Declared paths:**
> - `contracts/Nx.Contracts.Chat/C2S/SearchRoomMessages.cs`
> - `contracts/Nx.Contracts.Common/WireProtocol.cs` (only if `review-gates` requires a bump for a field addition)
> - `tests/contracts/Nx.Contracts.Tests/wire-dto-manifest.v1.txt`
> - `tests/contracts/Nx.Contracts.Tests/ChatSearchContractTests.cs` (new)
> - `server/Nx.Domain/Chat/ChatDomainPolicy.cs`
> - `server/Nx.Abstractions/Chat/IRoomPreferenceService.cs`
> - `server/Nx.Abstractions/Chat/IRoomManagementService.cs`
> - `server/Nx.Abstractions/Persistence/Chat/IMessageSearchStore.cs`
> - `server/Nx.Application/Chat/RoomPreferenceService.cs`
> - `server/Nx.Application/Chat/ChatRoomService.cs` (forwarding line only)
> - `server/Nx.Infrastructure/Persistence/Chat/ChatSql.cs` (only the `SearchRoomMessages` constant; add `ChatSql.SearchMessagesAllRooms` next to it)
> - `server/Nx.Infrastructure/Persistence/Chat/PostgresMessageSearchStore.cs`
> - `server/Nx.Handlers/Chat/ChatHandlers.Management.cs` (only `HandleSearchRoomMessagesAsync`)
> - `tests/server/Nx.Server.TestDoubles/InMemoryChatStore.Management.cs`
> - `tests/server/Nx.Application.Tests/ChatSearchStoreIntegrationTests.cs` (new)
> - `tests/server/Nx.Application.Tests/ChatSearchServiceTests.cs` (new)
> - `tests/server/Nx.Host.Tests/ChatWebSocketIntegrationTests.cs` (one new test)
> - `client/Nx.Socket/Session/SocketSession.ChatManagement.cs`
> - `client/Nx.Socket/Abstractions/IRoomManagementSocketClient.cs`
> - `app/Nx.Shell/Services/RoomManagementSessionService.cs`
> - `app/Nx.Shell/Services/SocketWorkspaceSession.Management.cs` (net-zero lines)
> - `app/Nx.Shell/Services/VideoPlaybackService.cs` (new)
> - `app/Nx.Shell/Platform/DesktopFilePickerService.cs` (video content-type mapping and size pre-check only)
> - `app/Nx.Shell/ShellApplication.cs` (compose the new service; one line)
> - `ui/Nx.UI.Core/Abstractions/IRoomManagementWorkspaceSession.cs`
> - `ui/Nx.UI.Core/Abstractions/IVideoPlaybackService.cs` (new)
> - `ui/Nx.UI.Core/Models/ChatAttachmentPreview.cs` (add `IsVideo`)
> - `ui/Nx.UI.Core/Localization/LocalizationService.Strings.cs`, `ui/Nx.UI.Core/Resources/Strings.resx`, `ui/Nx.UI.Core/Resources/Strings.en.resx` (shared localization: append-only, keep both sides on conflict)
> - `ui/Nx.UI.Showcase/ShowcaseWorkspaceSession.Management.cs`
> - `ui/Nx.UI.ViewModels/Workspace/RoomInChatSearchViewModel.cs`
> - `ui/Nx.UI.ViewModels/Workspace/RoomSearchHitViewModel.cs`
> - `ui/Nx.UI.ViewModels/Workspace/MessageJumpCoordinator.cs` (new collaborator)
> - `ui/Nx.UI.ViewModels/Timeline/MessageEntryViewModel.cs` (video primary action only)
> - `ui/Nx.UI.Components/Views/ConversationDetailsView.axaml` (search sub-pane block only)
> - `ui/Nx.UI.Components/Controls/AttachmentPreviewControl.axaml` (video card only)
> - `tests/app/Nx.UI.Tests/RoomInChatSearchViewModelTests.cs`
> - `tests/app/Nx.UI.Tests/HeadlessChatSearchFlowTests.cs` (new)
> - `tests/app/Nx.UI.Tests/VideoAttachmentTests.cs` (new)
> - `tests/architecture/Nx.Architecture.Tests/WorkspaceViewModelStructureTests.cs` (collaborator file-name list only)
> - `.agents/skills/chat-domain/reference/search-retention-oversee.md` (document the final semantics)

## Context

AGENTS.md puts "search" (with unaccented Vietnamese search as a first-class requirement) and "files/images/video" in v1. A full audit of `origin/master` shows most of the plumbing exists: a room-scoped FTS handler, an `nx_vi` text-search configuration with `unaccent`, an in-chat search sub-pane, presigned S3 upload/download, and a 50 MB attachment cap. What is missing is the user-visible completion: the search is exact-lexeme only (typing `nguy` does not find `nguyen`), cannot page, cannot search across rooms, drops the room sequence needed to jump, and has no isolation or Vietnamese tests at the service/store level. Video can be uploaded and downloaded but is rendered as a generic file card whose click opens a Save dialog; nothing plays. This prompt closes only those gaps. Tenancy rules apply: every query is scoped by `organization_id` with forced RLS and by room membership (`identity-and-deployment`, `chat-domain`).

## Findings

### Search: verified present (do NOT rebuild)

- Verified: wire packet `SearchRoomMessages` (RoomId, Query, SenderMemberId, FromUnixMs, ToUnixMs, Limit) and `SearchRoomMessagesReply` (Status, RoomId, `MessageWire[]`) exist — `contracts/Nx.Contracts.Chat/C2S/SearchRoomMessages.cs`, `contracts/Nx.Contracts.Chat/S2C/SearchRoomMessagesReply.cs`.
- Verified: handler opcode `0x2052` validates timestamps and delegates — `server/Nx.Handlers/Chat/ChatHandlers.Management.cs:234-272`.
- Verified: service enforces query length 200, caller membership via `CallerRoomAccessGuard.RequireRoomMemberAsync`, limit clamp 1..100 (default 50) — `server/Nx.Application/Chat/RoomPreferenceService.cs:180-225`, `server/Nx.Domain/Chat/ChatDomainPolicy.cs:34,64,67`.
- Verified: SQL joins `room_member` (`rm.member_id = $3`), filters `organization_id = $1`, `recalled_at IS NULL`, `seq > rm.cleared_before_seq`, non-expired, and matches `m.search_tsv @@ plainto_tsquery('nx_vi', $4)` OR an unaccented `LIKE` on the attachment file name — `server/Nx.Infrastructure/Persistence/Chat/ChatSql.cs:452-470`. The store opens an `OrganizationDbSession` (forced RLS) — `PostgresMessageSearchStore.cs:41-47`.
- Verified: schema has `CREATE EXTENSION unaccent`, text-search config `nx_vi` (simple + unaccent), `nx_unaccent()`, generated column `message.search_tsv` and `ix_message_fts` GIN index — `server/Nx.Infrastructure/Migrations/Scripts/0001_baseline.sql:12-28,320-321,350-351`.
- Verified: client chain exists end to end: `SocketSession.SearchRoomMessagesAsync` (`client/Nx.Socket/Session/SocketSession.ChatManagement.cs:179`), `RoomManagementSessionService.SearchRoomMessagesAsync` (`app/Nx.Shell/Services/RoomManagementSessionService.cs:118`, hard-codes `limit: 50`), `RoomInChatSearchViewModel` + `RoomSearchHitViewModel` (`ui/Nx.UI.ViewModels/Workspace/`), AXAML sub-pane "9. Search in Chat" (`ui/Nx.UI.Components/Views/ConversationDetailsView.axaml:1357-1390`). Sidebar `SearchQuery` filters room titles only (`WorkspaceViewModel.Sidebar.cs:101`, `ConversationSidebarFilter`, `VietnameseTextFolder.Fold`).
- Verified existing tests: cleared/expired exclusion (`tests/server/Nx.Application.Tests/ChatReadVisibilityStoreIntegrationTests.cs:252`), expiry boundary (`StorageAndManagementTests.cs:601`), 200-char cap (`InputCapsServiceTests.cs:166`), out-of-range timestamps (`tests/server/Nx.Host.Tests/ChatWebSocketIntegrationTests.cs:440`), one raw FTS probe `'nguyen van dat'` (`PostgresChatStoreIntegrationTests.cs:185-196`), and ViewModel mapping/jump tests (`tests/app/Nx.UI.Tests/RoomInChatSearchViewModelTests.cs`).

### Search: verified gaps

- G1 (no prefix match): `plainto_tsquery` yields whole-lexeme AND terms, so a half-typed word (`nguy`, `chao`) finds nothing; search-as-you-type returns empty until the word is complete — `ChatSql.cs:464`.
- G2 (no paging): the request has no cursor, the reply no "more" signal, and the client hard-codes `limit: 50` — `SearchRoomMessages.cs`, `RoomManagementSessionService.cs:127-135`, `IWorkspaceSession.SearchRoomMessagesAsync` takes no cursor (`ui/Nx.UI.Core/Abstractions/IRoomManagementWorkspaceSession.cs:61`). `RoomInChatSearchViewModel` has no "load more".
- G3 (no all-chats search): the store, handler and VM are room-scoped only; the sidebar box filters conversation titles, not message text.
- G4 (jump loses the sequence): `RoomSearchHitViewModel` keeps only `MessageId`; `ChatMessageItem.RoomSeq` is dropped (`RoomSearchHitViewModel.cs`), and `WorkspaceViewModel.JumpToMessage(Guid)` only scans `TimelineEntries` already built (`WorkspaceViewModel.Timeline.cs:253-272`); a hit outside the timeline silently does nothing. A hit in another room is impossible to open.
- G5 (no service/store isolation or Vietnamese tests): no test asserts that org B cannot find org A messages, that a non-member gets `OpStatus.NotFound`/`Forbidden` and zero rows, or that `Đ/đ`, tone marks, NFC vs NFD input and mixed case match through `SearchRoomMessagesAsync`. Only the raw FTS probe above exists.
- G6 (no headless search-flow test): `grep` over `tests/app/Nx.UI.Tests` finds no headless view test that types in the search box, presses search and clicks a hit.

### Search: suspected (confirm before relying)

- S1: whether the client can already hold every message of the active room (offline-first sync) or only a recent window. Check: read `RoomStateCache`/`SyncRoom` limit in `client/Nx.Socket/Session/SocketSession.Chat.cs:228` area and `app/Nx.Shell/Services/SocketWorkspaceSession.cs`. `GetRoomHistoryAsync` exists on the socket client (`client/Nx.Socket/Session/SocketSession.Chat.cs:228`, `IChatSocketClient.cs:72`) but `grep -rn GetRoomHistoryAsync app ui` finds no caller, so there is no UI path that loads older history. If the local cache is a full mirror, jump works for every synced message and Task 7 only needs the cross-room switch; if not, Task 7 must also load the window around the hit's `RoomSeq`. The Definition of Done covers both outcomes.
- S2: whether PostgreSQL's `unaccent.rules` folds `đ`/`Đ` to `d`/`D` and removes standalone combining marks (U+0300..U+036F) on the CI image used by `PostgresTestDatabase`. Check: the integration test in Task 3 asserts both. If NFD input fails, normalize the query to NFC in `RoomPreferenceService` (`string.Normalize(NormalizationForm.FormC)`; confirm it works under the server's `InvariantGlobalization` setting), otherwise strip `[\u0300-\u036f]` with `regexp_replace` in SQL. Never add a client-only workaround.

### Video: verified

- Verified present: send. The general picker has no type filter, so a video can be chosen (`app/Nx.Shell/Platform/DesktopFilePickerService.cs:122-128`); upload uses the presigned ticket flow (`app/Nx.Shell/Services/WorkspaceObjectTransferService.cs:40-62`); `StorageDomainPolicy.IsInlineSafeContentType` already allows `video/mp4|webm|quicktime` and has tests (`server/Nx.Domain/Storage/StorageDomainPolicy.cs:117-122`, `tests/server/Nx.Application.Tests/StorageUploadBindingTests.cs:143-145`).
- Verified present: size limit. One cap for every chat attachment, 50 MB (`StorageDomainPolicy.MaxChatAttachmentBytes`, `:20`, enforced in `TryValidateUploadRequest`, `:48-56`). There is no video-specific cap and no client pre-check: `grep -rn MaxChatAttachment app ui client` finds nothing, and the picker reads the whole file into `byte[]` before the server can reject it (`PickedMediaFile.Data`).
- Verified present: download goes through presigned S3: `WorkspaceObjectTransferService.DownloadBytesAsync` requests a ticket over the socket (`RequestObjectDownload`, opcode in `StorageOpCode`) and fetches via `SidecarStorageHttpClient`, with presigner serving only inline-safe types inline (`satellites/Nx.Sidecar/Storage/AwsS3ObjectUrlPresigner.cs:100-102`). Bytes land fully in memory (<= 50 MB).
- V1 (gap, no play): a video attachment has `IsImage == false` (`ui/Nx.UI.Core/Models/ChatAttachmentPreview.cs:46-47`), so it renders as the stacked-document placeholder card (`ui/Nx.UI.Components/Controls/AttachmentPreviewControl.axaml:25-45`) with a "VID" badge only in the file-type badge (`FileTypeBadgeControl.axaml.cs:87-91`). A click runs `PrimaryAttachmentCardAction` which opens the folder or a Save dialog (`MessageEntryViewModel.cs:447-465`). Nothing plays, on any platform.
- V2 (gap, no poster): there is no thumbnail/poster for video (only image bytes are hydrated: `MessageMediaHydrator.cs:56`, `ThumbnailDecoder`).
- V3 (gap, mobile open): "open" is `Process.Start` of explorer/open/xdg-open (`DesktopFilePickerService.cs:305-340`), desktop-only; Android and iOS heads (`app/Nx.Android`, `app/Nx.iOS`) have no open-file path and no media package.
- V4 (gap, no tests): no UI test covers a `video/*` attachment.

### Media library evaluation (decision D2)

| Option | Win/mac | Android/iOS | Native AOT / trimming | Cost | Verdict |
|:--|:--|:--|:--|:--|:--|
| Avalonia `ILauncher.LaunchFileAsync` to the OS default player | yes | yes (Android needs a content/FileProvider URI; iOS uses the document interaction/QuickLook route) | yes, no new dependency | tiny | **Recommended for v1** |
| LibVLCSharp.Avalonia | yes | yes (separate native packs) | P/Invoke to bundled libvlc; large per-RID native payload, LGPL redistribution, AOT needs verification per head | large | defer |
| FFmpeg-based wrappers (e.g. FFmpeg.AutoGen + custom surface) | desktop only in practice | no maintained Avalonia mobile story | reflection-free but needs shipped FFmpeg binaries and licence review | large | reject for v1 |
| Platform native players hosted through `NativeControlHost` (AVPlayer, ExoPlayer, WMF/MediaFoundation) | per-head code | per-head code | AOT-safe but 4 separate implementations | very large | defer |

Poster frames need a decoder, so they are deferred together with in-app playback. The v1 video card shows a play glyph, file name and size.

## Tasks

1. **Contract (G2, G3).** In `SearchRoomMessages.cs` add `BeforeUnixMs` (`long`, 0 = none) and `BeforeMessageId` (`Guid`, empty = none) as the next `[SerializeOrder]` values (6, 7). Doc comments: `RoomId == Guid.Empty` searches every room the caller belongs to (D1); the pair is a keyset cursor on `(created_at, id)` ordered newest first. Add `tests/contracts/Nx.Contracts.Tests/ChatSearchContractTests.cs` (round-trip of the new fields through the generated formatter, defaults `0`/`Guid.Empty`). Update `wire-dto-manifest.v1.txt` (keep both sides if 157/160 touched it). Read `.agents/skills/review-gates/SKILL.md` "Protocol version rules": bump `WireProtocol.Version` only if it requires a bump for an additive field; otherwise leave it at `1` and say so in the PR. No new opcode, no new reply type (the reply already carries `RoomId` and `RoomSeq` per message; the client treats `Messages.Length == requested limit` as "more").
2. **Server query (G1, G2, G3).** In `ChatSql.cs` replace the body predicate of `SearchRoomMessages` with a prefix-aware tsquery and add the keyset predicate; add `SearchMessagesAllRooms`. Requirements:
   - Prefix query built in SQL from `$4`: split on whitespace, drop every character that is not a letter or digit with `regexp_replace(token, '[^[:alnum:]]', '', 'g')`, drop empty tokens, append `:*` to each token, join with `&`, pass to `to_tsquery('nx_vi', ...)`. A query with no usable token matches nothing (return zero rows, never all rows) unless the trimmed query is empty (then keep today's "all messages" behaviour for the in-room case only). Never concatenate user text into the statement: it stays a parameter (`do-not-do`, `csharp-aot`).
   - Keyset: `AND ($9::timestamptz IS NULL OR (date_trunc('milliseconds', m.created_at), m.id) < ($9, $10))` with `ORDER BY date_trunc('milliseconds', m.created_at) DESC, m.id DESC` (the wire cursor is milliseconds; comparing at microsecond precision would skip or repeat rows).
   - `SearchMessagesAllRooms`: same SELECT list and visibility predicates (`organization_id = $1`, member join on `rm.member_id = $2`, `rm.is_hidden`/cleared/expired/recalled rules exactly as the room query, `kind = user`), no `room_id` filter, body FTS only (the unindexed file-name `LIKE` stays room-scoped so a cross-room scan cannot degrade; document this in the skill reference). `LIMIT` clamped to `ChatDomainPolicy.MaxSearchLimit`.
   - Add a `SqlConstants` prepare/lint entry if `tests/server/Nx.Application.Tests/SqlEnumLiteralLintTests.cs` or the prepare smoke test enumerates `ChatSql` constants (check; no enum numeric literals).
   - No migration expected: the existing GIN index serves prefix `:*`. If `EXPLAIN` in the integration test shows a sequential scan on a seeded 10k-row table that a one-line index would fix, create it as the next free `NNNN_*.sql` at merge time and say so in the PR.
3. **Server service/store/handler.** `IMessageSearchStore`: add `BeforeCursor` (`DateTimeOffset?` + `MessageId?`, a small `readonly record struct SearchCursor`) and `SearchMessagesAllRoomsAsync`. `RoomPreferenceService.SearchRoomMessagesAsync` (+ `IRoomPreferenceService`, `IRoomManagementService`, `ChatRoomService` forwarding): `roomId.IsEmpty` routes to the all-rooms path with NO room guard but with `context.MemberId` and `context.OrganizationId` passed to the store (membership comes from the SQL join); non-empty keeps `RequireRoomMemberAsync`. Keep query length/limit rules. In `HandleSearchRoomMessagesAsync` map `BeforeUnixMs` through `WireTimestamp.TryFromOptionalUnixMs` (invalid -> `OpStatus.Invalid`, connection stays usable). Update `InMemoryChatStore.Management.cs` to mirror prefix + cursor + all-rooms behaviour so service tests are meaningful.
4. **Server tests (G5).** Create `ChatSearchStoreIntegrationTests` (real PostgreSQL via `PostgresTestDatabase`, pattern of `ChatReadVisibilityStoreIntegrationTests`) and `ChatSearchServiceTests` (in-memory doubles). Required test names:
   - `Search_OrgBMember_CannotFindOrgAMessages_InRoomAndAllRooms` (same query text and a seeded identical body in both orgs; asserts zero org A rows for the org B caller, both scopes; also a direct `OrganizationDbSession` for org B returns no org A row).
   - `Search_NonMember_OfPrivateRoom_GetsNoRowsAndNotFoundStatus` (service) and `SearchAllRooms_ReturnsOnlyRoomsWhereCallerIsMember`.
   - `Search_AfterLeavingRoom_AllRoomsExcludesThatRoom`.
   - `Search_UnaccentedQuery_MatchesAccentedBody` (`nguyen van dat` finds `Nguyễn Văn Đạt`), `Search_AccentedQuery_MatchesUnaccentedBody`, `Search_DStroke_MatchesD` (`dat` finds `Đạt`, `đạt` finds `Dat`), `Search_MixedCase_Matches`, `Search_NfdInput_MatchesNfcBody`, `Search_ToneMarkVariants_MatchSameSyllable` (`hòa` vs `hoà` vs `hoa`).
   - `Search_Prefix_FindsPartialWord` (`nguy`, `chao`), `Search_PunctuationOnlyQuery_ReturnsEmpty`, `Search_TsqueryMetaCharacters_DoNotThrow` (`a & b`, `'`, `:*`, `!`, `(`, `\`).
   - `Search_KeysetPaging_ReturnsEveryRowOnce_NoDuplicatesOrGaps` (seed 120 matches with colliding millisecond timestamps, page by 50), `Search_ClearedAndExpired_StillHiddenInAllRooms`, `Search_RecalledMessage_NeverReturned`.
   - Host test (one, in `ChatWebSocketIntegrationTests`): `SearchRoomMessages_AllRooms_OverWebSocket_ReturnsOnlyMemberRooms`.
5. **Client socket and session (G2, G3, G4).** `SocketSession.SearchRoomMessagesAsync` and `IRoomManagementSocketClient`: add `long beforeUnixMs = 0, Guid beforeMessageId = default`. `RoomManagementSessionService.SearchRoomMessagesAsync`: accept a `limit` and a cursor, return `(items)` mapped via `WorkspaceModelMapper.MapMessage` (it already sets `RoomSeq` and `RoomId`); remove the hard-coded 50. Change `IRoomManagementWorkspaceSession.SearchRoomMessagesAsync` to take a `MessageSearchCursor?` (new small record in `Nx.UI.Core/Models`, declared in the same interface file or a new file under the declared `Models` folder if needed - list it in the PR) and update `SocketWorkspaceSession.Management.cs` (net-zero lines) and `ShowcaseWorkspaceSession.Management.cs`. Update the existing mock-based tests for the new signature.
6. **Search view-model (G1-G4).** Extend `RoomInChatSearchViewModel` (already a registered collaborator, no new `WorkspaceViewModel` property): `Scope` (`ThisChat`/`AllChats`, default `ThisChat`), `CanLoadMore`, `LoadMoreCommand` (cursor = last hit's `CreatedAtUtc` + `MessageId`; page size 30), `IsSearching`, `HasNoResults` (true only after a completed search with zero hits), debounce-free explicit search (Enter/button) plus min length 2 after trim, trimming and a `Query` over 200 chars is cut client-side. Results across rooms show the room title (resolve from the room cache through `IActiveRoomContext`/the existing room lookup; add the lookup to the constructor only if no existing member provides it). `RoomSearchHitViewModel` gains `RoomId`, `RoomSeq`, `RoomTitle`, and its jump callback becomes `Action<Guid roomId, Guid messageId, long roomSeq>`. Re-running a search or `Reset()` cancels an in-flight one (stale results must never overwrite newer ones; test it). Add localized strings (`SearchScopeThisChat`, `SearchScopeAllChats`, `SearchNoResults`, `SearchLoadMore`, `SearchMinLengthHint`) to both `Strings.resx` (vi-VN) and `Strings.en.resx` plus the typed accessors. Vietnamese is the default language.
7. **Jump coordinator (G4).** New `ui/Nx.UI.ViewModels/Workspace/MessageJumpCoordinator.cs` (add its file name to the collaborator list in `WorkspaceViewModelStructureTests`, nothing else there; it must not reference `WorkspaceViewModel`, `RoomStateCache`, `IUIDispatcher` or `Task.Run`, see `s_forbiddenInCollaborators`). Behaviour: given `(roomId, messageId, roomSeq)` -> ask a delegate to select the room when it is not active -> ask a delegate to locate the entry and highlight/scroll (existing `JumpToMessage` logic) -> if not found, and S1 shows the cache is a window, request the window around `roomSeq` through the existing socket history call (`GetRoomHistoryAsync`, `BeforeRoomSeq = roomSeq + 20`, limit 40) via a new member on an existing session interface implemented by `RoomManagementSessionService` (not by a new `SocketWorkspaceSession` partial), merge into the cache, rebuild, then highlight. If still not found (message cleared/expired since the search) surface the localized `SearchMessageUnavailable` toast and do nothing else. Wire it with one delegate in `WorkspaceViewModel.cs` replacing the current `this.JumpToMessage` argument for `InChatSearch` (net-zero lines; run `Nx.Architecture.Tests` before and after, and if a budget would be exceeded, STOP and open a blocker issue instead of raising it).
8. **Search UI (G3, G6).** In `ConversationDetailsView.axaml` (block "9. Search in Chat Sub-Pane" only): scope toggle (two `RadioButton`s bound to `InChatSearch.Scope`), Enter key triggers the search (`KeyBinding` on the `TextBox`), hint/no-results/searching states, hit row shows room title (all-chats), sender, time and snippet, "Load more" button bound to `LoadMoreCommand` and `CanLoadMore`. Keep compiled bindings (`x:DataType`) and Vietnamese IME-safe text input (no per-keystroke search). With D1 = yes also expose "search all chats" from the conversation-list search box by an "All chats" action that opens the details sub-pane with `Scope = AllChats` only if that needs no edit outside the declared paths; otherwise leave the entry point as the details pane and say so in the PR.
9. **Headless search-flow tests (G6).** `HeadlessWorkspaceViewTests`-style (`[Collection("Headless")]`, `SharedHeadlessSession`, showcase shell, `FakeTimeProvider`) in the new `HeadlessChatSearchFlowTests`:
   - `SearchPane_TypeUnaccentedQuery_ShowsAccentedHit_AndClickJumpsAndHighlights` (seed an accented message, open the pane, type unaccented text into the real `TextBox`, press Enter, assert the hit row text, click it, assert the entry `IsHighlighted` and `ScrollToEntryRequested` fired).
   - `SearchPane_AllChatsScope_ShowsRoomTitle_AndClickSelectsThatRoom`.
   - `SearchPane_LoadMore_AppendsNextPage_AndHidesButtonWhenShortPage`.
   - `SearchPane_NoResults_ShowsLocalizedEmptyState`.
   - `SearchPane_StaleResponse_DoesNotOverwriteNewerSearch`.
   - Plain unit tests added to `RoomInChatSearchViewModelTests`: min length, scope switch clears results, cursor passed to the session equals the last hit, jump callback receives `(RoomId, MessageId, RoomSeq)`.
10. **Video open (V1, V3, V4), per D2/D3.** New `IVideoPlaybackService` in `Nx.UI.Core/Abstractions` (`Task<bool> OpenAsync(Guid objectId, string fileName, byte[] bytes, CancellationToken ct)`), implemented by `app/Nx.Shell/Services/VideoPlaybackService.cs`: writes the bytes to `<scope temp dir>/video-open/<guid>/<sanitized file name>` (reuse the filename sanitizer from the picker; strip path separators), calls `TopLevel.Launcher.LaunchFileAsync(IStorageFile)` obtained from `TopLevel.StorageProvider.TryGetFileFromPathAsync` (confirm the exact Avalonia 12.1.x `ILauncher` API in the package before coding; on a platform where the launcher reports unsupported, fall back to the existing Save dialog), and deletes the folder on `ShellApplication` start and on sign-out through the existing scope-cleanup hook (find it with `grep -rn "PurgeScope\|SignOut" app/Nx.Shell`; one added line). `ChatAttachmentPreview.Create` sets `IsVideo` for `video/*` and `.mp4|.mov|.webm|.mkv` file names; the preview card for video shows a play glyph, name and size instead of the document placeholder; `MessageEntryViewModel.PrimaryAttachmentCardAction` for video downloads via the existing `DownloadObjectBytesAsync` (presigned S3 ticket, already cached by `MediaDiskCache`) and then calls `IVideoPlaybackService`; show the existing download-progress/failed state for the wait. No new package reference anywhere (`Directory.Packages.props` untouched). In `DesktopFilePickerService.ReadStorageFileAsync` map video extensions to `video/mp4|webm|quicktime|x-matroska` when the storage provider reports no MIME type, and reject files over `StorageDomainPolicy.MaxChatAttachmentBytes` BEFORE reading them into memory using the storage file's size property (client constant in `Nx.UI.Core`, documented as mirroring the server cap; the server stays the authority) with a localized `AttachmentTooLarge` message.
11. **Video tests (V4).** `VideoAttachmentTests`: `Create_VideoContentType_SetsIsVideoAndNotImage`, `Create_VideoByExtensionWhenOctetStream_SetsIsVideo`, `PrimaryAction_OnVideo_DownloadsThenOpensWithPlaybackService` (fake `IVideoPlaybackService` records `(objectId, fileName, length)`), `PrimaryAction_OnVideo_DownloadFails_DoesNotOpen`, `VideoPlaybackService_WritesUnderScopeTempDir_AndSweepDeletesIt` (temp dir injected), `VideoPlaybackService_SanitizesPathTraversalFileName`, headless `VideoCard_Renders_PlayGlyph_NotDocumentPlaceholder`, and a picker test that a 51 MB fake file is rejected before `ReadAsync` is called. Server side: add `[InlineData("video/x-matroska", false)]` only if the owner wants mkv inline (it stays attachment-only by default; no server policy change in this prompt).
12. **Docs.** Update `.agents/skills/chat-domain/reference/search-retention-oversee.md` with: prefix semantics, keyset cursor, all-rooms scope and its file-name exclusion, the NFC/NFD behaviour found in S2, and the video "open in OS player" v1 rule.

## Constraints

- Skills: `chat-domain`, `identity-and-deployment`, `avalonia-client`, `csharp-aot`, `testing`, `nalix-core`, `review-gates`, `do-not-do` (read `do-not-do` first).
- Tenancy fail-closed: every new SQL carries `organization_id = $1` AND the `room_member` join on the caller; the store opens `OrganizationDbSession` (forced RLS). The plausible wrong fix is to implement all-rooms search by looping the existing per-room call or by dropping the member join "because RLS already filters by org": RLS is per organization only, not per room, so private rooms would leak to non-members.
- Search SQL must stay FTS on `search_tsv` (GIN). The plausible wrong fix for prefix matching is `ILIKE '%x%'` (forbidden, `chat-domain`) or a second unindexed column; prefix is `to_tsquery(... :*)`. Never splice the query text into SQL.
- No `System.Security.Cryptography` in `server/`; C# 14, explicit types (no `var`), `this.` on instance members, 2-line PPN Systems Apache-2.0 header on every new file, no `Nx`/`Nalix`/`Avalonia` type prefixes, source generators only, warnings as errors.
- Pinned types: no new partial on `WorkspaceViewModel` or `SocketWorkspaceSession`; never raise any number in `tests/architecture/**`; edits to pinned files are net-zero. Run `Nx.Architecture.Tests` before opening the PR.
- No speculative contracts: the only wire change is the two cursor fields consumed by this prompt's handler and client. No poster/thumbnail packet, no `HasMore` reply field, no new opcode.
- Push payloads and logs must not contain message text (`do-not-do`): never log the search query or hit bodies; log counts only.
- Presigned URLs are never persisted or put in messages; video bytes keep going through `RequestObjectDownload` tickets. The plaintext temp copy is the only on-disk plaintext and is swept (D3).
- Stay strictly inside `Declared paths`. Any other required edit (for example `Directory.Packages.props`, a composition root other than the one `ShellApplication.cs` line, or an Android/iOS head file) is a blocker issue, not an ad-hoc change. If `ILauncher` cannot open a file on Android/iOS without head-level manifest/FileProvider edits, ship the Save-dialog fallback there, say so in the PR, and open a follow-up issue.

## Definition of done

- [ ] `SearchRoomMessages` with `Query = "nguy"` returns the message `"Nguyễn Văn Đạt"` and with `Query = "dat"` returns `"Đạt"` (`ChatSearchStoreIntegrationTests.Search_Prefix_FindsPartialWord`, `Search_DStroke_MatchesD`).
- [ ] A caller in org B searching text that exists only in org A gets an `OpStatus.Ok` reply with `Messages.Length == 0` for both `RoomId = <org A room>` (service returns `OpStatus.NotFound`, `Messages` empty) and `RoomId = Guid.Empty` (`Search_OrgBMember_CannotFindOrgAMessages_InRoomAndAllRooms`).
- [ ] A member who is not in a private room gets none of its messages from `RoomId = Guid.Empty`; after leaving a room its messages disappear from all-rooms results (`SearchAllRooms_ReturnsOnlyRoomsWhereCallerIsMember`, `Search_AfterLeavingRoom_AllRoomsExcludesThatRoom`).
- [ ] Keyset paging over 120 matches with page size 50 returns exactly 120 distinct `MessageId`s in newest-first order (`Search_KeysetPaging_ReturnsEveryRowOnce_NoDuplicatesOrGaps`); `BeforeUnixMs` outside `[0, 253402300799999]` returns `OpStatus.Invalid` and the connection stays usable.
- [ ] NFD-encoded `"Nguye\u0302\u0303n"` matches the NFC body (`Search_NfdInput_MatchesNfcBody`) and tsquery meta-characters never throw (`Search_TsqueryMetaCharacters_DoNotThrow`).
- [ ] `RoomSearchHitViewModel.RoomSeq` equals the hit's `ChatMessageItem.RoomSeq`; clicking a hit invokes the coordinator with `(RoomId, MessageId, RoomSeq)`; in the headless flow the target `MessageEntryViewModel.IsHighlighted == true` and `ScrollToEntryRequested` fires once (`SearchPane_TypeUnaccentedQuery_ShowsAccentedHit_AndClickJumpsAndHighlights`); an all-chats hit in another room makes that room `ActiveRoomId` (`SearchPane_AllChatsScope_ShowsRoomTitle_AndClickSelectsThatRoom`).
- [ ] A hit whose message is outside the loaded timeline is loaded and highlighted (if S1 shows a window) or the tested equivalent holds because the cache is a full mirror; a hit that no longer exists shows the `SearchMessageUnavailable` toast and changes nothing.
- [ ] Clicking a `video/mp4` attachment downloads it via `DownloadObjectBytesAsync` and calls `IVideoPlaybackService.OpenAsync` once with the object id, file name and byte length (`PrimaryAction_OnVideo_DownloadsThenOpensWithPlaybackService`); the card shows the play glyph and not the document placeholder (`VideoCard_Renders_PlayGlyph_NotDocumentPlaceholder`).
- [ ] A 51 MB pick is rejected before reading with the localized `AttachmentTooLarge` message; a 50 MB pick is accepted; the server still returns `OpStatus.Invalid` for 50 MB + 1 (existing `StorageDomainPolicy` tests stay green).
- [ ] The temp video folder is deleted at app start and sign-out in `VideoPlaybackService_WritesUnderScopeTempDir_AndSweepDeletesIt`.
- [ ] `git diff origin/master -- tests/architecture` shows only collaborator file-name additions; `Directory.Packages.props` and every `.csproj` are unchanged (no new package).
- [ ] All `Verification` commands exit `0` with `0 Warning(s), 0 Error(s)`.

## Verification

```pwsh
# Run sequentially - never run dotnet build/test in parallel, and target .csproj directly:
dotnet build contracts/Nx.Contracts.Chat/Nx.Contracts.Chat.csproj -c Release
dotnet test tests/contracts/Nx.Contracts.Tests/Nx.Contracts.Tests.csproj -c Release --verbosity minimal
dotnet build server/Nx.Host/Nx.Host.csproj -c Release
dotnet test tests/server/Nx.Application.Tests/Nx.Application.Tests.csproj -c Release --verbosity minimal
dotnet test tests/server/Nx.Host.Tests/Nx.Host.Tests.csproj -c Release --verbosity minimal
dotnet build app/Nx.Desktop/Nx.Desktop.csproj -c Release
dotnet test tests/app/Nx.UI.Tests/Nx.UI.Tests.csproj -c Release --verbosity minimal
dotnet test tests/app/Nx.Socket.Tests/Nx.Socket.Tests.csproj -c Release --verbosity minimal
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
# AOT gate (review-gates): publish the Native AOT heads/server touched by this change
dotnet publish server/Nx.Host/Nx.Host.csproj -c Release
dotnet publish app/Nx.Desktop/Nx.Desktop.csproj -c Release
```

## Out of scope

- In-app video playback, poster/thumbnail extraction, streaming/range playback, transcoding, video duration metadata, and any native media package (LibVLCSharp, FFmpeg, platform players): deferred per D2.
- A video-specific size cap, chunked/resumable upload, or streaming upload from disk (the 50 MB all-attachment cap and in-memory transfer stay).
- Message-text highlighting inside the timeline bubble, search filters UI (sender/date fields already exist on the wire but get no UI), search over omnichannel conversations, contacts or files-only search, search history/suggestions.
- Oversee-mode search (deferred by prompt 160), edit/recall interactions with search (prompt 157 owns recall; the existing `recalled_at IS NULL` filter already hides recalled messages), retention (158).
- Android/iOS head changes (manifest, FileProvider, entitlements) and any `Directory.Packages.props` change.
- Any new opcode, migration, or change to the pinned `WorkspaceViewModel` / `SocketWorkspaceSession` budgets.
