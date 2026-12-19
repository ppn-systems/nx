# 184 — Close the non-blocking review follow-ups of C2S bounds (#247) and outbound attachments (#249)

> **Coordinator decisions (binding):**
> 1. Do NOT raise any wire bound. Drop the `WireBounds.TextSlack` change to `SignInWithPassword.MaxOrganizationSlug`, `MaxEmail` and `AuthenticateSession.MaxSessionToken` and leave `c2s-bounds.v1.txt` and `C2SBoundsDomainTieTests.cs` unchanged. Instead, the clients must trim before sending: `LoginScreen` (portal) and the app sign-in path must trim slug, email and session token before building the packet, so whitespace can never push a valid value over the exact bound. Add a test for the portal trim. Do not touch `ComposerLimits.cs`.
> 2. Tasks 6-7 (new guard tests) stay as written.
> 3. Never write the abbreviation "Org" in any name; use "Organization".
> 4. Stay out of files owned by prompt 182 (reactions, mentions, ComposerLimits, ClientGuardCoverageTests, TagSessionService, ChannelContactMergeService) and prompt 183 (Messenger/Zalo outbound pipeline and outbox SQL).


> **Type:** test
> **Scope:** `contracts/identity` (sign-in wire slack), `wasm/portal` (sign-in input limits), `ui/viewmodels` (two new guard tests + two limit consts), `tests`
> **Depends on:** none (177 and 181 are merged on `origin/master`)
> **Declared paths:**
> - `contracts/Nx.Contracts.Identity/C2S/SignInWithPassword.cs`
> - `contracts/Nx.Contracts.Identity/C2S/AuthenticateSession.cs`
> - `tests/contracts/Nx.Contracts.Tests/c2s-bounds.v1.txt`
> - `tests/server/Nx.Application.Tests/C2SBoundsDomainTieTests.cs`
> - `wasm/Nx.Web.ViewModels/Screens/LoginScreen.cs`
> - `wasm/Nx.Web/Layout/LoginForm.razor`
> - `tests/wasm/Nx.Web.Tests/PortalLimitGuardTests.cs`
> - `ui/Nx.UI.ViewModels/Composer/ComposerLimits.cs` (only the `OrganizationSlug` and `Email` constants and their doc comments)
> - `tests/app/Nx.UI.Tests/WorkspaceRoomLabelGuardTests.cs` (new)
> - `tests/app/Nx.UI.Tests/OmnichannelAssigneeBoundTests.cs` (new)

## Context

The reviews of merged PR #247 (prompt 177, C2S bounds) and PR #249 (prompt 181, omnichannel outbound attachments) left non-blocking nits. This prompt turns the ones still real on `origin/master` into one small slice: wire slack for the trimmed sign-in fields, exact portal/client input limits for those same fields, and two missing guard tests. It adds no packet, opcode or migration, raises no service limit and no architecture budget, and `WireProtocol.Version` stays `1`. Wire consts are tied to service limits by the rule already used in 177 (`WireBounds.TextSlack` on top of the service limit for any field the service trims before checking).

## Findings

Verified against `origin/master` 848c8eda:

- Sign-in fields are trimmed by the service before its length check, but their wire bounds are exact: `SignInWithPassword.MaxOrganizationSlug = 48` (`contracts/Nx.Contracts.Identity/C2S/SignInWithPassword.cs:22`), `MaxEmail = 254` (`:25`), `AuthenticateSession.MaxSessionToken = 128` (`contracts/Nx.Contracts.Identity/C2S/AuthenticateSession.cs:22`). `MaxDeviceName` already uses `80 + WireBounds.TextSlack` (`SignInWithPassword.cs:31`). The service side is `IdentityValidationPolicy.NormalizeSlug` (`server/Nx.Domain/Identity/IdentityValidationPolicy.cs:44-45`, trims then `IsValidSlug` checks `MaxSlugLength`), `MaxEmailLength = 254` (`:36`), and `private const int MaxTokenLength = 128` in `server/Nx.Application/Identity/SessionToken.cs:23`. `MaxPassword = 256` stays exact: `IsValidPassword` (`IdentityValidationPolicy.cs:81`) does not trim.
- The tie rows are exact (`false` flag) for these three: `tests/server/Nx.Application.Tests/C2SBoundsDomainTieTests.cs:50` (SessionToken), `:60` (OrganizationSlug), `:61` (Email). Rows for trimmed fields elsewhere use `true` (e.g. `:94` `ProvisionMember.Email`).
- Golden lines: `tests/contracts/Nx.Contracts.Tests/c2s-bounds.v1.txt:19` (`AuthenticateSession.SessionToken ... const=128`), `:35` (Email `254`), `:36` (OrganizationSlug `48`), `:37` (Password `256`, unchanged).
- The portal sign-in form already binds `maxlength` to the wire consts: `wasm/Nx.Web/Layout/LoginForm.razor:17,22,26`, pinned by `tests/wasm/Nx.Web.Tests/PortalLimitGuardTests.cs:149` (`SignIn_Fields_MaxLength_MatchContract`, asserts 48/254/256). `LoginScreen` trims slug and email before sending (`wasm/Nx.Web.ViewModels/Screens/LoginScreen.cs:62`). So adding slack to the wire consts would silently raise the typed-input limit to 112/318 unless the form is decoupled from the wire consts. The same coupling exists in the Avalonia client: `ui/Nx.UI.ViewModels/Composer/ComposerLimits.cs:96` (`OrganizationSlug = SignInWithPassword.MaxOrganizationSlug`) and `:99` (`Email = SignInWithPassword.MaxEmail`), bound as `MaxLength` in `ChooseServerView.axaml` and pinned by `tests/app/Nx.UI.Tests/ComposerLimitsTests.cs:203-204`.
- Portal precedent for a literal service-exact input limit: `ProvisionDraft.MaxEmailLength` equals 254 (`PortalLimitGuardTests.cs:94`).
- `WorkspaceViewModel.ToggleRoomLabelCoreAsync` guards the non-omnichannel branch with `ComposerLimits.SelectionFits(assignedIds.Count, ComposerLimits.MaxLabelsPerRoom)` and returns `OpStatus.Invalid` without calling `_session.SetRoomLabelsAsync` (`ui/Nx.UI.ViewModels/Workspace/WorkspaceViewModel.Details.cs:241`); on non-`Ok` it restores the previous assignment (`:249-252`). No test covers this branch (`grep -rn "SetRoomLabelsAsync" tests` finds none that exercises the over-bound path); only `ComposerLimitsTests.LabelLimits_MatchContracts` (`tests/app/Nx.UI.Tests/ComposerLimitsTests.cs:244`) asserts `SelectionFits` arithmetic. `MaxLabelsPerRoom = 32` (`SetRoomConversationLabels.MaxLabelIds`, `contracts/Nx.Contracts.Chat/C2S/SetRoomConversationLabels.cs:22`).
- `OmnichannelAssignmentViewModel.ApplyAssigneesAsync` returns before `_session.SetOmnichannelAssigneesAsync` when `!SelectionFits(nextIds.Count, ComposerLimits.MaxAssignees)` (`ui/Nx.UI.ViewModels/Workspace/OmnichannelAssignmentViewModel.cs:350`); `MaxAssignees = SetConversationAssignees.MaxAssigneeMemberIds = 20` (`ComposerLimits.cs:39`, `contracts/Nx.Contracts.Omnichannel/C2S/SetConversationAssignees.cs:22`). Only `SelectionFits` arithmetic is asserted (`ComposerLimitsTests.cs:82-83`); no test drives `AssignToMeCommand` over the bound. Reusable fixtures: `ChannelVmFixture.CreateSession(...)` / `OpenAsync(...)` in `tests/app/Nx.UI.Tests/OmnichannelTagsWiringTests.cs:131,182`, and the room/permission setup pattern in `tests/app/Nx.UI.Tests/OmnichannelAccountManagerAssignTests.cs:31-58`.

Already fixed on master, DROPPED (do not redo):

- `UpdateContact` phone over 32 trimmed chars is rejected (`server/Nx.Application/Omnichannel/Inbox/InboxService.cs:111`) and the `UpdateContact.MaxPhone` doc already names `IdentityValidationPolicy.MaxPhoneNumberLength` (`contracts/Nx.Contracts.Omnichannel/C2S/UpdateContact.cs:24`).
- Portal sign-in `maxlength` from contract consts and `SignIn_Fields_MaxLength_MatchContract` exist (see above); only its expected values change here.
- Label upsert guard: `ConversationLabelManagerViewModel` blocks over `MaxRoomsPerLabel` (`ui/Nx.UI.ViewModels/Workspace/ConversationLabelManagerViewModel.cs:340`) and `ComposerLimitsTests.LabelManager_SaveWithOver1000Rooms_IsBlockedBeforeAnyPacket_1000Passes` (`ComposerLimitsTests.cs:219`) covers it, including the 1000-passes case.
- #249 nits: `ChannelRoom_AlreadyUnavailable_FailsWithoutNetworkCall` exists (`tests/app/Nx.UI.Tests/Session/AttachmentSessionServiceTests.cs:124`); the note-mode comment was added in `AttachmentSessionService`; the `_org` identifier rename was done.

Real but NOT done here (owned elsewhere): the `CallTimeout * 2` Messenger attachment deadline pin lives in the Messenger outbound send pipeline and its tests (`tests/satellites/Nx.Connector.Messenger.Tests/MessengerOutboundAttachmentTests.cs:207-209`), owned by prompt 183; mention-cap silent truncation and the assignee/mention client coverage test file are owned by prompt 182.

Suspected: none.

## Tasks

1. **Wire slack for trimmed sign-in fields.** In `SignInWithPassword.cs` set `MaxOrganizationSlug = 48 + WireBounds.TextSlack` and `MaxEmail = 254 + WireBounds.TextSlack`; update their `<summary>` docs to "must equal `IdentityValidationPolicy.MaxSlugLength` / `MaxEmailLength` plus `WireBounds.TextSlack` (the service trims before checking)" (same wording as `MaxDeviceName`). Leave `MaxPassword = 256` and `MaxDeviceName` unchanged. In `AuthenticateSession.cs` set `MaxSessionToken = 128 + WireBounds.TextSlack` with the matching doc. Do not touch any `Validate` body.
2. **Golden file.** Edit only the three const values in `tests/contracts/Nx.Contracts.Tests/c2s-bounds.v1.txt`: `AuthenticateSession.SessionToken` -> `const=192`, `SignInWithPassword.Email` -> `const=318`, `SignInWithPassword.OrganizationSlug` -> `const=112`. Keep line order and `ExpectedBoundedFieldCount` (73) unchanged. Do not touch `wire-manifest.v1.txt` or `wire-dto-manifest.v1.txt`.
3. **Tie rows.** In `C2SBoundsDomainTieTests.cs` flip the trailing flag from `false` to `true` for the three rows (`AuthenticateSession.SessionToken`, `SignInWithPassword.OrganizationSlug`, `SignInWithPassword.Email`), matching how other trimmed fields are expressed. If the test's tie logic for `true` rows requires anything else, mirror the neighbouring `ProvisionMember.Email` row exactly.
4. **Decouple typed-input limits from the wire consts (so the input limit stays exactly the service limit).**
   - `LoginScreen.cs`: add `public const int MaxOrganizationSlugLength = 48;` and `public const int MaxEmailLength = 254;` and `public const int MaxPasswordLength = SignInWithPassword.MaxPassword;` (doc: equal to the service limits; the wire adds trim slack). Follow the `ProvisionDraft.MaxEmailLength` precedent.
   - `LoginForm.razor`: bind the three `maxlength` attributes to those `LoginScreen` consts (keep the rest of each `<input>` tag byte-identical so the existing pin pattern only changes in the const name).
   - `ComposerLimits.cs`: set `OrganizationSlug = 48` and `Email = 254` as literals with doc comments saying they equal `IdentityValidationPolicy.MaxSlugLength` / `MaxEmailLength` and are intentionally not the wire consts; keep `Password = SignInWithPassword.MaxPassword`. Edit nothing else in this file (prompt 182 may edit the mention-cap constant in it).
5. **Portal pin.** Rewrite `PortalLimitGuardTests.SignIn_Fields_MaxLength_MatchContract` so that it asserts: `LoginScreen.MaxOrganizationSlugLength == 48`, `LoginScreen.MaxEmailLength == 254`, `LoginScreen.MaxPasswordLength == 256`; each is `<=` the matching `SignInWithPassword` wire const and the wire consts equal `48 + WireBounds.TextSlack` (112) and `254 + WireBounds.TextSlack` (318); and the three `LoginForm.razor` `maxlength="@..."` substrings use the `LoginScreen` consts.
6. **New test file `tests/app/Nx.UI.Tests/WorkspaceRoomLabelGuardTests.cs`** (class `WorkspaceRoomLabelGuardTests`, same 2-line header, `[SuppressMessage]` as the neighbouring classes). Method `RoomDetails_SetRoomLabels_OverMaxLabelsPerRoom_IsBlockedBeforeAnyPacket_AtMaxPasses`: open a `WorkspaceViewModel` over an NSubstitute `IWorkspaceSession` for a chat (non-omnichannel) room, populate `QuickRoomLabels` with `ComposerLimits.MaxLabelsPerRoom + 1` options through the `ConversationLabelManagerViewModel` items the VM rebuilds from (use the public `Labels` manager surface; do not reflect into private members), toggle labels via the quick-label item's own command until the 33rd assignment, and assert `session.DidNotReceive().SetRoomLabelsAsync(...)` for the 33rd toggle, that the toggled item's `IsAssigned` is restored to `false`, then that a toggle reaching exactly 32 assigned does `Received(1).SetRoomLabelsAsync(...)` with a 32-item list. If `ToggleRoomLabelCoreAsync` cannot be reached without a new internal seam, STOP and file a blocker issue rather than adding a partial or a public member.
7. **New test file `tests/app/Nx.UI.Tests/OmnichannelAssigneeBoundTests.cs`** (class `OmnichannelAssigneeBoundTests`). Method `OmnichannelAssignment_AssignToMe_WhenListAlreadyAtMaxAssignees_IsBlockedBeforeAnyPacket`: build an omnichannel room (pattern of `OmnichannelAccountManagerAssignTests.CreateSession`, with `OmnichannelPermissions.Read` and `OmnichannelPermissions.Assign`) whose `AssigneeMemberIds` holds `ComposerLimits.MaxAssignees` (20) ids that do not include the current member; execute `vm.OmnichannelAssignment.AssignToMeCommand` and assert `session.DidNotReceiveWithAnyArgs().SetOmnichannelAssigneesAsync(default, default!, default)`. Method `OmnichannelAssignment_AssignToMe_WhenOneBelowMax_SendsTwentyIds`: with 19 existing ids, execute `AssignToMeCommand` and assert `Received(1).SetOmnichannelAssigneesAsync(room, list, ...)` where `list.Count == 20`.

## Constraints

- Never abbreviate "Organization" as "Org" in any new identifier, file, string or comment (`do-not-do`); the three new-field names above already spell it out.
- No speculative contracts: add no packet, no opcode, no new public contract type, no `AuditAction`. Only the three existing `Max*` const values change (`do-not-do`, `nalix-core`). `WireProtocol.Version` stays `1`; no migration.
- Service limits (`IdentityValidationPolicy`, `SessionToken`) and every architecture numeric budget stay unchanged; no `tests/architecture/**` edit. The wire slack is the documented 177 convention for trimmed fields, not a service-limit increase; typed-input limits stay exactly 48/254/256 (the plausible wrong fix is leaving `LoginForm`/`ComposerLimits` bound to the wire consts, which would silently raise the input limit to 112/318).
- No new `partial` on `WorkspaceViewModel` or `SocketWorkspaceSession`, and no production edit to either (`avalonia-client`). Task 6 and 7 are test-only; do not change `WorkspaceViewModel.Details.cs` or `OmnichannelAssignmentViewModel.cs`.
- Tests must not need local Docker: only NSubstitute doubles and file reads (`testing`). No `Task.Delay`, no reflection into private members for production types.
- C# 14 / AOT discipline (`csharp-aot`): 2-line PPN Systems Apache-2.0 header, explicit types (no `var`), `this.` on instance members, no `Nx`/`Nalix`/`Avalonia` type prefixes.
- Do NOT touch anything owned by prompt 182 (chat reactions/mentions, mention cap, `ClientGuardCoverageTests`, `TagSessionService`, `ChannelContactMergeService`) or prompt 183 (`satellites/Nx.Connector.*` outbound, outbox SQL, Messenger/Zalo send pipeline and their tests). Stay strictly inside `Declared paths`; any other required edit is a blocker issue, not an ad-hoc change (`review-gates`).

## Definition of done

- [ ] `SignInWithPassword.MaxOrganizationSlug == 112`, `MaxEmail == 318`, `MaxPassword == 256`, `AuthenticateSession.MaxSessionToken == 192`; `C2SBoundsTests` passes against the edited three golden lines with `ExpectedBoundedFieldCount` still 73.
- [ ] `C2SBoundsDomainTieTests` passes with the three rows flagged trimmed (wire == service + 64).
- [ ] `PortalLimitGuardTests.SignIn_Fields_MaxLength_MatchContract` passes and asserts `LoginScreen.MaxOrganizationSlugLength == 48`, `MaxEmailLength == 254`, `MaxPasswordLength == 256`, and that `LoginForm.razor` `maxlength` references those `LoginScreen` consts; `ComposerLimitsTests.TextInputs_MaxLength_EqualsServiceLimit` still passes with `ComposerLimits.OrganizationSlug == 48` and `Email == 254`.
- [ ] `WorkspaceRoomLabelGuardTests.RoomDetails_SetRoomLabels_OverMaxLabelsPerRoom_IsBlockedBeforeAnyPacket_AtMaxPasses` passes: the 33rd assignment sends no `SetRoomLabelsAsync` and reverts `IsAssigned`; exactly 32 sends one call with 32 ids.
- [ ] `OmnichannelAssigneeBoundTests` both methods pass: 20 existing + self sends no `SetOmnichannelAssigneesAsync`; 19 + self sends one call with 20 ids.
- [ ] `git diff --name-only origin/master` lists only the Declared paths; `wire-manifest.v1.txt`, `wire-dto-manifest.v1.txt` and `tests/architecture/**` are not in it.
- [ ] All Verification commands exit `0` with `0 Warning(s), 0 Error(s)`.

## Verification

```pwsh
# Run sequentially - never run dotnet build/test in parallel, and target .csproj directly:
dotnet build contracts/Nx.Contracts.Identity/Nx.Contracts.Identity.csproj -c Release
dotnet test tests/contracts/Nx.Contracts.Tests/Nx.Contracts.Tests.csproj -c Release --verbosity minimal
dotnet test tests/server/Nx.Application.Tests/Nx.Application.Tests.csproj -c Release --filter "FullyQualifiedName~C2SBounds" --verbosity minimal
dotnet test tests/wasm/Nx.Web.Tests/Nx.Web.Tests.csproj -c Release --verbosity minimal
dotnet test tests/app/Nx.UI.Tests/Nx.UI.Tests.csproj -c Release --verbosity minimal
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
```

## Out of scope

- The Messenger `CallTimeout * 2` attachment deadline test, any Messenger/Zalo outbound sender, outbox SQL or connector test (prompt 183).
- Mention-cap inline message, reaction/mention tests, `ClientGuardCoverageTests`, `TagSessionService`, `ChannelContactMergeService` (prompt 182).
- Any change to service limits, `Validate` bodies, opcodes, packets, migrations, `WireProtocol.Version`, architecture budgets, or production code of `WorkspaceViewModel` / `OmnichannelAssignmentViewModel`.
- Re-adding the already-fixed items listed under Findings (phone check, label upsert test, AlreadyUnavailable test, note-mode comment).
