# 268 — Move omnichannel outbound, quick-reply attachment and tag-apply rules into pure Domain policies

> **Type:** refactor
> **Scope:** `server/omnichannel` (`Nx.Domain` rules, `Nx.Application` Messaging / QuickReplies / Tags services)
> **Depends on:** none
> **Declared paths:**
> - `server/Nx.Domain/Omnichannel/OutboundMessageRules.cs` (new)
> - `server/Nx.Domain/Omnichannel/QuickReplies/QuickReplyRules.cs`
> - `server/Nx.Domain/Omnichannel/Tags/TagRules.cs`
> - `server/Nx.Domain/Omnichannel/Tags/TagApplyCheck.cs` (new)
> - `server/Nx.Application/Omnichannel/Messaging/OutboundMessageService.cs`
> - `server/Nx.Application/Omnichannel/Messaging/MessageActionService.cs`
> - `server/Nx.Application/Omnichannel/QuickReplies/QuickReplyService.cs`
> - `server/Nx.Application/Omnichannel/Tags/TagService.cs`
> - `tests/server/Nx.Application.Tests/OutboundMessageRulesTests.cs` (new)
> - `tests/server/Nx.Application.Tests/QuickReplyAttachmentRulesTests.cs` (new)
> - `tests/server/Nx.Application.Tests/TagApplyRulesTests.cs` (new)
> - `tests/architecture/Nx.Architecture.Tests/OmnichannelRulesBoundaryTests.cs` (new)

## Context

Standing owner request: refactor toward DDD/SOLID, remove dead code, speed up hot paths, and lock everything with tests. A survey of the omnichannel application layer, persistence, handlers, `Nx.Connector.Messenger` and `Nx.Sidecar` found no provably unreferenced production declaration (a repository-wide word count of every public/internal member in those folders found only JSON-serialized Graph DTO properties, source-generated loggers and attribute-dispatched handlers, which are not dead). It also found the routing-settings, quick-reply-text, tag-name and contact-merge rules already live in pure Domain policies guarded by architecture tests (`tests/architecture/Nx.Architecture.Tests/RoutingSettingsRulesBoundaryTests.cs`). Three rule clusters are still inlined in application services: the outbound send/note/quote/attachment rules, the quick-reply attachment eligibility rule, and the tag "can this tag be applied" rule. This prompt moves them into pure static Domain classes with decision-table tests and an architecture test that fails if they are re-inlined. The tag rule also replaces a per-tag closure scan of the catalog with one dictionary lookup (a small hot-path win on bulk tagging). No schema change, no wire change, no behaviour change.

## Findings

- Verified: `OutboundMessageService` inlines `MaxBodyLength = 4000` and the send-shape rule (empty ids, over-length body, empty body without attachment, attachment with quote) — `server/Nx.Application/Omnichannel/Messaging/OutboundMessageService.cs:28,77-85`. The internal-note shape rule (non-empty ids, trimmed body length 1..4000) is inlined at `:206-210`.
- Verified: the "sendable stored attachment" rule (Committed, `image/*` or `application/pdf`, purpose `OmniMedia` or the caller's own roomless `ChatAttachment`) is inlined in `ResolveOutboundAttachmentAsync` — `OutboundMessageService.cs:245-261`. The follow-up `MediaAccess.CanReadAsync` check for `OmniMedia` is an I/O check and must stay in the service.
- Verified: `OutboundMessageService` depends on a sibling service's internal static: `MessageActionService.IsQuotable` — `OutboundMessageService.cs:127`; `IsQuotable` and `HasProviderIds` are declared `internal static` on `MessageActionService` — `server/Nx.Application/Omnichannel/Messaging/MessageActionService.cs:220-227`. `HasProviderIds` is also used by `ReactMessageAsync` — `MessageActionService.cs:123`. A repository-wide grep finds no other caller of either member, including tests.
- Verified: the quick-reply attachment eligibility rule (exists, not `OmniMedia`, Committed, `image/*`; new attachments must be the caller's own roomless `ChatAttachment`, ids already on the stored reply exempt) is inlined in `QuickReplyService.ValidateAsync` — `server/Nx.Application/Omnichannel/QuickReplies/QuickReplyService.cs:240-258`. `QuickReplyRules` already holds the text, shortcut and `MaxAttachments` rules — `server/Nx.Domain/Omnichannel/QuickReplies/QuickReplyRules.cs:35`.
- Verified: the tag apply rule (unknown tag -> NotFound; archived tag that is not already attached -> Invalid) is duplicated in `SetConversationTagsAsync` (`server/Nx.Application/Omnichannel/Tags/TagService.cs:162-176`) and `BulkTagAsync` (`:228-241`, where an archived tag is always Invalid because nothing is attached yet). Each iteration runs `catalog.FirstOrDefault(t => t.Id == ...)`, a closure plus a linear scan per requested tag. `TagRules` currently holds only name length rules — `server/Nx.Domain/Omnichannel/Tags/TagRules.cs`.
- Verified: existing behaviour tests that must keep passing unedited: `OmnichannelOutboundAttachmentGateTests` (`tests/server/Nx.Application.Tests/OmnichannelOutboundAttachmentGateTests.cs`), `QuickReplyServiceTests.Attachments_*` (`tests/server/Nx.Application.Tests/QuickReplyServiceTests.cs:135-305`), `TagServiceTests.ArchivedTag_StaysAttached_ButCannotBeNewlyApplied_AndNameIsFreedForReuse` and `Bulk_*` (`tests/server/Nx.Application.Tests/TagServiceTests.cs:140-190`).
- Verified: `StorageObjectRecord` (Domain) already carries `Purpose`, `Status`, `ContentType`, `RoomId`, `UploaderId`, `SizeBytes` — `server/Nx.Domain/Storage/StorageObjectRecord.cs:16-40`; `ChannelMessageRecord` carries `Direction`, `ProviderMessageId`, `ProviderCliMessageId`, `RecalledAt`, `ConversationId` — `server/Nx.Domain/Omnichannel/ChannelMessageRecord.cs:26-65`. No new project reference is needed.
- Suspected: none. If any of the line numbers above has drifted, locate the member by name; the rules themselves are unchanged.

## Tasks

1. Create `server/Nx.Domain/Omnichannel/OutboundMessageRules.cs`: `public static class OutboundMessageRules` in namespace `Nx.Domain.Omnichannel` (2-line header, explicit types, XML docs, pure: no `Task`, no `CancellationToken`, no logging). Members, moved verbatim from the service code:
   - `public const int MaxBodyLength = 4000;`
   - `public static bool IsValidSend(Guid conversationId, Guid clientMessageId, string trimmedBody, bool hasAttachment, bool hasQuote)` — false when either id is `Guid.Empty`, `trimmedBody.Length > MaxBodyLength`, (`trimmedBody.Length == 0 && !hasAttachment`), or (`hasAttachment && hasQuote`).
   - `public static bool IsValidNote(Guid conversationId, Guid clientMessageId, string trimmedBody)` — false when either id is empty or `trimmedBody.Length` is 0 or above `MaxBodyLength`.
   - `public static bool HasProviderIds(ChannelMessageRecord message)` and `public static bool IsQuotable(ChannelMessageRecord message, Guid conversationId)` — bodies exactly as in `MessageActionService.cs:220-227`.
   - `public static bool IsSendableStoredAttachment(StorageObjectRecord stored, MemberId caller)` — `Status == Committed`, content type starts with `image/` (ordinal ignore case) or equals `application/pdf` (ordinal ignore case), and (`Purpose == OmniMedia` or (`Purpose == ChatAttachment && RoomId is null && UploaderId == caller`)).
   - `public static bool RequiresMediaReadCheck(StorageObjectRecord stored)` — `stored.Purpose == StorageObjectPurpose.OmniMedia`.
2. Edit `OutboundMessageService.cs`: delete the `MaxBodyLength` constant; call `OutboundMessageRules.IsValidSend` / `IsValidNote` in place of the inline conditions (keep the gate-first order and all `OpStatus` results identical); rewrite `ResolveOutboundAttachmentAsync` to use `IsSendableStoredAttachment` and `RequiresMediaReadCheck`, keeping the `MediaAccess.CanReadAsync` call and the "denial stays Invalid" comment; call `OutboundMessageRules.IsQuotable` instead of `MessageActionService.IsQuotable`.
3. Edit `MessageActionService.cs`: delete `IsQuotable` and `HasProviderIds`; `ReactMessageAsync` calls `OutboundMessageRules.HasProviderIds`. Remove any `using` made unused (IDE0005 is an error).
4. Edit `QuickReplyRules.cs`: add `public static bool IsAttachableStoredObject(StorageObjectRecord stored, MemberId caller, bool alreadyAttached)` — false when `Purpose == OmniMedia`, `Status != Committed`, or content type does not start with `image/` (ordinal ignore case); otherwise true when `alreadyAttached`, else true only for `Purpose == ChatAttachment && RoomId is null && UploaderId == caller`. Edit `QuickReplyService.ValidateAsync` to keep the `GetObjectAsync` null check (unknown id -> `Invalid`) and then return `Invalid` when `!QuickReplyRules.IsAttachableStoredObject(stored, context.MemberId, alreadyAttached.Contains(id))`. Statuses and the indistinguishable-Invalid behaviour must not change.
5. Create `server/Nx.Domain/Omnichannel/Tags/TagApplyCheck.cs`: `public enum TagApplyCheck { Ok, UnknownTag, ArchivedNotAttached }`. Edit `TagRules.cs`: add `public static TagApplyCheck CheckApply(IReadOnlyList<TagRecord> catalog, IReadOnlyList<Guid> requested, IReadOnlySet<Guid> attached)` that builds one `Dictionary<Guid, TagRecord>` of the catalog (sized to `catalog.Count`) and then, for each requested id in order, returns `UnknownTag` when it is absent, `ArchivedNotAttached` when the tag is archived and not in `attached`, and `Ok` when all pass (first failure wins; an empty `requested` is `Ok`). No LINQ, no lambda.
6. Edit `TagService.cs`: `SetConversationTagsAsync` calls `TagRules.CheckApply(catalog, tagIds, attached)` (map `UnknownTag` -> `NotFound`, `ArchivedNotAttached` -> `Invalid`); `BulkTagAsync` calls `TagRules.CheckApply(catalog, add, EmptyAttached)` with a `private static readonly HashSet<Guid> EmptyAttached = []` field-free of mutation (same mapping). Remove both `FirstOrDefault` loops. Keep the `ListAsync` and `GetConversationTagIdsAsync` calls unchanged.
7. Tests (all new, xUnit, explicit types, no `var`):
   - `OutboundMessageRulesTests`: `IsValidSend` decision table as `[Theory]` rows: empty conversation id, empty client id, body of exactly 4000 (valid) and 4001 (invalid), empty body with and without attachment, attachment with and without quote. `IsValidNote`: empty ids, length 0, 1, 4000, 4001. `IsQuotable`: wrong conversation, `InternalNote`, recalled, missing `ProviderMessageId`, missing `ProviderCliMessageId`, and the valid case. `IsSendableStoredAttachment`: Pending status, `text/plain`, `IMAGE/PNG` (valid), `application/pdf` (valid), `OmniMedia` by another uploader (valid), `ChatAttachment` own roomless (valid), room-scoped (invalid), another uploader (invalid), `Avatar`-style other purpose (invalid). `RequiresMediaReadCheck`: true only for `OmniMedia`.
   - `QuickReplyAttachmentRulesTests`: `IsAttachableStoredObject` table: `OmniMedia` (false), non-committed (false), non-image (false), own roomless `ChatAttachment` (true), colleague's roomless with `alreadyAttached` false (false) and true (true), room-scoped with `alreadyAttached` false (false).
   - `TagApplyRulesTests`: `CheckApply` table: empty request -> `Ok`; unknown id -> `UnknownTag`; archived and not attached -> `ArchivedNotAttached`; archived but attached -> `Ok`; first failure wins (unknown listed before archived and vice versa); empty `attached` set rejects every archived tag; a 200-tag catalog with 10 requested ids returns `Ok`.
   - `OmnichannelRulesBoundaryTests` (architecture; model on `tests/architecture/Nx.Architecture.Tests/RoutingSettingsRulesBoundaryTests.cs`, reuse `RepositoryLayout`):
     - `OutboundMessageRules_TagRules_QuickReplyRules_ArePureStaticDomainPolicies`: load the `Nx.Domain` assembly, assert each of the three types is abstract+sealed, declares the new public methods by name (`IsValidSend`, `IsValidNote`, `IsQuotable`, `HasProviderIds`, `IsSendableStoredAttachment`, `RequiresMediaReadCheck`, `IsAttachableStoredObject`, `CheckApply`), and no public static method returns `Task`/`ValueTask` or takes a `CancellationToken`.
     - `OutboundMessageService_DoesNotReinlineOutboundRules`: file text of `OutboundMessageService.cs` contains `OutboundMessageRules.IsValidSend`, `OutboundMessageRules.IsValidNote`, `OutboundMessageRules.IsQuotable`, `OutboundMessageRules.IsSendableStoredAttachment` and does NOT contain `const int MaxBodyLength`, `"application/pdf"`, `"image/"`, `MessageActionService.IsQuotable`.
     - `MessageActionService_DoesNotDeclareMessageRules`: `MessageActionService.cs` does NOT match the regex `\b(?:IsQuotable|HasProviderIds)\s*\(` as a declaration (`static bool IsQuotable`, `static bool HasProviderIds`) and still contains `OutboundMessageRules.HasProviderIds`.
     - `QuickReplyService_DoesNotReinlineAttachmentRule`: `QuickReplyService.cs` contains `QuickReplyRules.IsAttachableStoredObject` and does NOT contain `StorageObjectPurpose.ChatAttachment`, `StorageObjectStatus.Committed` or `"image/"`.
     - `TagService_UsesCatalogRuleWithoutPerTagScan`: `TagService.cs` contains `TagRules.CheckApply` and does NOT contain `FirstOrDefault(t => t.Id` or `catalog.FirstOrDefault`.
   - Run the existing behaviour tests listed in Findings unchanged; they are the characterization lock for the services and must pass without edits.

## Constraints

- Follow `csharp-aot`, `do-not-do`, `review-gates` and `testing`: 2-line PPN Systems Apache-2.0 header, explicit types (no `var`), `this.` on instance members, no `Nx`-prefixed type names, never abbreviate Organization, no reflection, no LINQ in the new Domain methods.
- Behaviour is byte-for-byte identical: same `OpStatus` for every input, same call order (permission gate -> shape -> attachment -> visibility -> quote -> account -> claim), same store calls. The only intended runtime difference is the tag catalog lookup becoming one dictionary build per request.
- The plausible wrong fix: moving the `MediaAccess.CanReadAsync` or `GetMediaObjectAsync`/`GetObjectAsync` calls into the Domain class. Those are I/O and tenant checks and stay in the services; Domain rules take already-loaded records only.
- Do not change `ChannelAttachmentCapabilities` (it lives in `contracts/Nx.Contracts.Omnichannel` and is shared with the client) and do not touch reaction eligibility beyond the `HasProviderIds` call.
- Do not add per-file line-count caps or pins (owner decision, prompt 215); the architecture test enforces structure only.
- No schema change (migration 0022 is reserved by prompt 264), no wire/contract change, `WireProtocol.Version` stays 1, no golden manifest edit.
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue, not an ad-hoc change.

## Definition of done

- [ ] `OutboundMessageRules.IsValidSend` returns false for a 4001-character trimmed body and true for 4000; `IsValidNote` returns false for an empty body and a 4001-character body (`OutboundMessageRulesTests`).
- [ ] `OutboundMessageRules.IsQuotable` returns false for an `InternalNote`, a recalled message, a message of another conversation, and a message missing either provider id; true for a delivered message of the same conversation (`OutboundMessageRulesTests`).
- [ ] `OutboundMessageRules.IsSendableStoredAttachment` returns false for a non-committed object, a `text/plain` object, a room-scoped `ChatAttachment` and another member's roomless `ChatAttachment`, and true for an own roomless `ChatAttachment` and an `OmniMedia` PDF (`OutboundMessageRulesTests`).
- [ ] `QuickReplyRules.IsAttachableStoredObject` returns false for `OmniMedia` and for a colleague's roomless upload when `alreadyAttached` is false, and true for the same colleague upload when `alreadyAttached` is true (`QuickReplyAttachmentRulesTests`).
- [ ] `TagRules.CheckApply` returns `UnknownTag` for an id absent from the catalog, `ArchivedNotAttached` for an archived tag not in `attached`, and `Ok` for an archived tag in `attached` (`TagApplyRulesTests`).
- [ ] `OmnichannelRulesBoundaryTests` all pass, and each fails if the removed code is reinstated (verify once locally by temporarily restoring `const int MaxBodyLength` in `OutboundMessageService.cs`, observing the failure, then reverting).
- [ ] `MessageActionService` declares no `IsQuotable` or `HasProviderIds`; `grep -rn "MessageActionService.IsQuotable" server tests` is empty.
- [ ] Unedited existing tests pass: `OmnichannelOutboundAttachmentGateTests`, `QuickReplyServiceTests`, `TagServiceTests`, `OmnichannelMessageActionServiceTests`, `OmnichannelServiceTests`.
- [ ] All `Verification` commands exit `0` with `0 Warning(s), 0 Error(s)`.

## Verification

```pwsh
# Run sequentially — never run dotnet build/test in parallel, and target .csproj directly:
dotnet build server/Nx.Domain/Nx.Domain.csproj -c Release
dotnet build server/Nx.Application/Nx.Application.csproj -c Release
dotnet test tests/server/Nx.Application.Tests/Nx.Application.Tests.csproj -c Release --verbosity minimal --filter "FullyQualifiedName~OutboundMessageRules|FullyQualifiedName~QuickReplyAttachmentRules|FullyQualifiedName~TagApplyRules|FullyQualifiedName~OmnichannelOutboundAttachmentGate|FullyQualifiedName~QuickReplyService|FullyQualifiedName~TagService|FullyQualifiedName~OmnichannelMessageActionService|FullyQualifiedName~OmnichannelServiceTests"
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
```

(Testcontainers-backed `*IntegrationTests` need Docker and run only in CI; the filter above excludes them.)

## Out of scope

- Any chat read path, client, UI or wasm code; any file listed in `inflight.txt` (prompt 264 owns the chat preference and message-hidden files).
- New migrations, new packets, wire manifest changes, new Domain enums beyond `TagApplyCheck`.
- A batch `GetObjectsAsync` storage read to replace the per-attachment lookups in `QuickReplyService` (at most five per call; would change `IStorageObjectStore`) and the satellite sender's `Validate` (already pure and tested in the satellite).
- Dead-code deletion: the survey found nothing provably unreferenced in this area; do not delete JSON DTO properties (`GraphAttachmentPayload.IsReusable`, `GraphSendRequest.MessagingType`), source-generated logger classes or attribute-dispatched `Handle*Async` methods.
