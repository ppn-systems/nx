# 208 — Report a message as PartiallySent when one outbound part was delivered and another failed permanently

> **Type:** feat
> **Scope:** `shared: omnichannel delivery state` (contract enum + manifest, server state computation, client mapping, localized label)
> **Depends on:** 183 (merged: part jobs, migration `0017`). Independent of the agent availability prompt: it must not touch agent availability, routing or load code.
> **Declared paths:**
> - `contracts/Nx.Contracts.Omnichannel/Inbox/DeliveryState.cs`
> - `tests/contracts/Nx.Contracts.Tests/wire-dto-manifest.v1.txt`
> - `tests/contracts/Nx.Contracts.Tests/OmnichannelContractHygieneTests.cs`
> - `server/Nx.Infrastructure/Persistence/SqlEnumValues.cs`
> - `server/Nx.Infrastructure/Persistence/Omnichannel/OmnichannelSql.cs`
> - `tests/server/Nx.Server.TestDoubles/InMemoryOmnichannelStore.cs`
> - `tests/server/Nx.Application.Tests/OmnichannelOutboundPartsStoreIntegrationTests.cs`
> - `ui/Nx.UI.Core/Models/MessageDeliveryState.cs`
> - `app/Nx.Shell/Services/OmnichannelModelMapper.cs`
> - `ui/Nx.UI.ViewModels/Timeline/TimelineEntryProjector.cs`
> - `ui/Nx.UI.Core/Resources/Strings.resx`
> - `ui/Nx.UI.Core/Resources/Strings.en.resx`
> - `ui/Nx.UI.Core/Localization/LocalizationService.Strings.cs`
> - `tests/app/Nx.UI.Tests/OmnichannelDeliveryStateMappingTests.cs` (new)

## Context

Prompt 183 split an outbound message that carries a file and a caption into two ordered part jobs (attachment, then text) and, by its decision 4, reported any permanent part failure as `DeliveryState.Failed` while deferring a `PartiallySent` value to a follow-up (`docs/execution/183-omnichannel-text-with-attachment-delivery.md:48`, `:141`). An agent whose file reached the customer but whose caption failed now sees a plain "failed" message and may resend the file, which the customer then receives twice. This prompt adds `DeliveryState.PartiallySent`, computes it on the server when at least one send part is `Sent` and the message fails permanently, maps it in the Avalonia client, and localizes the label. No packet, no opcode and no migration are added.

## Findings

- Verified: the enum is `None=0, Pending=1, Sent=2, Failed=3` (a `byte`) — `contracts/Nx.Contracts.Omnichannel/Inbox/DeliveryState.cs`; the golden DTO manifest pins it on one line, `enum Nx.Contracts.Omnichannel.DeliveryState : Byte | None=0 | Pending=1 | Sent=2 | Failed=3` — `tests/contracts/Nx.Contracts.Tests/wire-dto-manifest.v1.txt:64`. `ChannelMessageWire` carries the field as `11:DeliveryState:DeliveryState` (same file, line 24), so no DTO shape change, only the enum member list.
- Verified: no database constraint exists on `omni_message.delivery_state`: the baseline only declares `delivery_state smallint NOT NULL` with the comment `-- delivery_state: 0 none, 1 pending, 2 sent, 3 failed` (`server/Nx.Infrastructure/Migrations/Scripts/0001_baseline.sql:853`, `:868`); a grep of `server/Nx.Infrastructure/Migrations/Scripts/*.sql` finds no `CHECK` on it (only `ck_omni_outbound_job_part` on the job table, `0017_outbound_job_part.sql:11`). Therefore **no migration `0020` is needed**; the stale baseline comment is not edited (applied migration).
- Verified: permanent failure of a send job reaches the message through two SQL statements, both unconditional `Failed`: `MarkMessageFailed` (`OmnichannelSql.cs:619-623`, called from `PostgresOutboundJobStore.FailOutboundJobAsync` at `PostgresOutboundJobStore.cs:242`) and `MarkMessagesFailed` (`OmnichannelSql.cs:605-609`, guard `delivery_state <> Sent`, called from the stale-job sweep at `PostgresOutboundJobStore.cs:353`). Both run in the same transaction as the job update, and `FailDependentTextParts` (`OmnichannelSql.cs:590-595`) runs after them, so a decision based on "does a `Sent` send job exist" is unaffected by that ordering. `MarkMessageSent` keeps `Pending` after the attachment part (`OmnichannelSql.cs:513-515`, `$5` false), `MarkMessageDelivered` sets `Sent` only when no send job is in another state (`OmnichannelSql.cs:579-587`).
- Verified: attachment-first order means: attachment `Sent` + text `Failed` is the partial case; attachment `Failed` makes the text job `Failed` with `previous_part_failed` without ever being sent, so the message has no `Sent` job and stays `Failed` — `OmnichannelSql.cs:590-595`, existing test `AttachmentPartFailedPermanently_FailsTextPartAndMessage` (`OmnichannelOutboundPartsStoreIntegrationTests.cs:118-128`). The case "attachment `Sent`, text `Failed`" is asserted today as `Failed` by `TextPartFailedPermanently_MessageFailedAndAttachmentJobStaysSent` (`OmnichannelOutboundPartsStoreIntegrationTests.cs:131-146`, assertion at `:144`); that assertion changes. A stale attachment part with an unknown outcome (`send_outcome_unknown`) is `Failed`, not `Sent`, so `StaleStartedAttachmentPart_...` (`:149-162`) stays `Failed`.
- Verified: SQL enum literals are pinned to C# enum values by reflection: a `SqlEnumValues` fragment must be named `<EnumType><Member>` and equal the member's number — `tests/server/Nx.Application.Tests/SqlEnumValuesPinTests.cs:16-40`; current fragments are `DeliveryStateSent = "2"`, `DeliveryStateFailed = "3"` — `server/Nx.Infrastructure/Persistence/SqlEnumValues.cs:70-71`. The new fragment must be `DeliveryStatePartiallySent = "4"`; the existing lint (`SqlEnumLiteralLintTests`) forbids bare literals in SQL, so use the fragment.
- Verified: the SQL file is at 864 lines against a hard cap of 900 — `wc -l OmnichannelSql.cs` = 864, `tests/architecture/Nx.Architecture.Tests/OmnichannelPersistenceStructureTests.cs:165`. The change below adds about 10 lines; the cap is not raised.
- Verified: the in-memory store mirrors the SQL in `FailOutboundJobAsync`: `m.DeliveryState == Sent ? m : m with { DeliveryState = Failed }` — `tests/server/Nx.Server.TestDoubles/InMemoryOmnichannelStore.cs:892`; the stale sweep is not simulated (`ReclaimStaleOutboundJobsAsync` throws `NotSupportedException`, `InMemoryOmnichannelStore.cs:922-929`), so line 892 is the only place that sets `Failed`.
- Verified: server mapping passes the enum through unchanged — `server/Nx.Handlers/Internal/OmnichannelWireMapper.cs:72`, `server/Nx.Infrastructure/Persistence/Omnichannel/OmnichannelDataReaderMapper.cs:99` (`(DeliveryState)(byte)reader.GetInt16(13)`), `client/Nx.Socket/Session/SocketSession.Omnichannel.cs:242`. No edit needed there.
- Verified: the client folds the enum into `MessageDeliveryState` (`Sent=1, Seen=2, Failed=3`, `ui/Nx.UI.Core/Models/MessageDeliveryState.cs`) at exactly one place: `DeliveryState = m.DeliveryState == DeliveryState.Failed ? MessageDeliveryState.Failed : MessageDeliveryState.Sent` — `app/Nx.Shell/Services/OmnichannelModelMapper.cs:122-124`. Without a change `PartiallySent` would silently render as `Sent`.
- Verified: the glyph and the bottom pill are the only renderers of the state: `FormatDeliveryGlyph` (`Sent "✓"`, `Seen "✓✓"`, `Failed "!"`) and `FormatBottomDeliveryLabel` (`Failed => "! " + loc.DeliveryPillSendingLabel`) — `ui/Nx.UI.ViewModels/Timeline/TimelineEntryProjector.cs:346-363`. Other consumers compare only against `Sent` (`ReactionBarBuilder.cs:30`, `SeenByProjector.cs:89`, `ChannelReactionSessionService.cs:65`) or only against `Failed` for strangers in chat (`WorkspaceViewModel.Composer.cs:66`, chat path, unrelated), so a new value is "not Sent" for them: a partially sent message cannot be reacted to or marked seen, which is the intended conservative behaviour. `TimelineEntryProjector` is `internal` (`:20`), so it is not reachable from tests without a seam; it is verified by the mapper test plus build, see Tasks.
- Verified: localization keys are `<data name=... xml:space="preserve">` pairs in `ui/Nx.UI.Core/Resources/Strings.resx` (vi-VN default; `DeliveryPillSentLabel` = "Đã gửi", `DeliveryPillSeenLabel` = "Đã xem", `DeliveryPillSendingLabel` = "Đang gửi", lines 1689-1697), mirrored in `Strings.en.resx`, and exposed as `public string X => this.Get(nameof(this.X));` in `ui/Nx.UI.Core/Localization/LocalizationService.Strings.cs:1297-1304`. `LocalizationResxTests.StringsResx_VietnameseAndEnglish_HaveExactKeyAndPlaceholderParity` enforces vi/en key parity (`tests/app/Nx.UI.Tests/LocalizationResxTests.cs:22`).
- Verified (retry decision): there is no retry or resend action for a failed outbound omnichannel message anywhere in `ui/Nx.UI.ViewModels` or `app/Nx.Shell` (a grep for `retry`/`resend` finds only unrelated hydrators and gates), and 183 lists "a manual resend failed part action" as out of scope (`docs/execution/183-…md`, Out of scope, bullet 3). **Retry of the failed part is out of scope** (it would need a new packet and handler plus client UI, and the rule is no speculative contracts).
- Suspected: `ShowcaseWorkspaceSession`/`ShowcaseSeedCatalog` set `MessageDeliveryState` values (`ui/Nx.UI.Showcase/ShowcaseWorkspaceSession.cs:216,258`); they compile unchanged because the new member is additive. Confirm by building `app/Nx.Desktop`'s dependency chain via the `Nx.Shell` build (no edit expected).

## Tasks

1. **Contract.** In `contracts/Nx.Contracts.Omnichannel/Inbox/DeliveryState.cs` add `PartiallySent = 4` with the summary `At least one part of the message reached the provider and another part failed permanently.` Keep existing values unchanged. In `tests/contracts/Nx.Contracts.Tests/wire-dto-manifest.v1.txt` change line 64 to `enum Nx.Contracts.Omnichannel.DeliveryState : Byte | None=0 | Pending=1 | Sent=2 | Failed=3 | PartiallySent=4`. Do not touch `wire-manifest.v1.txt`, `WireProtocol.Version` or any packet. Add to `OmnichannelContractHygieneTests.cs` a test `DeliveryState_PartiallySent_HasWireValue4AndKeepsExistingValues` asserting `(byte)DeliveryState.PartiallySent == 4`, `Sent == 2`, `Failed == 3`.
2. **SQL fragment.** In `server/Nx.Infrastructure/Persistence/SqlEnumValues.cs` add `public const string DeliveryStatePartiallySent = "4";` directly after `DeliveryStateFailed`.
3. **Server state computation.** In `server/Nx.Infrastructure/Persistence/Omnichannel/OmnichannelSql.cs`:
   - `MarkMessageFailed` (`$1` organization, `$2` message): set `delivery_state` to `{DeliveryStatePartiallySent}` when `EXISTS (SELECT 1 FROM omni_outbound_job AS j WHERE j.organization_id = $1 AND j.message_id = $2 AND j.kind = {OutboundJobKindSend} AND j.state = {OutboundJobStateSent})`, else `{DeliveryStateFailed}`.
   - `MarkMessagesFailed` (`$1` organization, `$2` message id array): same `CASE` with the `EXISTS` correlated on `m.id` (alias the table `m`, keep the guard `m.delivery_state <> {DeliveryStateSent}` and `m.id = ANY($2)`).
   - Put the shared `EXISTS` text in one private `const string` interpolated into both statements so the rule lives in one place; keep the file at or below 900 lines (it must stay at most 900, never raise `OmnichannelPersistenceStructureTests`). Use only `SqlEnumValues` fragments, no bare numeric literals. No change to `PostgresOutboundJobStore.cs` (its call sites and parameters are unchanged).
4. **In-memory double.** In `tests/server/Nx.Server.TestDoubles/InMemoryOmnichannelStore.cs` change the permanent-failure path (`:892`) only (the stale sweep is not simulated): result is `PartiallySent` when any send job of the message has `State == OutboundJobState.Sent`, otherwise `Failed`; a message already `Sent` is left unchanged.
5. **Real-database tests (CI only).** In `OmnichannelOutboundPartsStoreIntegrationTests.cs`: change the assertion at `:144` to `DeliveryState.PartiallySent` and rename the test to `TextPartFailedPermanently_MessagePartiallySentAndAttachmentJobStaysSent`; keep `AttachmentPartFailedPermanently_FailsTextPartAndMessage` and `StaleStartedAttachmentPart_...` asserting `Failed`; add `StaleStartedTextPart_AfterAttachmentSent_MessagePartiallySent` (complete the attachment job, claim and `MarkOutboundSendStartedAsync` the text job, run `ReclaimStaleOutboundJobsAsync` with zero leases as the existing stale test does, expect `PartiallySent`). Executors have no Docker; these run in CI.
6. **Client model and mapping.** Add `PartiallySent = 4` to `ui/Nx.UI.Core/Models/MessageDeliveryState.cs` (summary: some parts delivered, a later part failed permanently). In `OmnichannelModelMapper.MapMessage` (`:122-124`) map `Failed` to `Failed`, `PartiallySent` to `PartiallySent`, everything else to `Sent` with a `switch` expression.
7. **Rendering and text.** In `TimelineEntryProjector.cs` add `MessageDeliveryState.PartiallySent` cases: glyph `"!"`, label `"! " + loc.DeliveryPillPartiallySentLabel`. Add key `DeliveryPillPartiallySentLabel` to `Strings.resx` (vi-VN: `Gửi một phần`) and `Strings.en.resx` (en-US: `Partially sent`) right after `DeliveryPillSendingLabel`, and the matching property with a `<summary>` in `LocalizationService.Strings.cs` after `DeliveryPillSendingLabel`. No other file, view or AXAML changes.
8. **Client test.** New `tests/app/Nx.UI.Tests/OmnichannelDeliveryStateMappingTests.cs` (same construction pattern as `OmnichannelReactionMappingTests.cs:55`, which calls `OmnichannelModelMapper.MapMessage`) with `[Theory]` `MapMessage_DeliveryState_MapsToClientState` over `Pending -> Sent`, `Sent -> Sent`, `Failed -> Failed`, `PartiallySent -> PartiallySent`. Add `[Fact] DeliveryPillPartiallySentLabel_IsLocalizedInBothCultures` that resolves the key through the same `ResourceManager` approach used in `LocalizationResxTests.cs:22-26` and asserts vi `Gửi một phần` and en `Partially sent`; key parity is already enforced by the existing parity test.

## Constraints

- `do-not-do`, `review-gates`, `omnichannel`, `csharp-aot`, `testing`, `avalonia-client`. Dev phase: golden DTO manifest updated in this PR, `WireProtocol.Version` stays `1`, no new packet, no migration (no constraint exists to extend).
- Never edit an applied migration (including the stale `-- delivery_state: 0 none, 1 pending, 2 sent, 3 failed` comment in `0001_baseline.sql`); do not add `0020` just for a comment.
- No retry or resend action, no new C2S/S2C packet, no change to `PostgresOutboundJobStore.cs`, connectors, `Startup.cs`, `Program.cs`, `WorkspaceViewModel*` or `SocketWorkspaceSession*`; no architecture budget raised (`OmnichannelSql.cs` at most 900 lines).
- Plausible wrong fix: deriving `PartiallySent` in C# or in the client from job rows or from "has attachment and failed". The client never sees job rows and the rule must be one atomic SQL decision in the same transaction as the job failure; a C# read-then-write would race the dependent-part failure. The second wrong fix is a `CHECK` migration for a column that has none.
- Wording: write "Organization" in full everywhere; no `Nx` type prefixes; 2-line PPN Systems Apache-2.0 header on the new file; explicit types, `this.` on instance members.
- Stay strictly inside `Declared paths`; any other required edit is a blocker issue, not an ad-hoc change.

## Definition of done

- [ ] `DeliveryState.PartiallySent` has numeric value `4` and `wire-dto-manifest.v1.txt:64` reads exactly `... | Failed=3 | PartiallySent=4`; `WireManifestGoldenTests`/`WireDtoManifestGoldenTests` pass; `wire-manifest.v1.txt` is byte-identical to master.
- [ ] `SqlEnumValues.DeliveryStatePartiallySent == "4"` and `SqlEnumValuesPinTests` passes; `SqlEnumLiteralLintTests` passes.
- [ ] `OmnichannelSql.cs` is at most 900 lines and `OmnichannelPersistenceStructureTests` passes unchanged; no migration file is added or changed.
- [ ] CI-only: `TextPartFailedPermanently_MessagePartiallySentAndAttachmentJobStaysSent` observes `PartiallySent` with attachment job state `3` (Sent) and provider id `prov-file`; `AttachmentPartFailedPermanently_FailsTextPartAndMessage` and `StaleStartedAttachmentPart_FailsAsSendOutcomeUnknownAndNeverRequeues` still observe `Failed`; `StaleStartedTextPart_AfterAttachmentSent_MessagePartiallySent` observes `PartiallySent`.
- [ ] A whole (part 0) message that fails permanently and a message with no `Sent` send job still end `Failed` (`OmnichannelOutboundFailGuardStoreIntegrationTests` unchanged and green in CI).
- [ ] `OmnichannelDeliveryStateMappingTests.MapMessage_DeliveryState_MapsToClientState` passes for all four rows; the localization fact passes with vi `Gửi một phần` and en `Partially sent`; `LocalizationResxTests` parity passes.
- [ ] Every command under Verification exits `0` with `0 Warning(s), 0 Error(s)`.

## Verification

```pwsh
# Run sequentially. Never run dotnet build/test in parallel and never target Nx.sln.
dotnet build contracts/Nx.Contracts.Omnichannel/Nx.Contracts.Omnichannel.csproj -c Release
dotnet build server/Nx.Infrastructure/Nx.Infrastructure.csproj -c Release
dotnet build app/Nx.Shell/Nx.Shell.csproj -c Release
# Local runs skip the Testcontainers classes; CI runs them.
dotnet test tests/contracts/Nx.Contracts.Tests/Nx.Contracts.Tests.csproj -c Release --verbosity minimal
dotnet test tests/server/Nx.Application.Tests/Nx.Application.Tests.csproj -c Release --verbosity minimal --filter "FullyQualifiedName!~IntegrationTests"
dotnet test tests/app/Nx.UI.Tests/Nx.UI.Tests.csproj -c Release --verbosity minimal
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
```

## Out of scope

- A retry/resend action for the failed part (no existing retry action to extend; it needs a packet, handler and UI, tracked separately).
- Per-part status in the UI (which part failed, error text), a status for multi-attachment sends, and any change to `FailDependentTextParts`, connector senders or job claim logic.
- Agent availability, routing, load counts, push notifications, the wasm portal, and the baseline migration comment.
