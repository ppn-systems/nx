# 301 — Introduce the channel capability table and make Domain and Application policies take capabilities

> **Owner requirement (binding):** OOP, DDD and SOLID. The capability is an immutable value object; one explicit table is the single source of truth; adding a platform (Open/Closed) is one table row; an architecture test fails if Domain or Application branch on `ChannelKind` outside the table.
>
> **Coordinator decisions (binding):**
> - Dev phase; **no wire change, no DB change, no migration**, `WireProtocol.Version` stays 1. No new packet, no new wire field. The table is compiled into every consumer from `contracts/` (clients compile it too in later prompts); nothing is sent over the wire.
> - Behaviour must stay **identical**. Never skip or weaken an existing test. Executor has no Docker: run only the `Verification` commands below.
> - Never write the abbreviation "Org"; no `Nx`/`Omni` prefix on the NEW types; no project or type names with `Admin`/`Core`; no new `partial` class; never add a line-count test or pin.
> - Fields exist only when a consumer exists **today** (no speculative fields). Do not add typing, edit, sticker, location, reaction-palette or reply-window fields: each is added by the prompt that implements its consumer.

> **Type:** refactor
> **Scope:** `contracts/Nx.Contracts.Omnichannel`, `server/Nx.Domain/Omnichannel`, `server/Nx.Application/Omnichannel`, and their tests. No client, connector, `server/Nx.Handlers`, `server/Nx.Host`, `server/Nx.Infrastructure`, `satellites/` or `wasm/` file.
> **Depends on:** none (the follow-ups P-B client, P-C host dispatch, P-D shared connector runtime and P-E guards depend on this one).
> **Branch:** `refactor/301-channel-capability-table`
> **Commit read:** `origin/master` at `7a2fc34f`. If master moved, re-run each quoted `grep` before editing.
> **Declared paths:**
> - `contracts/Nx.Contracts.Omnichannel/Capabilities/ChannelCapabilities.cs` (new)
> - `contracts/Nx.Contracts.Omnichannel/Capabilities/RecallCapability.cs` (new)
> - `contracts/Nx.Contracts.Omnichannel/Capabilities/AccountLinking.cs` (new)
> - `contracts/Nx.Contracts.Omnichannel/Capabilities/ChannelCapabilitiesTable.cs` (new)
> - `contracts/Nx.Contracts.Omnichannel/Accounts/ChannelAttachmentCapabilities.cs`
> - `server/Nx.Domain/Omnichannel/OutboundRecallPolicy.cs`
> - `server/Nx.Domain/Omnichannel/OutboundContentPolicy.cs` (new)
> - `server/Nx.Application/Omnichannel/Messaging/OutboundMessageService.cs`
> - `server/Nx.Application/Omnichannel/Messaging/MessageActionService.cs`
> - `server/Nx.Application/Omnichannel/Accounts/ChannelAccountService.cs`
> - `tests/contracts/Nx.Contracts.Tests/ChannelCapabilitiesTableTests.cs` (new)
> - `tests/contracts/Nx.Contracts.Tests/ChannelAttachmentCapabilitiesTests.cs`
> - `tests/contracts/Nx.Contracts.Tests/OmnichannelContractHygieneTests.cs`
> - `tests/server/Nx.Application.Tests/OutboundRecallPolicyTests.cs`
> - `tests/server/Nx.Application.Tests/OutboundContentPolicyTests.cs` (new)
> - `tests/server/Nx.Application.Tests/OmnichannelMessageActionServiceTests.cs`
> - `tests/server/Nx.Application.Tests/ChannelAccountServiceFacebookDisconnectTests.cs`
> - `tests/architecture/Nx.Architecture.Tests/OmnichannelRulesBoundaryTests.cs`
> - `tests/architecture/Nx.Architecture.Tests/ChannelKindSwitchGuardTests.cs` (new)

## Context

Provider differences are scattered as `ChannelKind` branches: the recall policy refuses everything but Zalo and hard-codes the 24 h window, the outbound gate special-cases Facebook for the 2000-character caption limit, the account service gates QR login on Zalo and takes a different disconnect path for Facebook, and the attachment table is a private `switch`. Adding a platform today means editing every one of those. This prompt introduces `ChannelCapabilities` (immutable value object, what a platform can do) and `ChannelCapabilitiesTable` (the one explicit place that names each platform), and converts the pure Domain policies and the Application services to take capabilities instead of a kind. Because the table lives in `contracts/` it can be compiled into clients and satellites later with no wire change (`AGENTS.md`: clients and server ship in lockstep via `WireHello` equality). Client, connector and Host consumers are converted by follow-up prompts; they keep compiling because the public constants and `ChannelAttachmentCapabilities.Find` keep their signatures.

## Findings

- Verified: `ChannelKind` is a `byte` enum with `ZaloPersonal = 1`, `FacebookPage = 2` — `contracts/Nx.Contracts.Omnichannel/Accounts/ChannelKind.cs:9-15`.
- Verified: the attachment table is a private `switch` on kind with per-kind arrays, plus public consts `ZaloMaxBytes` (25 MiB), `MessengerMaxBytes` (20 MiB), `MessengerMaxTextChars` (2000); unknown kind returns no rules — `contracts/Nx.Contracts.Omnichannel/Accounts/ChannelAttachmentCapabilities.cs:13-26,42-59`. `ChannelAttachmentRule(ContentType, MaxBytes, AllowsCaption)` — `contracts/Nx.Contracts.Omnichannel/Accounts/ChannelAttachmentRule.cs:11`.
- Verified: `OutboundRecallPolicy.Decide` returns `ChannelUnsupported` first when `subject.Channel != ZaloPersonal` and ends with `nowUtc - CreatedAt > ZaloRecallWindow` (24 h, strict) — `server/Nx.Domain/Omnichannel/OutboundRecallPolicy.cs:55-94`; `RecallSubject` carries `Channel` as first member — `:42-49`.
- Verified: the only production caller builds `RecallSubject(account.Kind, ...)` — `server/Nx.Application/Omnichannel/Messaging/MessageActionService.cs:155-165`.
- Verified: `OutboundMessageService` looks up the attachment rule by `account.Kind`, refuses unknown type or oversize, sets `splitCaption = body.Length > 0 && !rule.AllowsCaption`, then refuses when `splitCaption && Kind == FacebookPage && body.Length > MessengerMaxTextChars` — `server/Nx.Application/Omnichannel/Messaging/OutboundMessageService.cs:154-171`. Text-only sends are NOT length-checked there today; keep that unchanged.
- Verified: `ChannelAccountService.StartZaloQrLoginAsync` returns `NotFound` unless the target account is `ZaloPersonal` — `server/Nx.Application/Omnichannel/Accounts/ChannelAccountService.cs:73-80`; the connector commands it creates set `ChannelKind = ChannelKind.ZaloPersonal` — `:88,:126` (the method names are Zalo-specific wire API, so these two assignments are provider-named entry points, not branches). `account.Kind == ChannelKind.FacebookPage` selects the direct soft-disable path with `ReconnectAccount` refused as `Invalid` and `_facebookPages is null` as `Unavailable` — `:192-222`.
- Verified: `FacebookPageAccountService` compares `existing.Kind` with `FacebookPage` at `:93,:119` and sets it at `:117,:132`; it is the provider-specific onboarding service and stays as is.
- Verified: `InboundEventRecord.ChannelKind` defaults to `ZaloPersonal` — `server/Nx.Domain/Omnichannel/InboundEventRecord.cs:35`. A default value, not a branch; leave it.
- Verified: the contracts hygiene test pins the exported static classes to exactly `ChannelAttachmentCapabilities` and `OmnichannelOpCode` — `tests/contracts/Nx.Contracts.Tests/OmnichannelContractHygieneTests.cs:39-49`.
- Verified: existing behaviour tests to keep green: the recall decision table `tests/server/Nx.Application.Tests/OutboundRecallPolicyTests.cs:19-60`; Messenger caption cap at/over 2000 `OmnichannelOutboundAttachmentGateTests.cs:102-115`; Facebook disconnect `ChannelAccountServiceFacebookDisconnectTests.cs:22-65`; `OmnichannelMessageActionServiceTests.cs:267` uses `OutboundRecallPolicy.ZaloRecallWindow`; `OmnichannelRulesBoundaryTests.cs:32-46` asserts the public `ZaloRecallWindow` field and that `MessageActionService` contains `OutboundRecallPolicy.Decide(`.
- Verified: other users of `ChannelAttachmentCapabilities` / its consts: `ui/Nx.UI.ViewModels/Workspace/ComposerAttachmentPolicy.cs`, `app/Nx.Shell/Services/AttachmentSessionService.cs`, `satellites/Nx.Connector.Messenger/Outbound/MessengerOutboundSender.cs`. They must keep compiling untouched, so `Find`, `ZaloMaxBytes`, `MessengerMaxBytes`, `MessengerMaxTextChars` stay public with the same values.
- Verified: the same 24 h recall rule and 2000-character rule are duplicated in client and connector code (`ui/Nx.UI.ViewModels/Timeline/MessageActionPolicy.cs`, `app/Nx.Shell/Services/AttachmentSessionService.cs`, the Messenger sender). Converting them is explicitly later work (P-B, P-D), not this prompt.
- Suspected: none.

## Tasks

Do task 1 FIRST, run it on unmodified code and see it pass, then refactor. This is the before/after lock.

1. **Characterization tests on the current code.**
   - In `tests/server/Nx.Application.Tests/ChannelAccountServiceFacebookDisconnectTests.cs` add (a) `StartZaloQrLogin_OnFacebookAccount_ReturnsNotFoundAndQueuesNothing` (seed a `FacebookPage` account via the harness used in that file, call `StartZaloQrLoginAsync` with its id, assert `OpStatus.NotFound` and zero connector commands); (b) `Reconnect_FacebookAccount_IsInvalid` if no existing test covers `ReconnectChannelAccountAsync`/the reconnect kind on a Facebook account (grep the file first; reuse the call shape of the existing disconnect tests) asserting `OpStatus.Invalid` and zero commands; (c) `StartZaloQrLogin_OnZaloAccount_QueuesOneStartQrLoginCommand` using the Zalo seeding already at `:86-100`.
   - Create `tests/server/Nx.Application.Tests/OutboundContentPolicyTests.cs` AFTER task 4 exists; its table is fixed here so the expectation is the old behaviour (see task 4).
2. **Contracts: value object and table** under `contracts/Nx.Contracts.Omnichannel/Capabilities/` (namespace `Nx.Contracts.Omnichannel`; 2-line PPN Systems header; explicit types, no `var`; no reflection).
   - `AccountLinking` enum: `None = 0` (no linking flow; only the `Unsupported` row), `QrLogin = 1` (the agent scans a QR; a connector session holds the login, Zalo), `AccessToken = 2` (a stored access token links the account; no connector session exists, Facebook Page). XML-doc every member.
   - `RecallCapability`: `sealed record RecallCapability(TimeSpan Window)`; the constructor throws `ArgumentOutOfRangeException` when `Window <= TimeSpan.Zero`. Meaning: the platform lets an agent recall an own sent message younger than or equal to `Window` (Nx pre-check; the provider stays the authority).
   - `ChannelCapabilities`: `sealed record` (immutable, init-only/ctor-only, value semantics: override `Equals(ChannelCapabilities?)`/`GetHashCode` on `Kind` alone, because rows are unique per kind and a list property would break structural record equality). Members: `ChannelKind Kind`, `RecallCapability? Recall` (null = no recall), `int? MaxTextChars` (null = no cap; applies to a caption that must travel as its own text part), `IReadOnlyList<ChannelAttachmentRule> Attachments`, `AccountLinking Linking`. Constructor validates: `MaxTextChars` > 0 when set, `Attachments` non-null, no two rules with the same content type (case-insensitive) — `ArgumentException` otherwise. Methods: `ChannelAttachmentRule? FindAttachment(string? contentType)` (ordinal-ignore-case, same semantics as today's `Find`). A static `ChannelCapabilities.Unsupported(ChannelKind kind)` factory (no recall, no cap, no attachments, `Linking = AccountLinking.None`, so neither the QR gate nor the token-disconnect branch fires, exactly as an unknown kind behaves today) used only for an undefined enum value so today's "unknown kind: no rules, recall refused" stays identical. Copy the `Attachments` into a read-only array in the constructor.
   - `ChannelCapabilitiesTable` (`public static class`): private static rows built from the existing named consts — Zalo: `Recall = new(TimeSpan.FromHours(24))`, `MaxTextChars = null`, rules exactly as today (`image/jpeg|png|gif|webp` caption true, `application/pdf` caption false, 25 MiB), `Linking = QrLogin`; Facebook Page: `Recall = null`, `MaxTextChars = 2000`, rules `image/jpeg|png|gif` + `application/pdf` all caption false, 20 MiB, `Linking = AccessToken`. API: `ChannelCapabilities For(ChannelKind kind)` (undefined value returns `ChannelCapabilities.Unsupported(kind)`; never throws), `IReadOnlyList<ChannelCapabilities> All` (the rows in `ChannelKind` order). This file is the ONE place that names `ChannelKind.ZaloPersonal` / `ChannelKind.FacebookPage` as a lookup key. The numeric limits keep living as the public consts on `ChannelAttachmentCapabilities` (task 3) and the table rows reference them, so there is a single number per limit.
3. **`ChannelAttachmentCapabilities`**: delete the private `switch` and the two private rule arrays; `Find(kind, contentType)` becomes `ChannelCapabilitiesTable.For(kind).FindAttachment(contentType)`. Keep the three public consts (same values) and the class summary updated to say it is a compatibility facade over the table whose consts are the shared limits. Do not remove or rename any public member.
4. **Domain policies** (pure: no `Task`, no I/O, no logging, no `TimeProvider`):
   - `OutboundRecallPolicy`: `RecallSubject` drops its first member `Channel` (all other members keep order). `Decide(RecallSubject subject, ChannelCapabilities capabilities, Guid callerMemberId, bool callerCanAssign, DateTimeOffset nowUtc)`. First rule becomes `if (capabilities.Recall is not RecallCapability recall) return ChannelUnsupported;` and the last rule compares with `recall.Window` (strictly greater => `WindowExpired`, as today). Remove the public `ZaloRecallWindow` field and its doc. All other rules and their order unchanged.
   - New `OutboundContentPolicy` (`public static class`, namespace `Nx.Domain.Omnichannel`): `OutboundContentDecision Evaluate(ChannelCapabilities capabilities, string? contentType, long sizeBytes, int bodyLength)` where `OutboundContentDecision` is a small `readonly record struct`/enum pair in the same file: `Rejected`, `Accepted`, `AcceptedWithSplitCaption`. Rules, first match wins, equal to the current inline code: no rule for the content type or `sizeBytes > rule.MaxBytes` => `Rejected`; `splitCaption = bodyLength > 0 && !rule.AllowsCaption`; if `splitCaption && capabilities.MaxTextChars is int max && bodyLength > max` => `Rejected`; else `splitCaption ? AcceptedWithSplitCaption : Accepted`. Text-only sends are not evaluated here (unchanged).
5. **Application**:
   - `MessageActionService.RecallMessageAsync` (`:155`): `ChannelCapabilitiesTable.For(account.Kind)` passed to `OutboundRecallPolicy.Decide`; drop `account.Kind` from the `RecallSubject` call. Keep `ChannelKind = account.Kind` on the connector command (asserted by `OmnichannelRulesBoundaryTests.cs:70`). Update the comment at `:82` ("Zalo.Net exposes no way to remove a reaction") only if it becomes inaccurate; do not change reaction behaviour.
   - `OutboundMessageService` (`:154-171`): replace the inline rule/size/caption/2000 checks with one call to `OutboundContentPolicy.Evaluate(ChannelCapabilitiesTable.For(account.Kind), attachment.ContentType, attachment.SizeBytes, body.Length)`; `Rejected` => `Failed(OpStatus.Invalid)`; `splitCaption = decision == AcceptedWithSplitCaption`. The "before the claim side effect" ordering must stay.
   - `ChannelAccountService`: `:75` becomes `ChannelCapabilitiesTable.For(target.Kind).Linking != AccountLinking.QrLogin` (still `NotFound`); `:192` becomes `ChannelCapabilitiesTable.For(account.Kind).Linking == AccountLinking.AccessToken` with the same body and a comment that token-linked accounts have no connector session. Leave the `ChannelKind = ChannelKind.ZaloPersonal` assignments at `:88,:126` (provider-named QR entry points) and everything in `FacebookPageAccountService` untouched.
6. **Tests that lock the refactor.**
   - `tests/contracts/Nx.Contracts.Tests/ChannelCapabilitiesTableTests.cs`: `Zalo_Row_IsRecall24h_NoTextCap_QrLinking`, `Facebook_Row_IsNoRecall_TextCap2000_AccessTokenLinking`, `Zalo_Attachments_AreFiveRulesWithCaptionOnImages` and `Facebook_Attachments_AreFourRulesNoCaption` (same facts as `ChannelAttachmentCapabilitiesTests`), `EveryDefinedChannelKind_HasExactlyOneRow` (`Enum.GetValues<ChannelKind>()` vs `All`, unique `Kind`), `UndefinedKind_ReturnsUnsupported_WithNoRecallNoRulesAndNoQrLinking`, `Constructor_RejectsDuplicateContentTypesNonPositiveCapAndNonPositiveRecallWindow`, `Capabilities_AreImmutable` (no public setter on any property of `ChannelCapabilities`/`RecallCapability`, by reflection over `GetProperties()` and `SetMethod` being null or init-only).
   - `OutboundRecallPolicyTests`: keep every existing InlineData row and expected value; replace the `ChannelKind channel` column by passing `ChannelCapabilitiesTable.For(channel)` into `Decide` (keep the column as the lookup key so the table rows stay byte-for-byte the same, including the 24 h boundary rows `24 * Hour` => `Allowed`, `24 * Hour + 1` => `WindowExpired`, and the negative-age row). Add `Decide_UsesTheCapabilityWindow_NotAConstant` with a hand-built `ChannelCapabilities` whose `Recall` window is 1 h (age 1 h => Allowed, 1 h + 1 ms => WindowExpired) and one with `Recall = null` => `ChannelUnsupported` — this proves no provider name is consulted.
   - `OutboundContentPolicyTests` (theory, decision table): Zalo png 1 byte + body "" => `Accepted`; Zalo png + body "x" => `Accepted` (caption allowed); Zalo pdf + body "x" => `AcceptedWithSplitCaption`; Zalo webp exactly `ZaloMaxBytes` => `Accepted`, `+1` => `Rejected`; Zalo `image/bmp` => `Rejected`; Zalo pdf + 100 000-char body => `AcceptedWithSplitCaption` (no cap); Facebook png + body of 2000 chars => `AcceptedWithSplitCaption`, 2001 => `Rejected`; Facebook png + body "" => `Accepted`; Facebook webp => `Rejected`; Facebook png `MessengerMaxBytes + 1` => `Rejected`; null content type => `Rejected`; undefined kind (`(ChannelKind)99`) => `Rejected`.
   - `tests/contracts/Nx.Contracts.Tests/ChannelAttachmentCapabilitiesTests.cs`: keep all existing assertions; add `Find_DelegatesToTheTable_ForEveryKindAndContentType` (for every row in `ChannelCapabilitiesTable.All` and every rule, `ChannelAttachmentCapabilities.Find` returns an equal rule).
   - `OmnichannelContractHygieneTests.OmnichannelContractsHaveNoLogicClasses`: expected exported static classes become `[ChannelAttachmentCapabilities, ChannelCapabilitiesTable, OmnichannelOpCode]` (ordinal-sorted), comment names both as pure data tables with no I/O. Also assert `ChannelCapabilitiesTable` and its siblings in `Nx.Contracts.Omnichannel` reference no `System.Threading.Tasks` type: reflect over their public/private members' return and parameter types and assert none is `Task`/`ValueTask`.
   - `OmnichannelMessageActionServiceTests.cs:267`: replace `OutboundRecallPolicy.ZaloRecallWindow` with `ChannelCapabilitiesTable.For(ChannelKind.ZaloPersonal).Recall!.Window`.
   - `OmnichannelRulesBoundaryTests.OutboundRecallPolicy_IsPureStaticDomainPolicy_AndRulesLiveOnlyThere`: remove the `ZaloRecallWindow` field assertion; add `Assert.Null(type.GetField("ZaloRecallWindow"))`, assert `Decide`'s parameters contain a `ChannelCapabilities` and `RecallSubject` has no `ChannelKind` member (reflection), keep the service text assertions. Add `OutboundContentPolicy_IsPureStaticDomainPolicy_AndOutboundMessageServiceDelegatesToIt` (static class, `Evaluate` exists, `OutboundMessageService.cs` text contains `OutboundContentPolicy.Evaluate(` and does NOT contain `MessengerMaxTextChars`, `AllowsCaption`, or `ChannelKind.FacebookPage`).
   - New `tests/architecture/Nx.Architecture.Tests/ChannelKindSwitchGuardTests.cs` (repo-text style via `RepositoryLayout.Root`, scan `*.cs` under `server/Nx.Domain` and `server/Nx.Application`, skip `obj/` and `bin/`):
     - `DomainAndApplication_DoNotBranchOnChannelKind_OutsideTheAllowList`: regex-fail on `ChannelKind\.\w+\s*(==|!=|=>|\))` where it is used as a comparison, `(==|!=)\s*ChannelKind\.\w+`, `\bis\s+(not\s+)?ChannelKind\.`, `\bcase\s+ChannelKind\.`, and any `switch` expression/statement whose arms are `ChannelKind.` members. Plain assignments (`Kind = ChannelKind.X`, `ChannelKind = ChannelKind.X`, property defaults) are NOT branches and must pass. Allow-list (exact repo-relative paths, each with a one-line reason in the test): `contracts` is out of this scan; `server/Nx.Application/Omnichannel/Accounts/FacebookPageAccountService.cs` (the provider-specific Facebook onboarding service, `:93,:119`). The table file is in `contracts/` and is not scanned; a separate test below pins it.
     - `OnlyTheCapabilityTable_NamesKindsAsLookupKeys_InContracts`: scan `contracts/Nx.Contracts.Omnichannel` for `ChannelKind\.(ZaloPersonal|FacebookPage)` and require every hit to be in `Capabilities/ChannelCapabilitiesTable.cs` or `Accounts/ChannelKind.cs` (the definition and XML docs).
     - `CapabilityPolicies_AreFreeOfAsyncAndIo`: `OutboundRecallPolicy.cs`, `OutboundContentPolicy.cs` and every file in `contracts/Nx.Contracts.Omnichannel/Capabilities` contain none of `Task`, `async `, `await `, `System.IO`, `ILogger`, `TimeProvider`.
     - `AddingAPlatform_NeedsOnlyATableRow`: using reflection, assert that for every `ChannelKind` value `ChannelCapabilitiesTable.For(kind)` is not the `Unsupported` instance (`Equals(ChannelCapabilities.Unsupported(kind))` is false) — a new enum value without a row fails here.

## Constraints

- Skills: `omnichannel` (policies are pure Domain; no auto-friend/bot behaviour touched), `csharp-aot` (static tables, explicit `new`, no reflection in production code, `this.` on instance members, explicit types, 2-line header, XML docs), `testing`, `do-not-do`, `review-gates`.
- The plausible wrong fix: sending capabilities over the wire or adding fields to `ChannelAccountWire`. Do not; the table is compiled in on both sides and the wire manifest must stay byte-identical (`tests/contracts/Nx.Contracts.Tests/wire-manifest.v1.txt` and `wire-dto-manifest.v1.txt` unchanged; if a golden test fails, a wire type changed by mistake).
- Second wrong fix: putting the table in `server/Nx.Domain`. Clients and satellites cannot reference Domain; the table must stay in `Nx.Contracts.Omnichannel`.
- Do not rename `ChannelAttachmentCapabilities`, its consts or `Find`, and do not edit any client, connector, Handlers, Host, Infrastructure or wasm file; a compile error there means a public member was removed by mistake.
- Do not add `ReplyWindow`, `Reactions`, `QuoteReply`, typing, edit or badge/display-name fields: no consumer exists in Domain/Application yet (the Messenger reply window and reaction palette are P-B/P-D work).
- Do not change reaction, edit, QR-login or disconnect behaviour, error codes or `OpStatus` results.
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue, not an ad-hoc change.

## Definition of done

- [ ] `ChannelCapabilitiesTable.For(ChannelKind.ZaloPersonal)` has `Recall.Window == TimeSpan.FromHours(24)`, `MaxTextChars == null`, `Linking == AccountLinking.QrLogin`, 5 attachment rules; `For(ChannelKind.FacebookPage)` has `Recall == null`, `MaxTextChars == 2000`, `Linking == AccountLinking.AccessToken`, 4 rules (`ChannelCapabilitiesTableTests` passes).
- [ ] `OutboundRecallPolicyTests.Decide_FollowsTheDecisionTable` passes with every pre-existing row and expected value unchanged; `Decide_UsesTheCapabilityWindow_NotAConstant` passes.
- [ ] `OutboundContentPolicyTests` passes (Facebook 2000 => `AcceptedWithSplitCaption`, 2001 => `Rejected`; Zalo pdf + long body => `AcceptedWithSplitCaption`), and `OmnichannelOutboundAttachmentGateTests.SendChannelMessage_MessengerCaptionOver2000_ReturnsInvalid` passes unmodified.
- [ ] The three task-1 characterization tests passed BEFORE the refactor and pass after; `ChannelAccountServiceFacebookDisconnectTests` pre-existing tests pass unmodified.
- [ ] `ChannelKindSwitchGuardTests` passes, and temporarily adding `if (account.Kind == ChannelKind.FacebookPage)` to `MessageActionService.cs` makes `DomainAndApplication_DoNotBranchOnChannelKind_OutsideTheAllowList` fail (verify once, then revert).
- [ ] `OutboundRecallPolicy.ZaloRecallWindow` no longer exists; `git grep -n "ZaloRecallWindow" -- server contracts tests` returns nothing.
- [ ] `tests/contracts/Nx.Contracts.Tests/wire-manifest.v1.txt` and `wire-dto-manifest.v1.txt` are unchanged and their golden tests pass.
- [ ] `satellites/`, `ui/`, `app/`, `client/`, `wasm/`, `server/Nx.Handlers`, `server/Nx.Host`, `server/Nx.Infrastructure` have zero modified files (`git diff --stat origin/master` shows only Declared paths).
- [ ] All `Verification` commands exit `0` with `0 Warning(s), 0 Error(s)`.

## Verification

```pwsh
# Run sequentially, never in parallel; target .csproj files directly.
dotnet build contracts/Nx.Contracts.Omnichannel/Nx.Contracts.Omnichannel.csproj -c Release
dotnet build server/Nx.Application/Nx.Application.csproj -c Release
dotnet test tests/contracts/Nx.Contracts.Tests/Nx.Contracts.Tests.csproj -c Release --verbosity minimal
dotnet test tests/server/Nx.Application.Tests/Nx.Application.Tests.csproj -c Release --verbosity minimal
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
# Compile-compat of untouched consumers (must still build with zero edits):
dotnet build ui/Nx.UI.ViewModels/Nx.UI.ViewModels.csproj -c Release
dotnet build satellites/Nx.Connector.Messenger/Nx.Connector.Messenger.csproj -c Release
```

(`Nx.Application.Tests` Testcontainers integration tests need Docker and run only in CI; the non-Docker tests above must pass locally.)

## Out of scope

- Any client, `Nx.Shell`, `Nx.UI.*`, connector, Sidecar, Host dispatch (`InboundEventProcessor`, `OmnichannelEventRelay`), Handlers mapper, Infrastructure or wasm change (P-B, P-C, P-D, and the portal prompts after 298/300).
- Renaming `ConnectorCommandKind.StartQrLogin`/`CancelQrLogin`, Zalo-named packets, or `ExternalChannelKind`.
- Replacing the remaining literal assignments `ChannelKind = ChannelKind.ZaloPersonal` in `ChannelAccountService` (`:88,:126`) or `FacebookPageAccountService`; a `ChannelAccount` aggregate and provider-id value objects (later DDD follow-up).
- Server-side length limit for text-only Messenger sends (not enforced today; a behaviour change needs its own prompt).
- Any wire field, DB column or migration.
