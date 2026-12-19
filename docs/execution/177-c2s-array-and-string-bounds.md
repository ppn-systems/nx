# 177 — Bound every client-to-server array and string at the wire: shared `WireBounds` helper, `Validate` on all C2S packets, pinned bounds guard test, client-side guards

> **Coordinator decisions (binding, override anything below):**
> - Owner directive: never abbreviate "Org". Every NEW identifier, file, test, SQL object, resx key or packet name spells "Organization". Do not rename existing `Org*` names: prompt 180 does that.
> - D1–D9 as written are approved.
> - Prompt 175 exists on `feat/175-portal-org-chat-privacy-settings` (opcodes 0x1050–0x1052). Under D9, whichever of 175 or 177 merges second bounds 175's packets. Same rule for 165 (`CreateDataSubjectRequest`) and 168 (`SetReaction`).
> - Start only after 176 has merged to master. Merge origin/master before opening the PR and again whenever master moves; never rebase.
> - Never raise an architecture budget. `WorkspaceViewModel` / `SocketWorkspaceSession` get no new partials (issue #211 rule).
> - Fix `Units.razor` maxlength to match the service limit (120).


> **Coordinator decisions (binding):**
> - **D1–D9 are accepted as written** unless the coordinator comments otherwise on the PR.
> - **Start condition:** start only after prompt 176 (`fix/176-org-unit-hardening`) is merged to `origin/master`. Its mechanism (`IPacketValidatable.Validate` on the packet, a `public const int Max<Field>`, service check kept as defense in depth) is reused unchanged. Verify at start: `git grep -n "IPacketValidatable" origin/master -- contracts/Nx.Contracts.Identity/C2S/SetOrgUnitMembers.cs` must hit. If it does not, stop and comment `blocked: 176 not merged`; do not re-implement it.
> - **Numbers:** no migration, no new packet, no opcode, no `AuditAction`, no wire-shape change. `WireProtocol.Version` stays `1`. Both golden manifests must show no diff.
> - **Architecture budgets:** never raise one; add no new partials on pinned types (`WorkspaceViewModel`, `SocketWorkspaceSession`).
> - **Merge `origin/master` into the branch often; never rebase.**

> **Type:** fix
> **Scope:** `shared: contracts` (validators on C2S packets and wire DTOs), `server` (tie tests only), `ui` and `wasm` (client guards)
> **Depends on:** 176 (must be merged; see Start condition). Soft ordering with in-flight 165 (PR #235), 168 and 175: see "Shared files" in Constraints.
> **Declared paths:**
> - `contracts/Nx.Contracts.Common/WireBounds.cs` (new)
> - `contracts/Nx.Contracts.*/C2S/*.cs` (only the packets in the Inventory below: add `IPacketValidatable`, `Max<Field>` consts and `Validate`; no member change, no `SerializeOrder` change)
> - `contracts/Nx.Contracts.Identity/RoleGrantWire.cs`, `contracts/Nx.Contracts.Omnichannel/Routing/{RoutingSettingsWire,RoutingAgentWire,WorkingDayWire}.cs`, `contracts/Nx.Contracts.Omnichannel/QuickReplies/{QuickReplyWire,QuickReplyTopicWire}.cs` (nested DTOs reachable from C2S packets: add `Max<Field>` consts and a `public bool IsWithinBounds()` method; no serialized member change)
> - `tests/contracts/Nx.Contracts.Tests/C2SBoundsTests.cs` (new), `tests/contracts/Nx.Contracts.Tests/c2s-bounds.v1.txt` (new golden), `tests/contracts/Nx.Contracts.Tests/WireBoundsTests.cs` (new), `tests/contracts/Nx.Contracts.Tests/ContractReflection.cs` (helpers only), `tests/contracts/Nx.Contracts.Tests/OrgUnitContractTests.cs` (only if 176's test names need the shared helper; otherwise untouched)
> - `tests/server/Nx.Application.Tests/C2SBoundsDomainTieTests.cs` (new)
> - `tests/server/Nx.Host.Tests/C2SBoundsWebSocketIntegrationTests.cs` (new)
> - `ui/Nx.UI.ViewModels/Workspace/WorkspaceViewModel.Composer.cs` (guard call only, a few lines), `ui/Nx.UI.ViewModels/Composer/ComposerLimits.cs` (new, non-partial helper), other `ui/Nx.UI.ViewModels/**` and `ui/Nx.UI.Components/**` files only where the Client guard table below names a screen that can exceed a bound
> - `wasm/Nx.Web.ViewModels/Screens/{OrgUnitMembersScreen,RolesScreen,RoleDraft,ProvisionDraft,MemberEditDraft,RoutingScreen,ScreenErrors}.cs` and `wasm/Nx.Web/Pages/*.razor`, `wasm/Nx.Web/Components/*.razor` (guards and `maxlength` only)
> - `ui/Nx.UI.Core/Resources/Strings.resx`, `ui/Nx.UI.Core/Resources/Strings.en.resx`, `ui/Nx.UI.Core/Localization/LocalizationService.Strings.cs` (append-only, only for new limit messages that have no existing key)
> - `tests/app/Nx.UI.Tests/ComposerLimitsTests.cs` (new), `tests/wasm/Nx.Web.Tests/PortalLimitGuardTests.cs` (new)
> - `.agents/skills/nalix-core/reference/packets-and-opcodes.md` (rewrite the stale "call it in the handler" sentence and add the naming rule, see Task 7)

## Context

Nalix has no per-field array or string bound. The only global limits are `SerializationOptions.MaxArrayLength` (1,048,576 elements) and the 1 MiB transport message cap, so a client can force a handler (and the service layer behind it) to see arrays and strings far beyond any product limit; most services check the size only after the whole packet was deserialized, after middleware, and often after a database round trip. Prompt 176 introduced the standard Nalix mechanism for one packet (`SetOrgUnitMembers.MaxMemberIds = 5000` via `IPacketValidatable.Validate`, which the dispatcher runs before middleware and the handler and answers with `MALFORMED_PACKET`). This prompt applies that mechanism to every C2S packet that carries an array or a free-text string, through one small shared helper, and adds a contract test that makes a new unbounded C2S field fail CI. Service-level checks stay as defense in depth. Client apps get guards so a legitimate user can never trigger `MALFORMED_PACKET` (each rejection increments the connection error count). Strict per-organization isolation, wire contracts and `WireProtocol.Version == 1` are unchanged (`AGENTS.md` Locked Architecture Decisions).

## Findings

- Verified: Nalix has no per-field bound; the dispatcher calls `IPacketValidatable.Validate(out string? failureReason)` before the middleware pipeline and the handler and answers `MALFORMED_PACKET`, incrementing the connection error count. Source: prompt 176 Findings (`origin/fix/176-org-unit-hardening:docs/execution/176-org-unit-hardening.md`, lines 36-38), Nalix `PacketDispatchOptions.Execution.cs:38-44, 363-384`.
- Verified: array/string fields are read before `Validate` runs, so the worst-case deserialization is bounded by the 1 MiB message, not by a product limit. `Validate` therefore bounds what reaches middleware, handlers and services; it is not a codec bound.
- Verified: no Nx packet other than `SetOrgUnitMembers` (after 176) implements `IPacketValidatable`; `git grep -l IPacketValidatable origin/master -- '*.cs'` has no contract hit on master at authoring time.
- Verified: `.agents/skills/nalix-core/reference/packets-and-opcodes.md:33` still says "call it in the handler before any domain work", which contradicts the dispatcher behavior 176 verified. Fixed in Task 7.
- Verified: `contracts/Nx.Contracts.*` reference only `Nalix.Codec` and `Nalix.Abstractions` (`contracts/Nx.Contracts.Common/Nx.Contracts.Common.csproj`), never `Nx.Domain`. Wire bounds are therefore duplicated constants in contracts, tied to the domain/service constants by tests in `Nx.Application.Tests` (same pattern as 176 `OrgUnitLimitsTests.WireCap_EqualsDomainCap`).
- Verified: on `origin/master` there are 110 C2S packet files under `contracts/**/C2S/`; **39 packets** have at least one `string`, `Guid[]`, `string[]` or nested-DTO array/object field (**63 direct fields**), plus nested DTOs `RoleGrantWire`, `RoutingSettingsWire`, `RoutingAgentWire`, `WorkingDayWire`, `QuickReplyWire`, `QuickReplyTopicWire`. The other 71 packets carry only fixed-width fields.
- Verified: pending branches at authoring time: 168 (`origin/feat/168-internal-chat-emoji-reactions`) adds `SetReaction.Emoji` (string); 165 (`origin/feat/165-pdp-data-subject-export-and-erasure`) adds `CreateDataSubjectRequest.Confirmation` (string); 170 adds `SetTyping`, `GetRoomReadStates` (no string/array); 169, 171, 172 add no new array/string C2S field (172 is already merged on master). **No branch or prompt file for 175 was visible** (`git ls-remote origin '*175*'` empty, no `docs/execution/175-*` on master or any fetched branch), so its packets are unknown. The guard test (Task 5) is what catches them: whichever of 165/168/175 merges after this prompt must add its bounds and golden line, and the first one to merge before it is handled by Task 1's step 1 re-inventory.
- Verified (service limits, all `path:line` on `origin/master`; the executor re-greps each and records the result in the PR description): see the Inventory table; every service limit cited there was read from the constant named in the "Service limit" column.
- Verified: message body is checked as **untrimmed UTF-8 bytes** (`ChatDomainPolicy.IsValidMessagePayload`, `server/Nx.Domain/Chat/ChatDomainPolicy.cs:88-93`, `MaxMessageBodyUtf8Bytes = 8_192` at line 19), whereas most other text is trimmed (and sometimes whitespace-collapsed, e.g. `OrgUnitRules.NormalizeName`) before its length is checked.
- Verified: the Avalonia composer has no message length guard (`git grep -n -i "length\|8192\|Utf8" origin/master -- ui/Nx.UI.ViewModels/Workspace/WorkspaceViewModel.Composer.cs` has only a snippet truncation at line 458), and the portal sets `maxlength` on only `FacebookPageDialog.razor` (32/100/512) and `Units.razor:93` (`100`, while the unit name cap is `ChatDomainPolicy.MaxRoomNameLength = 120`). After this prompt an over-limit send is a transport `MALFORMED_PACKET`, not an `OpStatus.Invalid` reply, so client guards are mandatory (Task 6).
- Suspected: `UpdateContact.Phone`, `RegisterPushDevice.Locale`, `WireHello.Build`, `UpsertOrganizationRole.Permissions[i]` / `Inherits[i]` item length and `SetReaction.Emoji` have **no** service-level limit today. Defaults are in D5; before using them, `git grep` the real maximum (longest permission string in the permission catalogue under `contracts/Nx.Contracts.Identity`, longest entry of `ReactionEmoji.Allowed`, the build string produced by the client) and take `max(default, real maximum)`.
- Suspected: a `MALFORMED_PACKET` on the pre-authentication packets (`SignInWithPassword`, `AuthenticateSession`, `WireHello`) interacts with the connection error count and `ConnectionAuthThrottle`; confirm in Task 4's integration test that one oversized sign-in neither crashes the connection nor bypasses the throttle (the packet never reaches the throttle, so it cannot be used to probe accounts).

## Inventory (origin/master; re-run in Task 1)

Unit: `.NET string.Length` (UTF-16 code units) for strings, element count for arrays. "Trim slack" = the service trims before checking, so the wire bound is `service limit + WireBounds.TextSlack (64)`; "exact" = the service compares the untrimmed value, so wire bound equals the service limit. `Max<Field>` is the const name the guard test requires.

| Packet.Field | Service limit (where) | Wire bound (D3) | Const |
|:--|:--|:--|:--|
| `Chat.AddRoomMembers.MemberIds` | 200 `ChatDomainPolicy.MaxMemberIdsPerRequest` (`OrganizationMemberValidator.cs:46,82`) | 200 | `MaxMemberIds` |
| `Chat.CreateChannel.Name` | 120 `MaxRoomNameLength` | 120 + slack | `MaxName` |
| `Chat.CreateChannel.Topic` | 500 `MaxRoomTopicLength` | 500 + slack | `MaxTopic` |
| `Chat.CreateChannel.InitialMemberIds` | 200 `MaxMemberIdsPerRequest` | 200 | `MaxInitialMemberIds` |
| `Chat.EditMessage.Body` | 8192 UTF-8 bytes `MaxMessageBodyUtf8Bytes` | 8192 bytes, exact | `MaxBodyUtf8Bytes` |
| `Chat.SendMessage.Body` | 8192 UTF-8 bytes, exact (`RoomMessagingService.cs:81`) | 8192 bytes, exact | `MaxBodyUtf8Bytes` |
| `Chat.SendMessage.MentionIds` | 50 `MaxMentionsPerMessage` (`RoomMessagingService.cs:82`) | 50 | `MaxMentionIds` |
| `Chat.SearchRoomMessages.Query` | 200 `MaxSearchQueryLength` | 200 + slack | `MaxQuery` |
| `Chat.SendFriendRequest.Greeting` | 300 `ContactDomainPolicy.MaxGreetingLength` | 300 + slack | `MaxGreeting` |
| `Chat.SetRoomConversationLabels.LabelIds` | 32 `MaxLabelsPerMember` (`ConversationLabelService.cs:163`) | 32 | `MaxLabelIds` |
| `Chat.UpdateRoomProfile.Name` / `.Topic` | 120 / 500 | 120 / 500 + slack | `MaxName` / `MaxTopic` |
| `Chat.UpsertConversationLabel.Name` | 40 `MaxLabelNameLength` | 40 + slack | `MaxName` |
| `Chat.UpsertConversationLabel.RoomIds` | 1000 `MaxRoomsPerLabel` (`ConversationLabelService.cs:88`) | 1000 | `MaxRoomIds` |
| `Chat.UpsertRoomBoardItem.Title` / `.Content` | 120 / 2000 `MaxBoardTitleLength` / `MaxBoardContentLength` | 120 / 2000 + slack | `MaxTitle` / `MaxContent` |
| `Common.WireHello.Build` | none | 64 (D5) | `MaxBuild` |
| `Identity.AuthenticateSession.SessionToken` | 128 `SessionToken.MaxTokenLength` | 128 exact | `MaxSessionToken` |
| `Identity.ChangeOwnPassword.CurrentPassword` / `.NewPassword` | 256 `MaxPasswordLength` | 256 exact | `MaxCurrentPassword` / `MaxNewPassword` |
| `Identity.DeleteOrganizationRole.Slug` | 48 `MaxSlugLength` | 48 + slack | `MaxSlug` |
| `Identity.ProvisionMember.Email` / `.DisplayName` / `.InitialPassword` | 254 / 80 / 256 | 254 + slack / 80 + slack / 256 exact | `MaxEmail` / `MaxDisplayName` / `MaxInitialPassword` |
| `Identity.ProvisionMember.RoleGrants` (`RoleGrantWire[]`) | 16 `MaxRolesPerMember`; `RoleGrantWire.Slug` 48 | 16; element `Slug` 48 + slack | `MaxRoleGrants`; `RoleGrantWire.MaxSlug` |
| `Identity.RegisterPushDevice.Token` / `.AppId` / `.Locale` | 4096 / 200 (`PushDeviceService.cs:24,25`) / none | 4096 exact / 200 exact / 16 (D5) | `MaxToken` / `MaxAppId` / `MaxLocale` |
| `Identity.ResetMemberPassword.NewPassword` | 256 | 256 exact | `MaxNewPassword` |
| `Identity.SetMemberRoles.RoleGrants` | 16; `Slug` 48 | 16; 48 + slack | `MaxRoleGrants` |
| `Identity.SetOrgUnitMembers.MemberIds` | 5000 `OrgUnitRules.MaxAssignedMembers` | 5000 (done by 176) | `MaxMemberIds` |
| `Identity.SignInWithPassword.OrganizationSlug` / `.Email` / `.Password` / `.DeviceName` | 48 / 254 / 256 / 80 | 48 / 254 / 256 exact; `DeviceName` 80 + slack | `MaxOrganizationSlug` / `MaxEmail` / `MaxPassword` / `MaxDeviceName` |
| `Identity.UpdateMemberByAdmin.DisplayName` / `.Email` | 80 / 254 | + slack | `MaxDisplayName` / `MaxEmail` |
| `Identity.UpdateOwnProfile.DisplayName` / `.BioDescription` / `.PhoneNumber` | 80 / 500 / 32 | + slack | `MaxDisplayName` / `MaxBioDescription` / `MaxPhoneNumber` |
| `Identity.UpsertOrgUnit.Name` | 120 (`OrgUnitRules.NormalizeName` uses `MaxRoomNameLength`, `OrgUnitRules.cs:49`) | 120 + slack | `MaxName` |
| `Identity.UpsertOrganizationRole.Slug` / `.DisplayName` | 48 / 80 | + slack | `MaxSlug` / `MaxDisplayName` |
| `Identity.UpsertOrganizationRole.Permissions` / `.Inherits` | 256 / 16 (`OrganizationRbacService.cs:122-123`) | 256 / 16; item length 64 (D5) | `MaxPermissions` / `MaxInherits`; `MaxPermissionsItemLength` / `MaxInheritsItemLength` |
| `Omnichannel.AddInternalNote.Body` | 4000 `OutboundMessageService.MaxBodyLength` (trimmed, `:208`) | 4000 + slack | `MaxBody` |
| `Omnichannel.SendChannelMessage.Body` | 4000 (trimmed) | 4000 + slack | `MaxBody` |
| `Omnichannel.BulkMarkConversationsRead.ConversationIds` | 100 `InboxService.MaxBulkConversations` (`:198`) | 100 | `MaxConversationIds` |
| `Omnichannel.BulkTagConversations.ConversationIds` / `.AddTagIds` / `.RemoveTagIds` | 100 / 10 / 10 `TagService` (`:239-241`) | same | `MaxConversationIds` / `MaxAddTagIds` / `MaxRemoveTagIds` |
| `Omnichannel.ConnectFacebookPage.PageId` / `.DisplayName` / `.PageAccessToken` | 32 / 100 / 512 `FacebookPageCredentials` | 32 exact / 100 + slack / 512 exact | `MaxPageId` / `MaxDisplayName` / `MaxPageAccessToken` |
| `Omnichannel.MergeContacts.SourceContactIds` | 10 `InboxService.MaxMergeSources` (`:159`) | 10 | `MaxSourceContactIds` |
| `Omnichannel.ReorderTags.TagIds` | `2 * MaxActiveTags` = 400 (`TagService.cs:145`) | 400 | `MaxTagIds` |
| `Omnichannel.SetConversationAssignees.AssigneeMemberIds` | 20 `ConversationWorkflowService.MaxAssignees` (`:75`) | 20 | `MaxAssigneeMemberIds` |
| `Omnichannel.SetConversationTags.TagIds` | 50 `TagService.MaxTagsPerConversation` (`:174`) | 50 | `MaxTagIds` |
| `Omnichannel.UpdateContact.DisplayName` / `.Phone` | 100 `InboxService.MaxDisplayNameLength` (`:111`) / none | 100 + slack / `MaxPhoneNumber` 32 (D5) | `MaxDisplayName` / `MaxPhone` |
| `Omnichannel.UpsertTag.Name` | 40 `TagNameMaxLength` | 40 + slack | `MaxName` |
| `Omnichannel.SetRoutingSettings.Settings` (`RoutingSettingsWire`) | `Agents` 200, `WorkingDays` 28 (`RoutingSettingsService.cs:24,27,158`) | `RoutingSettingsWire.MaxAgents` 200, `MaxWorkingDays` 28 | on the DTO |
| `Omnichannel.UpsertQuickReplyTemplate.QuickReply` (`QuickReplyWire`) | `Shortcut` 32, `Title` 80, `Body` 4000, `AttachmentObjectIds` 5 (`QuickReplyTemplateRenderer`, `QuickReplyService.cs:291-292`) | `MaxShortcut` 32 / `MaxTitle` 80 / `MaxBody` 4000 (+ slack on trimmed ones) / `MaxAttachmentObjectIds` 5 | on the DTO |
| `Omnichannel.UpsertQuickReplyTopic.Topic` (`QuickReplyTopicWire`) | `Name` 40 `TopicNameMaxLength` | 40 + slack | `QuickReplyTopicWire.MaxName` |
| `Storage.RequestObjectUpload.OriginalFileName` / `.ContentType` | 200 / 128 `StorageDomainPolicy` | 200 + slack / 128 exact | `MaxOriginalFileName` / `MaxContentType` |
| pending 168 `Chat.SetReaction.Emoji` | `ReactionEmoji.TryNormalize` allow-list | longest `Allowed` entry in chars, minimum 16 | `MaxEmoji` |
| pending 165 `Identity.CreateDataSubjectRequest.Confirmation` | read the 165 service rule | that rule (+ slack if trimmed) | `MaxConfirmation` |

## Decisions (defaults binding)

- **D1 — Mechanism.** Every bounded packet implements `IPacketValidatable` (exactly like 176's `SetOrgUnitMembers`): `public bool Validate([NotNullWhen(false)] out string? failureReason)`. No custom middleware, no global `Serialization.MaxArrayLength` change, no custom formatter (`feedback_prefer_nalix_standard`; both are rejected in 176). Default: per-packet `Validate`.
- **D2 — Shared helper.** One `public static class WireBounds` in `contracts/Nx.Contracts.Common/WireBounds.cs` (referenced by every contracts assembly already): `public const int TextSlack = 64;` and static methods `bool Within(string? value, int max)` (non-null and `Length <= max`), `bool Within<T>(T[]? values, int max)`, `bool WithinUtf8Bytes(string? value, int maxBytes)` (non-null; reject early when `Length > maxBytes`, since every char is at least one byte; otherwise accept only when `Encoding.UTF8.GetByteCount(value) <= maxBytes`), `bool WithinItems(string[]? values, int maxCount, int maxItemLength)` (array non-null, count bound, every element non-null and `<= maxItemLength`). No LINQ, no closures, no allocation, no `Regex`, no `var`. Failure reasons are `const string` literals naming the field (for example `"MemberIds exceeds the per-request cap."`); never echo user input into `failureReason`. Default: this helper.
- **D3 — Bound values.** The wire bound is never lower than what the service accepts (a request the service would accept must pass `Validate`) and is never more than `TextSlack` above it. Trimmed text fields get `+ WireBounds.TextSlack`; untrimmed values (passwords, tokens, ids, message body in bytes) get exactly the service limit. Arrays get exactly the service limit. A field that must be non-empty keeps its emptiness check in the service (`Validate` checks upper bounds and null only, so a default-constructed packet always validates; this keeps `PacketRoundTripTests` and the existing handler tests green). Default: the Inventory table.
- **D4 — Const naming rule (the guard-test contract).** For every public instance property `P` of type `string` or `T[]` on a C2S packet or a nested wire DTO, the declaring class has `public const int Max<P>` (`MaxBody`, `MaxMemberIds`). Message bodies measured in bytes are named `Max<P>Utf8Bytes`. For `string[]` an extra `public const int Max<P>ItemLength` is also required. For `Guid[]`/enum/numeric arrays the element needs nothing more. For a DTO array (`RoleGrantWire[]`) the element class carries its own consts and `IsWithinBounds()`, and the parent's `Validate` calls it per element. Prefix collisions (two properties differing only by name, such as `CurrentPassword` and `NewPassword`) use the property name in full, as in the table. Default: this rule.
- **D5 — Fields with no service limit today.** `WireHello.Build` 64, `RegisterPushDevice.Locale` 16, `UpdateContact.Phone` 32 (same as `MaxPhoneNumberLength`), `UpsertOrganizationRole` `Permissions[i]` / `Inherits[i]` item length 64 (raise to the longest real permission or role slug found by grep), `SetReaction.Emoji` per the table. The executor also adds a matching service-level check **only** where the table says "none" and the new field value is user-visible state (`UpdateContact.Phone`); everywhere else the wire bound alone is the first check. Default: as written.
- **D6 — Guard test shape.** A convention-based reflection test (test code only; reflection in tests is fine, production code stays AOT-safe) enumerates C2S packets by the same `ContractReflection.GetPackets()` that the wire manifest uses, filtered to the `.C2S.` namespace, and walks fields recursively into nested wire DTOs. It is pinned by a golden file `c2s-bounds.v1.txt` (one line per bounded field: `Namespace.Type.Field | kind | const=value`), so a new C2S field with no const and no golden line fails twice (missing const; golden diff). There is **no exemption list**; a field that truly needs no bound is a coordinator decision, not an executor choice. Unsupported collection shapes (`List<T>`, `byte[]`, `IEnumerable<T>`) fail the test with the message "extend C2SBoundsTests before adding this shape". Default: convention test plus golden.
- **D7 — Client guards.** Clients use the contract constants directly (client and wasm projects already reference contracts) instead of copying numbers. A guard blocks the action (disabled send button, `maxlength` on inputs, selection cap with an inline message, or a counter) before any packet is built. Messages reuse existing localization keys where an equivalent exists; new keys are append-only in the shared `.resx` files. Default: as written.
- **D8 — Pre-auth packets.** `SignInWithPassword`, `AuthenticateSession` and `WireHello` get bounds like every other packet; rejection is `MALFORMED_PACKET` with no reply and no throttle bookkeeping. Default: bound them.
- **D9 — Pending packets.** Bounds for `SetReaction.Emoji` (168) and `CreateDataSubjectRequest.Confirmation` (165) are added by whichever PR merges **second** (this prompt or the packet's own). If this prompt starts after they merged, add them here; if it starts before, leave them out and the 165/168 branch gets the guard test on its next `origin/master` merge and must add its own bound (note this in the PR description). Packets from 175 are handled the same way. Default: second-to-merge adds the bound.

## Tasks

1. **Re-inventory (no code).** After merging `origin/master`, regenerate the field list: for each `contracts/**/C2S/*.cs` list every property typed `string`, `T[]` or a nested wire DTO (or array of DTOs), recursing into DTOs. Compare with the Inventory; add rows for packets merged since authoring (165, 168, 175 if merged); in the PR description paste the final table with a "service limit verified at `path:line`" column for every row. Open a blocker issue (do not guess) for any packet where the service limit cannot be found and D5 does not give a default.
2. **Helper.** Create `contracts/Nx.Contracts.Common/WireBounds.cs` per D2 (2-line PPN Systems Apache-2.0 header, explicit types, no `var`, `this.` rule is N/A for statics, no `Nx` prefix). Tests in `WireBoundsTests`: `Within_String_AcceptsExactMax_RejectsMaxPlusOne_RejectsNull`, `Within_Array_AcceptsExactMax_RejectsMaxPlusOne_RejectsNull`, `WithinUtf8Bytes_CountsBytesNotChars` (a string of 2731 three-byte characters = 8193 bytes with `Length` 2731 fails a cap of 8192; 8192 ASCII passes; 8193 ASCII fails), `WithinItems_RejectsNullElementAndOverlongElement`, `Validate_DoesNotAllocate_ForWithinBoundPacket` (warm up once, then assert `GC.GetAllocatedBytesForCurrentThread()` delta is `0` across 1000 `SendMessage.Validate` calls on a valid packet; run it as the only assertion in its method).
3. **Packet validators.** For every Inventory packet add (a) `IPacketValidatable` to the declaration, (b) the `public const int Max<Field>` constants from the table (XML doc: "Wire-level bound; must equal `<domain constant>`" or "plus `WireBounds.TextSlack`"), (c) `Validate` calling the `WireBounds` methods and returning a literal failure reason per failing field. Nested DTOs get consts plus `IsWithinBounds()`; parents call it per element and also fail on a null element. Do **not** add, remove, reorder or retype any serialized member; do not touch `StaticOpCode`; the constants and methods are not serialized (run both golden manifests, see Verification; a diff in either means stop and open a blocker). Keep 176's `SetOrgUnitMembers.Validate` as is, switching its body to `WireBounds.Within` only if the test names in 176 stay green. Per-packet contract tests are not written one by one; they come from Task 5's data-driven test.
4. **Service defense in depth and server tie tests.** Do not remove or loosen any existing service check. Add the one service check from D5 (`UpdateContact.Phone` length, `InboxService`). In `tests/server/Nx.Application.Tests/C2SBoundsDomainTieTests.cs` add `[Theory]` `WireBound_AtLeastServiceLimit_AndAtMostServiceLimitPlusSlack` over (wire const, service const, trimmed) triples taken from the Inventory (trimmed rows allow `wire - service == WireBounds.TextSlack`; exact and array rows require equality). Add `Nx.Host.Tests` `C2SBoundsWebSocketIntegrationTests`: `AddRoomMembers_201Ids_IsRejectedBeforeHandler_ServiceNeverCalled_ConnectionStillUsable` (counting decorator over the in-memory chat service as in 176's `OrgUnitWebSocketIntegrationTests`; a following valid request on the same connection still succeeds), `SendMessage_BodyOver8192Utf8Bytes_IsRejectedBeforeHandler`, `SignInWithPassword_PasswordOver256_IsRejected_WithoutReply_AndAuthThrottleUntouched`, and `SetConversationAssignees_20Ids_PassesValidator` (boundary acceptance).
5. **Guard test (CI gate).** Create `tests/contracts/Nx.Contracts.Tests/C2SBoundsTests.cs` and the golden `c2s-bounds.v1.txt` (generated by the test's own `BuildBounds()` the first time; commit the file, never hand-edit): 
   - `C2SBounds_MatchesCheckedInGoldenFile` (same style as `WireManifestGoldenTests.WireManifest_MatchesCheckedInGoldenFile`).
   - `EveryC2SStringOrArrayField_HasMaxConstNamedAfterProperty` (D4; message lists every missing `Type.Field`).
   - `EveryBoundedC2SPacket_ImplementsPacketValidatable`.
   - `EveryBoundedField_AtMax_Validates_AtMaxPlusOne_Fails` (builds the packet with `Activator.CreateInstance`, fills one field to exactly `Max<P>`, asserts `Validate` true; to `Max<P> + 1`, asserts false and a non-empty `failureReason`; for byte-measured bodies uses ASCII; for `string[]` also checks the item-length const; for DTO arrays checks the element DTO the same way).
   - `EveryBoundedField_Null_Fails` (property set to `null!` makes `Validate` return false, never throws).
   - `DefaultConstructedPacket_Validates` (every C2S packet's default instance passes `Validate` where implemented).
   - `UnsupportedCollectionShapes_Fail_UntilTestIsExtended` (no C2S property of `List<>`, `IEnumerable<>`, `byte[]`).
   - `NewC2SPacketWithUnboundedField_WouldFail_Canary` (uses a nested test-only fake packet type declared inside the test assembly with an unbounded `string`; asserts the same helper reports it as violating, proving the gate detects a missing bound; the fake type must not be picked up by the real enumeration: it is excluded by namespace).
   - `BoundedFieldCount_Equals_InventorySize` (pinned numeric count so a silent deletion of a bound is also a diff; the number is the Inventory row count, written as a `const` in the test next to a comment pointing at the golden file).
6. **Client guards (D7).** For each case below, add a guard, use the contract constant, and add the named test.

   | Where | Bound that can be exceeded | Guard | Test |
   |:--|:--|:--|:--|
   | Avalonia composer, `WorkspaceViewModel.Composer.cs` (new `ui/Nx.UI.ViewModels/Composer/ComposerLimits.cs`) | `SendMessage.MaxBodyUtf8Bytes`, `EditMessage.MaxBodyUtf8Bytes`, `SendChannelMessage.MaxBody`, `AddInternalNote.MaxBody`, `MaxMentionIds` | send disabled and a counter or inline message when over; mention list capped at 50 (extra `@` pick ignored with message) | `ComposerLimitsTests.SendMessage_BodyOver8192Bytes_CannotSend_8192Can` and `ComposerLimitsTests.ThreeByteCharacters_AreCountedAsBytes` |
   | Avalonia room create/add members, bulk tag, merge contacts, assignees, labels | `AddRoomMembers.MaxMemberIds`, `CreateChannel.MaxInitialMemberIds`, `BulkTagConversations.*`, `BulkMarkConversationsRead.MaxConversationIds`, `MergeContacts.MaxSourceContactIds`, `SetConversationAssignees.MaxAssigneeMemberIds`, `SetRoomConversationLabels.MaxLabelIds`, `UpsertConversationLabel.MaxRoomIds` | selection cap with inline message, or chunking only where an existing flow already chunks (do not invent a new batching protocol) | `ComposerLimitsTests.BulkSelection_Over100_IsBlocked_OrChunked` plus one test per screen touched, named `<Screen>_SelectionOverBound_IsBlocked` |
   | Avalonia text inputs (room name/topic, profile, search, greeting, board item, quick reply, tag, label, contact) | the `Max<Field>` consts | `MaxLength` on the `TextBox` set to the **service** limit (not the wire bound with slack) where a plain `TextBox` is used | `ComposerLimitsTests.TextInputs_MaxLength_EqualsServiceLimit` (reads the bound consts) |
   | Portal `OrgUnitMembersScreen` | `SetOrgUnitMembers.MaxMemberIds` 5000 (176 left this open) | selection cap and inline message; Save disabled over 5000 | `PortalLimitGuardTests.OrgUnitMembers_Over5000_SaveBlocked` |
   | Portal `RolesScreen`/`RoleDraft` | `UpsertOrganizationRole.MaxPermissions` 256, `MaxInherits` 16 | cap with message | `PortalLimitGuardTests.RoleDraft_Over256Permissions_SaveBlocked` |
   | Portal `ProvisionDraft`, `MemberEditDraft` (and member role editing) | `ProvisionMember.MaxRoleGrants` 16, `MaxEmail`, `MaxDisplayName`, `MaxInitialPassword` | cap and `maxlength` | `PortalLimitGuardTests.ProvisionDraft_Over16RoleGrants_Blocked` |
   | Portal `RoutingScreen` | `RoutingSettingsWire.MaxAgents` 200, `MaxWorkingDays` 28 | cap with message | `PortalLimitGuardTests.Routing_Over200Agents_SaveBlocked` |
   | Portal `Units.razor:93` | unit name `maxlength="100"` vs service limit 120 | set from `UpsertOrgUnit.MaxName` minus slack (120) via the view-model constant, not a literal | `PortalLimitGuardTests.UnitName_MaxLength_EqualsServiceLimit` |
   | Portal and Avalonia sign-in, change password | `MaxPassword`/`MaxNewPassword` 256, `MaxEmail` 254, `MaxOrganizationSlug` 48 | `maxlength` / `MaxLength` | `PortalLimitGuardTests.SignIn_Fields_MaxLength_MatchContract` |

   The composer logic lives in the new non-partial `ComposerLimits` helper; only a minimal call is added to the pinned `WorkspaceViewModel.Composer.cs`. If the architecture budget test (`WorkspaceViewModel_StaysWithinMeasuredBudget`) fails, move more logic into the helper; **never raise the budget**; if that is impossible, stop with a blocker comment. Screens that do not exist yet or that the executor cannot locate with `git grep` are listed in the PR description as "no UI path found", not invented.
7. **Docs.** In `.agents/skills/nalix-core/reference/packets-and-opcodes.md` replace the sentence at line 33 ("call it in the handler before any domain work") with: "`IPacketValidatable.Validate` is run by the dispatcher before middleware and the handler; it answers `MALFORMED_PACKET` and increments the connection error count." and add one bullet: "Every C2S `string` / `T[]` property needs a `public const int Max<Property>` and a `Validate` using `Nx.Contracts.Common.WireBounds`; `C2SBoundsTests` and `c2s-bounds.v1.txt` fail a new packet without them." If 176 already rewrote the same lines, merge by hand and keep both statements; do not duplicate.

## Constraints

- **Shared files (conflicts expected; merge `origin/master` into the branch often, never rebase, resolve by keeping both sides):** `contracts/Nx.Contracts.Identity/C2S/SetOrgUnitMembers.cs` and `tests/contracts/Nx.Contracts.Tests/OrgUnitContractTests.cs` (176), `contracts/Nx.Contracts.Chat/C2S/{SetReaction,...}.cs`, `ChatOpCode.cs`, `MessageWire.cs` and the wire manifests (168, also 169/175 if they touch them), `contracts/Nx.Contracts.Identity/C2S/*`, `IdentityOpCode.cs`, `AuditAction.cs` and `Strings*.resx` (165, PR #235), `tests/contracts/Nx.Contracts.Tests/wire-manifest.v1.txt` and `wire-dto-manifest.v1.txt` (any packet prompt; this prompt must leave both untouched), `.agents/skills/nalix-core/reference/packets-and-opcodes.md` (176). Do not edit those manifests; if a merge produces a manifest diff caused by someone else's packet, take their side.
- No migration, no new packet or opcode, no new `AuditAction`, no wire-shape change, `WireProtocol.Version` stays `1` (`AGENTS.md` wire protocol; `project_wire_contracts_may_change_in_dev` does not apply here: this is behaviour only). Never raise an architecture budget.
- Use the standard Nalix `IPacketValidatable`; do not write a custom length middleware, rate limiter or global `MaxArrayLength` change (`nalix-core`, `feedback_prefer_nalix_standard`). The plausible wrong fix is to set `Serialization.MaxArrayLength` low or add a middleware: it breaks every other list packet (176 rejected it) and runs after deserialization anyway.
- Do not remove any service check (defense in depth for in-process callers and tests). The wrong fix is to "dedupe" by deleting the service constant.
- Wire bounds must never be below the service limit; a too-low wire bound silently rejects valid requests as `MALFORMED_PACKET` and eats the connection's error budget. The wrong fix is rounding bounds down for neatness.
- `Validate` must be allocation-free and AOT-safe: no LINQ, reflection, `Regex`, string building from user input, culture-sensitive calls (`csharp-aot`). `Encoding.UTF8.GetByteCount` is allowed. Do not put user input into `failureReason`.
- Do not put `Max*` constants in `Nx.Domain` references from contracts (layering; `Nx.Contracts.*` must not reference `Nx.Domain`); tie them by tests (`do-not-do`, `review-gates`).
- Tenancy and privacy are unchanged: no new data stored or logged; do not log rejected values (`identity-and-deployment`, push/privacy rules).
- Tests: xUnit, existing project layout; the reflection in `C2SBoundsTests` is test-only (`testing`).
- C# 14 / Native AOT discipline: 2-line PPN Systems Apache-2.0 header on every new file, explicit types (`no var`), `this.` on instance members (not `_fields`), no `Nx`/`Nalix`/`Avalonia` type prefixes, no `System.Security.Cryptography` in `server/` (`csharp-aot`).
- Client: Avalonia and portal rules in `avalonia-client` and `admin-portal` (portal stores no message text or password in browser storage; no HTTP endpoint added; localization via `.resx`, `vi-VN` default plus `en-US`).
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue, not an ad-hoc change.

## Definition of done

- [ ] `contracts/Nx.Contracts.Common/WireBounds.cs` exists with `TextSlack == 64` and the methods in D2; `WireBoundsTests.Validate_DoesNotAllocate_ForWithinBoundPacket` reports a delta of `0` bytes.
- [ ] Every packet in the final Inventory table implements `IPacketValidatable` and has every `Max<Field>` const in the table; `C2SBoundsTests.EveryC2SStringOrArrayField_HasMaxConstNamedAfterProperty` and `EveryBoundedC2SPacket_ImplementsPacketValidatable` pass.
- [ ] `C2SBoundsTests.EveryBoundedField_AtMax_Validates_AtMaxPlusOne_Fails`, `EveryBoundedField_Null_Fails`, `DefaultConstructedPacket_Validates`, `UnsupportedCollectionShapes_Fail_UntilTestIsExtended`, `NewC2SPacketWithUnboundedField_WouldFail_Canary`, `BoundedFieldCount_Equals_InventorySize` and `C2SBounds_MatchesCheckedInGoldenFile` pass; `c2s-bounds.v1.txt` has one line per Inventory field.
- [ ] `SendMessage` (`Chat`) with a `Body` of 8,193 ASCII bytes gets `Validate == false`, no `SendMessageReply` and zero calls on the chat service (`C2SBoundsWebSocketIntegrationTests.SendMessage_BodyOver8192Utf8Bytes_IsRejectedBeforeHandler`); `AddRoomMembers` with 200 ids reaches the service and with 201 ids does not, and a following valid request on the same connection succeeds (`AddRoomMembers_201Ids_IsRejectedBeforeHandler_ServiceNeverCalled_ConnectionStillUsable`).
- [ ] `C2SBoundsDomainTieTests.WireBound_AtLeastServiceLimit_AndAtMostServiceLimitPlusSlack` passes for every tied row (no wire bound below a service limit).
- [ ] `WireManifest_MatchesCheckedInGoldenFile` and the wire-dto manifest golden test pass with **no diff** to `wire-manifest.v1.txt` / `wire-dto-manifest.v1.txt`; `WireProtocol.Version == 1`; `git diff origin/master --stat` shows no migration, no `AuditAction` change and no opcode file change.
- [ ] Client guards: `ComposerLimitsTests.SendMessage_BodyOver8192Bytes_CannotSend_8192Can`, `ComposerLimitsTests.ThreeByteCharacters_AreCountedAsBytes`, `ComposerLimitsTests.TextInputs_MaxLength_EqualsServiceLimit`, `PortalLimitGuardTests.OrgUnitMembers_Over5000_SaveBlocked`, `PortalLimitGuardTests.RoleDraft_Over256Permissions_SaveBlocked`, `PortalLimitGuardTests.UnitName_MaxLength_EqualsServiceLimit` and the other tests named in Task 6 pass; every screen without a guard is listed with a reason in the PR description.
- [ ] `.agents/skills/nalix-core/reference/packets-and-opcodes.md` no longer says to call `Validate` in the handler.
- [ ] No architecture budget changed; `Nx.Architecture.Tests` passes.
- [ ] All `Verification` build and test commands exit `0` with `0 Warning(s), 0 Error(s)`.

## Verification

```pwsh
# Run sequentially. Never run dotnet build/test in parallel and never target Nx.sln.
git fetch origin
git merge origin/master        # merge, never rebase
dotnet build contracts/Nx.Contracts.Common/Nx.Contracts.Common.csproj -c Release
dotnet build contracts/Nx.Contracts.Chat/Nx.Contracts.Chat.csproj -c Release
dotnet build contracts/Nx.Contracts.Identity/Nx.Contracts.Identity.csproj -c Release
dotnet build contracts/Nx.Contracts.Omnichannel/Nx.Contracts.Omnichannel.csproj -c Release
dotnet build contracts/Nx.Contracts.Storage/Nx.Contracts.Storage.csproj -c Release
dotnet test tests/contracts/Nx.Contracts.Tests/Nx.Contracts.Tests.csproj -c Release --verbosity minimal
dotnet test tests/server/Nx.Application.Tests/Nx.Application.Tests.csproj -c Release --verbosity minimal
dotnet test tests/server/Nx.Host.Tests/Nx.Host.Tests.csproj -c Release --verbosity minimal
dotnet test tests/client/Nx.Socket.Tests/Nx.Socket.Tests.csproj -c Release --verbosity minimal
dotnet test tests/app/Nx.UI.Tests/Nx.UI.Tests.csproj -c Release --verbosity minimal
dotnet test tests/wasm/Nx.Web.Tests/Nx.Web.Tests.csproj -c Release --verbosity minimal
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
# AOT publish of the server host must stay warning-free (AOT-safety of Validate):
dotnet publish server/Nx.Host/Nx.Host.csproj -c Release
git diff origin/master --stat -- tests/contracts/Nx.Contracts.Tests/wire-manifest.v1.txt tests/contracts/Nx.Contracts.Tests/wire-dto-manifest.v1.txt   # must be empty
```

## Out of scope

- Any wire-shape change, new `OpStatus`, new reply field, new packet, opcode, `AuditAction` or migration; any change to `WireProtocol.Version`.
- Global `Serialization.MaxArrayLength` or transport `MaxMessageSize` changes; custom middleware or rate limiting.
- Bounds on S2C packets and on HTTP satellite inputs (`Nx.Sidecar`, webhooks): separate prompts.
- Raising, lowering or re-deciding any domain/service limit (message length, name lengths, member caps); this prompt only mirrors them at the wire.
- Removing service-level checks; new batching/chunking protocols for oversized client selections; new localization beyond the limit messages in Task 6.
- Packets from branches that have not merged (168, 165, 175): handled per D9, not built here.
