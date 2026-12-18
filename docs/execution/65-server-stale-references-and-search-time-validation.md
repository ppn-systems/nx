# 65 — Reject out-of-range wire timestamps and undefined wire enums with the packet's typed `Invalid` reply, and remove stale references to technology the repo no longer uses

> **Type:** fix
> **Scope:** `server/` wire-input validation (one shared timestamp helper in `Nx.Domain`, five handler/service call sites, six undefined-enum guards, one inbox cursor bound) plus comment, test-table and skill-doc cleanup of stale Dapper / OIDC / "Tenant Registry" references. No wire, contract-shape, manifest, migration, client or portal change.
> **Depends on:** none. Prompt 63 (input caps) is already on `origin/master`; this prompt edits different lines of `ChatDomainPolicy.cs`, `InboxService.cs`, `RoomPreferenceService.cs` and `ProvisionMember`-related files, but if a later-merged prompt touches the same files, run `git fetch origin master` and rebase.
> **Branch:** `fix/65-server-stale-references-and-search-time-validation`
> **Declared paths:**
> - `server/Nx.Domain/Common/WireTimestamp.cs` (new)
> - `server/Nx.Domain/Chat/ChatDomainPolicy.cs` (`FromWireMutedUntilUnixMs` only, plus one new `IsValidMemberPermissions` helper)
> - `server/Nx.Handlers/Chat/ChatHandlers.Management.cs` (`HandleSearchRoomMessagesAsync`, `HandleUpsertRoomBoardItemAsync` only)
> - `server/Nx.Handlers/Internal/IdentityWireMapper.cs` (`TryParseRoleExpiries`, `MaxUnixMs` constant, `TryToAuditLogQuery` bound)
> - `server/Nx.Handlers/Internal/OmnichannelWireMapper.cs` (replace the private `MaxUnixMs` constant with `WireTimestamp.MaxUnixMs` only)
> - `server/Nx.Handlers/Identity/IdentityHandlers.cs` (`HandleProvisionMemberAsync`, `BuildProvisionMemberCommand` only)
> - `server/Nx.Application/Chat/RoomPreferenceService.cs` (`SetRoomPreferenceAsync` only)
> - `server/Nx.Application/Chat/RoomBoardService.cs` (`UpsertRoomBoardItemAsync` only)
> - `server/Nx.Application/Chat/RoomLifecycleService.cs` (`CreateChannelAsync` validation only)
> - `server/Nx.Application/Chat/RoomModerationService.cs` (`UpdateRoomManagementAsync` validation only)
> - `server/Nx.Application/Identity/MemberAccountService.cs` (profile-update validation only)
> - `server/Nx.Application/Storage/StorageService.cs` (`RequestUploadAsync` validation only)
> - `server/Nx.Application/Omnichannel/Inbox/InboxService.cs` (`IsValid` only)
> - `server/Nx.Abstractions/Identity/ProvisionMemberCommand.cs` (doc comment on `InitialPassword` only)
> - `contracts/Nx.Contracts.Identity/C2S/ProvisionMember.cs` (doc comment on `InitialPassword` only; no attribute, order, type or name change)
> - `tests/architecture/Nx.Architecture.Tests/LayerDependencyTests.cs` (drop the `Dapper.AOT` row, add `Dapper` to `s_bannedPackages`)
> - `tests/server/Nx.Application.Tests/SqlTenantIsolationGuardTests.cs` (two allowlist reason strings only)
> - `tests/server/Nx.Application.Tests/WireInputValidationTests.cs` (new)
> - `tests/server/Nx.Host.Tests/WireInputValidationHandlerTests.cs` (new)
> - `tests/server/Nx.Host.Tests/ChatWebSocketIntegrationTests.cs` (add facts only)
> - `tests/server/Nx.Host.Tests/MemberAdminWebSocketIntegrationTests.cs` (add one fact only)
> - `ui/Nx.UI.Components/Views/ChooseServerView.axaml.cs` (class doc comment only)
> - `.github/ISSUE_TEMPLATE/feature_request.md` (one checklist line)
> - `.agents/skills/chat-domain/reference/parity-and-lessons.md` (reword, see Task 12)
> - `docs/execution/65-server-stale-references-and-search-time-validation.md`

## Context

An audit of leftovers found (1) client-supplied Unix-millisecond values reaching `DateTimeOffset.FromUnixTimeMilliseconds` without an upper bound, so a hostile or buggy client makes the handler throw `ArgumentOutOfRangeException`; the generic fault middleware catches it, but the client never gets the packet's own typed reply, and one identity path silently ignores a rejected value; (2) a handful of enum-typed wire fields stored without an `IsDefined`-style check; (3) leftovers of removed technology (Dapper.AOT, OIDC, an external "Tenant Registry") in a test table, code comments, an issue template and a skill reference that `AGENTS.md` says must not exist ("Never reference or depend on external legacy systems"). Everything here is validation or wording; no packet, opcode, field or `OpStatus` value changes (`AGENTS.md` locked decisions: wire protocol, Native AOT, per-organization isolation unchanged).

## Findings

All facts read from `origin/master` at `b0b4097` (`git fetch origin master`, then `git show` / `git grep ... origin/master`). Nothing was compiled or run (no .NET SDK in the authoring environment); runtime claims are marked **Suspected** with the check that settles them.

### A. What an out-of-range timestamp does today

- Verified: `DateTimeOffset.FromUnixTimeMilliseconds` is called unguarded on wire values at `server/Nx.Handlers/Chat/ChatHandlers.Management.cs:250,251` (`SearchRoomMessages.FromUnixMs/ToUnixMs`, contract `contracts/Nx.Contracts.Chat/C2S/SearchRoomMessages.cs:36,40`), `ChatHandlers.Management.cs:349` (`UpsertRoomBoardItem.DueAtUnixMs`), `server/Nx.Handlers/Internal/IdentityWireMapper.cs:34` (`TryParseRoleExpiries`, rejects only `< 0`) and `server/Nx.Domain/Chat/ChatDomainPolicy.cs:260` (`FromWireMutedUntilUnixMs`, called from `server/Nx.Application/Chat/RoomPreferenceService.cs:76`). Valid input range of the BCL call is `-62_135_596_800_000 .. 253_402_300_799_999`; the existing constant `MaxUnixMs = 253_402_300_799_999L` is in `IdentityWireMapper.cs:63` and `OmnichannelWireMapper.cs:24`. Only the audit-log path (`IdentityWireMapper.cs:68`) and the inbox date filter (`OmnichannelWireMapper.cs:207-208`, `Math.Min` clamp) are already safe.
- Verified: nothing in the handler catches it. The only boundary is `server/Nx.Handlers/Middleware/HandlerFaultMiddleware.cs:35-57` (order 110): `catch (Exception ex)` logs `UnhandledHandlerFault` at **Error** level (`server/Nx.Handlers/Internal/Logging.cs:33-36`, EventId 1004, with a correlation id, connection id and opcode, no PII) and replies with the common `MutationResult` carrying `OpStatus.Fault` (`:51-55`). The connection is **not** dropped (`Disconnect` is only called by `ProtocolGateMiddleware.cs:49` and `WireHelloHandlers`).
- Suspected: because `SearchRoomMessages` and `UpsertRoomBoardItem` are request/reply with a **typed** reply (`SearchRoomMessagesReply`, `UpsertRoomBoardItemReply`; client `client/Nx.Socket/Session/SocketSession.ChatManagement.cs:198-199,264-265` awaits `RequestAsync<...Reply>`), the client receives a `MutationResult` it was not awaiting and waits until `DefaultRequestTimeoutMs`. Settle it with the WebSocket test in Task 10 run against unfixed code first (the test must fail by timeout or by status `Fault`, not `Invalid`). Either way the user-visible outcome is an Error log line per hostile request (log-flooding at `PacketRateLimit(20, 10)`) and a missing typed reply.
- Verified (separate, worse defect): `server/Nx.Handlers/Identity/IdentityHandlers.cs:399` does `_ = IdentityWireMapper.TryParseRoleExpiries(...)` and **discards the boolean**. A negative expiry makes the mapper return `false` with `parsed = null`, so `RoleExpiresAtUtc = expiresAtUtc ?? []` (`:405`) is empty and `MemberAccountService.cs` (around `:108-110`, `requestedExpires = command.RoleExpiresAtUtc`) provisions the role with **no expiry**. A malformed "expire this role" request fails open into a permanent role. The sibling handler `OrganizationRbacHandlers.cs:140-143` handles `false` correctly (replies `OpStatus.Invalid`).

### B. Sweep of every wire-derived parse, cast, index and size under `server/Nx.Handlers` and `server/Nx.Application`

Searched: `FromUnixTime*`, `new DateTime(`, `TimeSpan.From*`, `Guid.Parse/TryParse`, `Enum.*`, enum casts, `new T[wire]`, `stackalloc`, `Substring/Slice`, limit/offset/page-size use.

| # | Location (file:line on `b0b4097`) | Wire input | Today on bad input | Fix |
|---|---|---|---|---|
| 1 | `ChatHandlers.Management.cs:250-251` | `SearchRoomMessages.FromUnixMs`, `ToUnixMs` `> MaxUnixMs` | `ArgumentOutOfRangeException` -> Error log + `MutationResult(Fault)`; typed reply missing (client waits/timeout, Suspected) | `WireTimestamp.TryFromOptionalUnixMs`; on `false` reply `SendSearchReplyAsync(sender, OpStatus.Invalid, roomGuid, [], ct)` (after the auth check) |
| 2 | `ChatHandlers.Management.cs:349` | `UpsertRoomBoardItem.DueAtUnixMs` `> MaxUnixMs` | same as 1, reply type `UpsertRoomBoardItemReply` | same helper; reply `SendUpsertBoardReplyAsync(sender, OpStatus.Invalid, RoomBoardItemWire.Create(), ct)` |
| 3 | `IdentityWireMapper.cs:34` (`TryParseRoleExpiries`) | `SetMemberRoles/ProvisionMember.RoleExpiresAtUnixMs[i] > MaxUnixMs` | throws -> Fault, no `SetMemberRolesReply`-style reply (these two use `MutationResult`/`ProvisionMemberReply`) | bound check returning `false` (never throw) |
| 4 | `IdentityHandlers.cs:399` | `ProvisionMember.RoleExpiresAtUnixMs[i] < 0` | boolean discarded; role provisioned **without expiry** (fail-open) | `HandleProvisionMemberAsync`: if `false`, `SendProvisionReplyAsync(sender, OpStatus.Invalid, Guid.Empty, ct)` and return |
| 5 | `ChatDomainPolicy.cs:260` via `RoomPreferenceService.cs:76` | `SetRoomPreference.MutedUntilUnixMs > MaxUnixMs` (`< 0` = indefinite, `0` = unmuted stay as is) | throws from the application service -> `MutationResult(Fault)` + Error log | `FromWireMutedUntilUnixMs` becomes `TryFromWireMutedUntilUnixMs(long, out DateTimeOffset?)`; service returns `OpStatus.Invalid` before any store call |
| 6 | `InboxService.cs:266-275` (`IsValid`) -> `InboxQuerySql.cs:104,122-124` | `QueryConversations.CursorSortKeyUnixMs` huge | **Suspected**: `$16::bigint::double precision * interval '1 millisecond'` overflows in PostgreSQL (`interval out of range`) -> `PostgresException` -> `Fault` + Error log. Settle with a Testcontainers query (`SELECT 'epoch'::timestamptz + 9000000000000000000::bigint::double precision * interval '1 millisecond'`) | add `cursorSortKeyUnixMs > WireTimestamp.MaxUnixMs` to the existing `IsValid` rejection (`OpStatus.Invalid`, existing path) |
| 7 | `RoomLifecycleService.cs:183` area (`CreateChannelAsync`) | `CreateChannel.PostPolicy` undefined (e.g. `7`) | stored; `RoomAuthorizer.cs:39-44` falls to `_ => false`, so nobody (owner included) can post | `!Enum.IsDefined(command.PostPolicy)` -> `OpStatus.Invalid` |
| 8 | `RoomBoardService.cs:73-90` | `UpsertRoomBoardItem.Kind` not `Note(1)`/`Reminder(2)` (`contracts/Nx.Contracts.Chat/RoomBoardItemKind.cs:9`; migration `0001_initial_schema.sql:385` has no CHECK) | stored verbatim | `!Enum.IsDefined(kind)` or `kind == 0` -> `OpStatus.Invalid` (before the access check, like the `title` check) |
| 9 | `RoomModerationService.cs:259-266` (`UpdateRoomManagementAsync`) | `UpdateRoomManagement.MemberPermissions` with bits outside `All` | stored verbatim (flags) | new `ChatDomainPolicy.IsValidMemberPermissions(value)` => `(value & ~RoomMemberPermissions.All) == 0`; `Invalid` otherwise |
| 10 | `MemberAccountService.cs` profile update (`:296-340`, `Gender = command.Gender` at `:341`) | `UpdateOwnProfile.Gender` not `0..3` | stored verbatim | `!Enum.IsDefined(command.Gender)` joins the existing `OpStatus.Invalid` check at the top of the method |
| 11 | `StorageService.cs:60-95` (`RequestUploadAsync`), `StorageDomainPolicy.cs:31-69,88-96` | `RequestObjectUpload.Purpose` `0` or undefined | falls into the profile-image size branch, `BuildObjectKey` default folder `"objects"`; row stored with an unusable purpose | `!Enum.IsDefined(command.Purpose)` -> `OpStatus.Invalid` (before the `OmniMedia` `Forbidden` check is fine; the order must keep `OmniMedia` -> `Forbidden`) |

**Checked and fine (no change):** all `Limit`/page-size inputs are clamped (`ChatDomainPolicy.ClampPageLimit` `:119-120`, `RoomPreferenceService.cs:199-202`, `AuditLogService.cs:43,48`, `ConversationSyncService.cs:104`, `InboxService.cs:121`); negative `AfterSeq`/`SinceModSeq`/`BeforeRoomSeq` are rejected or normalised (`ConversationSyncService.cs` `afterSeq < 0` -> `Invalid`, `RoomSyncService.cs` `Math.Max(0L, ...)` / `<= 0 -> long.MaxValue`); enum fields that are already validated: `SetConversationState` (`ConversationWorkflowService.cs:151`), `ReactMessage` (`MessageActionService.cs:154`), `SetAgentAvailability` (`AgentAvailabilityService.cs:123`), quick-reply scope (`QuickReplyService.cs:98`), routing settings (`RoutingSettingsService.cs:150-153`), `CreateChannel.Kind` (`RoomLifecycleService.cs:183`), `SetRoomMemberRole.Role` (`RoomAuthorizer.cs:237`), push provider/platform (`PushDeviceService.cs:100-106`, `_ => false`), `ListAuditLog.Action` (filter only, an undefined value matches no rows). `WireHello.Platform`/`Build` are never read by the server (Finding D). There is **no** `Guid.Parse/TryParse`, `new DateTime(`, wire-driven `TimeSpan.From*`, wire-driven array index or `stackalloc` anywhere under `server/Nx.Handlers` or `server/Nx.Application` (every `TimeSpan.From*` hit is a `static readonly` constant, e.g. `ConnectionAuthThrottle.cs:26-32`, `MessageActionService.cs:25-33`; `Guid`s arrive typed). `SessionToken.cs:28` `stackalloc` is a fixed-size constant.

**Count: 5 real throwing/fail-open defects** (rows 1-2 are one handler-pair each counted per call site: 1, 2, 3, 5 throw; 4 fails open), **1 suspected** (row 6), **5 low-severity undefined-enum gaps** (rows 7-11). Rows 7-11 are defence in depth; if the owner wants a strictly minimal PR they may be dropped (Task 9) without affecting rows 1-6.

### C. Stale references to removed technology (`git grep -n -i -E "dapper|oidc|tenant registry|well-known|openid" origin/master -- . ':!docs/execution'`)

- Verified: no project, `Directory.Packages.props`, `*.csproj` or workflow references Dapper or Dapper.AOT (the only `dapper` hits are `LayerDependencyTests.cs:75` and `AGENTS.md:18`). **Brief correction:** `AGENTS.md:18` on `origin/master` already reads "hand-written `NpgsqlDataReader` mappers (no Dapper, no ORM)" (fixed by prompt 56, `4203c61`); only the lagging coordinator working tree still shows "Dapper.AOT". No `AGENTS.md` edit is part of this prompt.
- Decision per hit:

| Hit | Decision |
|---|---|
| `tests/architecture/Nx.Architecture.Tests/LayerDependencyTests.cs:75` `("Dapper.AOT", ["Nx.Infrastructure"])` | **Remove** the quarantine row and **add** `"Dapper"` to `s_bannedPackages` (`:84`; matched with `StartsWith` at `:278-283`, so it bans `Dapper` and `Dapper.AOT`). Matches the locked decision "no Dapper" and turns the dead allowance into a ratchet. |
| `AGENTS.md:18` ("no Dapper, no ORM") | **Keep** (it names the forbidden thing). |
| `AGENTS.md:20` ("no external tenant registry, no OIDC" family sentence) and `ARCHITECTURE.md:30` ("there is no external tenant registry and no OIDC") | **Keep** (prohibition statements). |
| `contracts/Nx.Contracts.Identity/C2S/ProvisionMember.cs:29` and `server/Nx.Abstractions/Identity/ProvisionMemberCommand.cs:20` ("empty when provisioning for OIDC invite-only binding") | **Reword**, and note the old text is also wrong: `MemberAccountService.cs:83` rejects a password failing `IdentityValidationPolicy.IsValidPassword` (`IdentityValidationPolicy.cs:75-76`: not blank, length bounds), so empty is never accepted. New text: "Initial temporary password; required and validated by `IdentityValidationPolicy.IsValidPassword`." Doc comment only; the wire manifest records type/order, not comments. |
| `ui/Nx.UI.Components/Views/ChooseServerView.axaml.cs:9` ("Choose-server, Tenant Registry verification, and OIDC sign-in view") | **Reword** to describe the actual view (server address entry, TOFU public-key confirmation, then sign-in); read `ChooseServerView.axaml` first so the wording is accurate. Doc comment only. |
| `.github/ISSUE_TEMPLATE/feature_request.md:16` ("Identity / Tenant Registry / Deployment") | **Reword** to "Identity / Deployment". |
| `tests/server/Nx.Application.Tests/SqlTenantIsolationGuardTests.cs:19,20` ("Global allowlisted organization tenant registry table.") | **Reword** to "Global allowlisted organization table." Strings are allowlist reasons; `git grep -n "tenant registry" origin/master -- tests` must show no assertion on the text before editing. |
| `ui/Nx.UI.Core/Storage/ClientStoragePaths.cs:11` ("well-known file paths") | **Keep** (ordinary English, not `.well-known`/OIDC discovery). |
| `.agents/skills/chat-domain/reference/parity-and-lessons.md:3,5,9,15,36` | See Task 12 and Finding E. |

### D. `WireHello.Build` is not an unused method

- **Brief correction.** `Build` is a serialized `string` **property** (`contracts/Nx.Contracts.Common/C2S/WireHello.cs:32-33`, `[SerializeOrder(2)]`), not a `Build(...)` method (`git grep -n -E "\bBuild\(" origin/master -- contracts` is empty). It is **written** by the client (`client/Nx.Socket/Session/SocketSession.cs:133`, `hello.Build = _options.Build`; default `ClientBuildInfo.Version`, `SocketSessionOptions.cs:30`), round-trip tested (`tests/contracts/Nx.Contracts.Tests/ClientPlatformTests.cs:26-27`, `ProtocolContractGuardTests.cs:893-899`) and is a golden-manifest entry (`tests/contracts/Nx.Contracts.Tests/wire-manifest.v1.txt:158`: `2:Build:String`). The server never reads it (`server/Nx.Handlers/Protocol/WireHelloHandlers.cs`: only `ProtocolVersion` is used; documented as "for diagnostics only").
- Decision: **keep, no change.** Removing the field changes the serialized layout of `0x7F01`, breaks the append-only manifest and the exact-equality version handshake. Using it server-side (a Debug-level log of platform/build for diagnostics) is a feature and out of scope. No task, no declared path.

### E. `.agents/skills/chat-domain/reference/parity-and-lessons.md`

- Verified: the file titles a section "Parity vs the owner's existing Tenant Registry chat" (`:3`), has a column header and a mapping table named after it (`:5`), a row "sync source TBD (Tenant Registry directory feed vs. Nx admin import)" (`:9`), a row "Data migration from Tenant Registry chat" (`:15`) and "Stronger than Tenant Registry later" (`:36`). That is a reference to, and a migration dependency on, an external legacy system, which `AGENTS.md` ("Never reference or depend on external legacy systems") forbids.
- Decision (default, owner may override): **reword**, keep every lesson. The v1 feature checklist (`:19-35`) and the "Lessons distilled from existing systems" table (`:46-57`, public products Matrix, Mattermost, Rocket.Chat, Slack, Zalo, Telegram) stay; the Matrix/Mattermost/Rocket.Chat rows are public-product lessons, not dependencies. Remove only what names or depends on the legacy system (Task 12).

## Tasks

1. **Shared helper.** Create `server/Nx.Domain/Common/WireTimestamp.cs` (2-line PPN Systems Apache-2.0 header, namespace `Nx.Domain.Common`, `public static class WireTimestamp`):
   - `public const long MaxUnixMs = 253_402_300_799_999L;` (9999-12-31T23:59:59.999Z, the BCL upper bound).
   - `public static bool TryFromOptionalUnixMs(long unixMs, out DateTimeOffset? value)`: `0` -> `true`, `null`; `1..MaxUnixMs` -> `true`, `DateTimeOffset.FromUnixTimeMilliseconds(unixMs)`; `< 0` or `> MaxUnixMs` -> `false`, `null`. Never throws. (Negative values were previously treated as "unset" by the `> 0` checks; they are now `Invalid`, consistent with the audit-log mapper `IdentityWireMapper.cs:68`. Mention this in the PR body.)
   - XML docs on every public member.
2. **Search.** In `HandleSearchRoomMessagesAsync` (`ChatHandlers.Management.cs:239-269`) replace the two `FromUnixTimeMilliseconds` ternaries with `WireTimestamp.TryFromOptionalUnixMs`. Keep the order: `TryBuildRequestContext` first (unauthenticated still answers `OpStatus.Unauthorized`), then, if either parse is `false`, `await SendSearchReplyAsync(sender, OpStatus.Invalid, roomGuid, [], ct)` and `return`. Do not call the service. Add `using Nx.Domain.Common;`.
3. **Board item.** In `HandleUpsertRoomBoardItemAsync` (`:336-365`) do the same for `DueAtUnixMs`, answering `SendUpsertBoardReplyAsync(sender, OpStatus.Invalid, RoomBoardItemWire.Create(), ct)` after the auth check.
4. **Role expiries.** In `IdentityWireMapper.TryParseRoleExpiries` (`:16-40`) reject `ms < 0 || ms > WireTimestamp.MaxUnixMs` with `parsed = null; return false;` before calling `FromUnixTimeMilliseconds`. Replace the private `MaxUnixMs` (`:63`) with `WireTimestamp.MaxUnixMs` and update `TryToAuditLogQuery` (`:68`). In `OmnichannelWireMapper.cs` delete the private `MaxUnixMs` (`:23-24`) and use `WireTimestamp.MaxUnixMs` at `:207-208` (clamp behaviour unchanged).
5. **ProvisionMember fail-open.** In `IdentityHandlers.cs` change `BuildProvisionMemberCommand` to `private static bool TryBuildProvisionMemberCommand(ProvisionMember packet, out ProvisionMemberCommand command)` returning `false` when `TryParseRoleExpiries` returns `false` (keep the `?? []` for the empty-array case). In `HandleProvisionMemberAsync` (`:289-312`), on `false` `await SendProvisionReplyAsync(sender, OpStatus.Invalid, Guid.Empty, ct)` and `return` (before `TryBuildRequestContext` is acceptable because `[RequirePermission(OrganizationMemberCreate)]` already gates the connection; do not change that attribute).
6. **Muted-until.** In `ChatDomainPolicy.cs:255-261` replace `FromWireMutedUntilUnixMs` with `public static bool TryFromWireMutedUntilUnixMs(long mutedUntilUnixMs, out DateTimeOffset? mutedUntil)`: `0` -> `true,null`; `< 0` -> `true, DateTimeOffset.MaxValue`; `> 0` -> `WireTimestamp.TryFromOptionalUnixMs`. Keep `ToWireMutedUntilUnixMs` untouched. Update the single caller `RoomPreferenceService.cs:76`: on `false` return `OpStatus.Invalid` **before** `_time.GetUtcNow()`/any store call. `git grep -n "FromWireMutedUntilUnixMs" origin/master` must show no other caller (verified: only `:76`); if a test calls the old name, update it in `tests/server/Nx.Application.Tests` (declare it in the PR body).
7. **Inbox cursor.** In `InboxService.IsValid` (`InboxService.cs:266-275`) add `|| cursorSortKeyUnixMs > WireTimestamp.MaxUnixMs` next to the existing `cursorSortKeyUnixMs < 0` term. Do not touch `InboxQuerySql.cs`.
8. **Settle the Suspected items** before relying on them: (a) in the PR body record whether the pre-fix `SearchRoomMessages` WebSocket test (Task 10) fails by timeout or by `OpStatus.Fault`; (b) record the Testcontainers result for row 6; if PostgreSQL does **not** error for `9_000_000_000_000_000_000`, keep the Task 7 bound anyway (cheap, consistent) and say so.
9. **Undefined enums (rows 7-11).** Each is a one-line guard returning the service's existing `OpStatus.Invalid` shape, placed with the other argument checks and before any store or permission-sensitive work that the surrounding method already orders first:
   - `RoomLifecycleService.CreateChannelAsync`: `!Enum.IsDefined(command.PostPolicy)` joins the `command.Kind is not (...)` check at `:183`.
   - `RoomBoardService.UpsertRoomBoardItemAsync`: `kind is not (RoomBoardItemKind.Note or RoomBoardItemKind.Reminder)` joins the `roomId.IsEmpty` check at `:81-84`. (Use the explicit pattern, not `Enum.IsDefined`, so `0` is rejected.)
   - `RoomModerationService.UpdateRoomManagementAsync`: add `ChatDomainPolicy.IsValidMemberPermissions(RoomMemberPermissions value) => (value & ~RoomMemberPermissions.All) == 0;` and call it in the `:268` condition.
   - `MemberAccountService` profile update: `!Enum.IsDefined(command.Gender)` joins the `TryNormalizeDisplayName`/`TryNormalizeProfileDetails` condition (around `:295-299`).
   - `StorageService.RequestUploadAsync`: `!Enum.IsDefined(command.Purpose)` returns `RequestObjectUploadOutcome { Status = OpStatus.Invalid }` **after** the `OmniMedia` -> `Forbidden` check at `:74-78` (keeps that outcome) and before `TryValidateUploadRequest`.
   - Use only the generic `Enum.IsDefined<T>(value)` / `Enum.IsDefined(value)` overload already used in this repo (`ConversationWorkflowService.cs:151`); no reflection, no `Enum.Parse`, no `Enum.GetValues`.
10. **Tests.**
    - New `tests/server/Nx.Application.Tests/WireInputValidationTests.cs` (namespace `Nx.Application.Tests`, non-integration so the Windows leg runs it; model setup on `InputCapsServiceTests.cs`):
      - `TryFromOptionalUnixMs_ReturnsExpected` `[Theory]`: `0 -> true,null`; `1 -> true`; `WireTimestamp.MaxUnixMs -> true`; `MaxUnixMs + 1 -> false`; `long.MaxValue -> false`; `-1 -> false`; `long.MinValue -> false`.
      - `SetRoomPreferenceAsync_WithMutedUntilAboveMax_ReturnsInvalidAndWritesNothing`; `SetRoomPreferenceAsync_WithMutedUntilMinusOne_StoresIndefiniteMute` (guards the preserved `-1` semantics); `SetRoomPreferenceAsync_WithMutedUntilMax_ReturnsOk`.
      - `UpsertRoomBoardItemAsync_WithKindZeroOrUndefined_ReturnsInvalid` (`[Theory]` `0`, `3`, `255`) and `..._WithReminderKind_ReturnsOk`.
      - `CreateChannelAsync_WithUndefinedPostPolicy_ReturnsInvalidAndCreatesNoRoom`.
      - `UpdateRoomManagementAsync_WithUnknownPermissionBits_ReturnsInvalid` (`(RoomMemberPermissions)(1 << 8)`) and `..._WithAll_ReturnsOk`.
      - Profile update `Gender = (MemberGender)9` -> `Invalid`; `Unspecified` -> not `Invalid`.
      - `RequestUploadAsync_WithPurposeZeroOrUndefined_ReturnsInvalid` (`0`, `99`); `OmniMedia` still `Forbidden`.
      - `InboxService_QueryAsync_WithCursorAboveMax_ReturnsInvalid` and `..._WithCursorAtMax_AndConversationId_IsNotInvalid`.
    - New `tests/server/Nx.Host.Tests/WireInputValidationHandlerTests.cs` (internals visible to `Nx.Host.Tests`, `Nx.Handlers.csproj:4-5`): `TryParseRoleExpiries_ReturnsExpected` `[Theory]` (`[]` -> `true,null`; `[0]` -> `true`, element `null`; `[MaxUnixMs]` -> `true`; `[MaxUnixMs + 1]`, `[long.MaxValue]`, `[-1]` -> `false`, `parsed == null`, **no exception**); `TryToAuditLogQuery_WithBoundsAboveMax_ReturnsFalse`.
    - In `ChatWebSocketIntegrationTests.cs` (reuse the class's host and `SignInAsync`/`SeedMemberAsync` helpers; no new port): `SearchRoomMessages_WithOutOfRangeFromOrTo_ReturnsInvalid_AndConnectionStaysUsable` (`fromUnixMs = long.MaxValue`, then `toUnixMs = MaxUnixMs + 1`, each returns `(OpStatus.Invalid, [])`; a following valid search on the **same** `SocketSession` returns `OpStatus.Ok`; also assert `SearchRoomMessages` with `fromUnixMs = -1` returns `Invalid`); `UpsertRoomBoardItem_WithOutOfRangeDueAt_ReturnsInvalid_AndConnectionStaysUsable`; `SetRoomPreference_WithOutOfRangeMutedUntil_ReturnsInvalid_AndConnectionStaysUsable`.
    - In `MemberAdminWebSocketIntegrationTests.cs` (or the class that already provisions members over the socket): `ProvisionMember_WithNegativeRoleExpiry_ReturnsInvalid_AndCreatesNoMember` (`roleSlugs = ["member"]`, `roleExpiresAtUnixMs = [-1]`; status `Invalid`, then a directory/email lookup shows no member) and `ProvisionMember_WithOutOfRangeRoleExpiry_ReturnsInvalid`.
    - Architecture: `LayerDependencyTests` still passes with the Dapper row removed and `"Dapper"` banned (no project references it).
11. **Stale references (Finding C table).** Apply exactly the Remove/Reword decisions listed there; the two doc comments (`ProvisionMember.cs:29`, `ProvisionMemberCommand.cs:20`) get the same sentence. After editing, `git diff origin/master...HEAD -- tests/contracts contracts/Nx.Contracts.Common` must be empty and `git diff origin/master...HEAD -- contracts` must show only that one comment line.
12. **Skill reference reword (`parity-and-lessons.md`).** Retitle `:3` to "## v1 capability checklist (must be covered at v1)"; rename the first table column to "Capability" and drop "Parity vs" wording; in the auto-groups row change the status to "Required; sync source TBD (Nx admin import vs. directory sync)"; **delete** the "Data migration from Tenant Registry chat" row; in `:36` change "Stronger than Tenant Registry later" to "Post-v1 candidates". Leave the v1 feature checklist and the lessons table byte-for-byte. `git grep -n -i "tenant registry" origin/master -- .agents` must be empty afterwards.
13. Run the Verification commands. New files need the 2-line header, explicit types (no `var`), `this.` on instance members where the file does, no `Nx`/`Nalix`/`Avalonia` type prefixes.

## Constraints

- Skills to load: `chat-domain`, `nalix-core`, `identity-and-deployment`, `csharp-aot`, `testing`, `do-not-do`, `review-gates`.
- **No wire change.** No packet, opcode, field, enum member or `OpStatus` value is added, renumbered or removed; `tests/contracts/Nx.Contracts.Tests/wire-manifest.v1.txt` and `WireProtocol.Version` are untouched (the manifest is append-only; `WireHello.Build` stays, Finding D). Every rejection reuses an existing status (`OpStatus.Invalid`) in the packet's **own typed reply** where the handler already has one (`SearchRoomMessagesReply`, `UpsertRoomBoardItemReply`, `ProvisionMemberReply`) and the `MutationResult` path otherwise (`SetRoomPreference`, `SetMemberRoles`).
- **Plausible wrong fixes.** (a) Wrapping the handlers in `try/catch (ArgumentOutOfRangeException)`: duplicates `HandlerFaultMiddleware`, still logs nothing useful and hides the bug class; validate input instead. (b) Clamping with `Math.Min(value, MaxUnixMs)` (as `OmnichannelWireMapper.cs:207` does): silently widens a time filter or an expiry, which is the wrong direction for `RoleExpiresAtUnixMs` (a clamped "expiry" is 9999-12-31, effectively permanent). (c) Changing `HandlerFaultMiddleware` to emit typed replies: it does not know the reply type; out of scope. (d) Catching and turning the `RoleExpiresAtUnixMs` problem into `0` ("no expiry"): that is the existing fail-open defect.
- **Validate in the application/domain layer where the value reaches a service** (rows 5-11), and in the handler only where the conversion happens in the handler (rows 1-4), matching `InboxService.IsValid` / `RoomMessagingService`. The helper lives in `Nx.Domain` so both layers share one definition (no duplicated `253_402_300_799_999L`).
- **Org isolation and permission order unchanged.** Each new check runs where the surrounding method already validates arguments; do not move a check ahead of `TryBuildRequestContext` for the typed-reply handlers (an unauthenticated caller must still receive `Unauthorized`), and do not weaken any `organization_id` scope or `[RequirePermission]`.
- **Server rules (`csharp-aot`, `do-not-do`).** No `System.Security.Cryptography`, no reflection serializer, no `Enum.GetValues`/`Enum.Parse`/`Activator`; `Enum.IsDefined<T>` and pattern checks only. Warnings are errors.
- **Skill/doc edits (Tasks 11-12) are wording only**; `AGENTS.md` is **not** edited. Keep every prohibition sentence that names the forbidden technology (`AGENTS.md:18,20`, `ARCHITECTURE.md:30`).
- Tests (`testing`): `Method_State_Expectation` names, no sleeps, no fixed ports (reuse the existing class host), no `[Trait("Category", "Integration")]` on the new service/mapper tests so the Windows leg (`--filter Category!=Integration`) runs them.
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue, not an ad-hoc change.

## Definition of done

- [ ] `SearchRoomMessages` (`0x2052`) with `FromUnixMs = long.MaxValue` or `ToUnixMs = 253_402_300_799_999 + 1`, sent by an authenticated member of the room, returns `SearchRoomMessagesReply` with `Status == OpStatus.Invalid` and no messages; the same `SocketSession` then completes a valid search with `OpStatus.Ok`; no `UnhandledHandlerFault` (EventId 1004) is logged for the request. `FromUnixMs = 253_402_300_799_999` is accepted (`Ok`).
- [ ] `UpsertRoomBoardItem` with `DueAtUnixMs = long.MaxValue` returns `UpsertRoomBoardItemReply` `OpStatus.Invalid` and stores nothing; `SetRoomPreference` with `MutedUntilUnixMs = long.MaxValue` returns `MutationResult.Status == OpStatus.Invalid`; `MutedUntilUnixMs = -1` still stores `DateTimeOffset.MaxValue`; `0` still clears the mute.
- [ ] `ProvisionMember` (`0x100C`) with `RoleExpiresAtUnixMs = [-1]` or `[long.MaxValue]` returns `ProvisionMemberReply` with `OpStatus.Invalid` and `MemberId == Guid.Empty`, and no member with that email exists afterwards (fail-open fixed); `SetMemberRoles` with `[long.MaxValue]` returns `Invalid` (no `Fault`).
- [ ] `QueryConversations` with `CursorSortKeyUnixMs = long.MaxValue` and a non-empty `CursorConversationId` returns `QueryConversationsReply.Status == OpStatus.Invalid`.
- [ ] Undefined `CreateChannel.PostPolicy`, `UpsertRoomBoardItem.Kind` (`0`, `3`), unknown `UpdateRoomManagement.MemberPermissions` bits, `UpdateOwnProfile.Gender = 9` and `RequestObjectUpload.Purpose` `0`/`99` each return `OpStatus.Invalid` from the service and persist nothing; `RequestObjectUpload` with `StorageObjectPurpose.OmniMedia` still returns `OpStatus.Forbidden`.
- [ ] `WireInputValidationTests.TryFromOptionalUnixMs_ReturnsExpected`, `WireInputValidationHandlerTests.TryParseRoleExpiries_ReturnsExpected` and every fact named in Task 10 pass; the new WebSocket facts fail (timeout or `Fault`) when run against the unfixed handlers (record this in the PR body, Task 8a).
- [ ] `git grep -n -i -E "dapper|oidc|tenant registry|openid" -- . ':!docs/execution'` on the branch returns only: `AGENTS.md:18`, `AGENTS.md:20`, `ARCHITECTURE.md:30` (prohibition sentences), and the `"Dapper"` entry in `LayerDependencyTests.cs` `s_bannedPackages`.
- [ ] `git grep -n "Dapper" -- Directory.Packages.props '*.csproj'` is empty, and `LayerDependencyTests.PackageReferences_StayQuarantinedAndBanForbiddenPackages` passes.
- [ ] `git diff origin/master...HEAD -- tests/contracts server/Nx.Infrastructure contracts/Nx.Contracts.Common` is empty and `git diff origin/master...HEAD -- contracts` shows exactly one changed comment line (`ProvisionMember.cs`); `WireHello.cs` is untouched.
- [ ] `git diff --stat origin/master...HEAD` lists only files in `Declared paths`. The PR body lists: the 5 defects fixed, the Suspected outcomes (Task 8), the negative-timestamp behaviour change (negative `FromUnixMs`/`ToUnixMs`/`DueAtUnixMs` are now `Invalid` instead of "unset"), and the open questions below.
- [ ] Both CI legs are green: `Build & Test (ubuntu-latest)` and `Build & Test (windows-latest)`, with all 11 test projects (`tests/app/Nx.UI.Tests`, `tests/architecture/Nx.Architecture.Tests`, `tests/client/Nx.Client.Sessions.Tests`, `tests/client/Nx.Socket.Tests`, `tests/contracts/Nx.Contracts.Tests`, `tests/satellites/Nx.Connector.Zalo.Tests`, `tests/satellites/Nx.FCM.Tests`, `tests/satellites/Nx.Sidecar.Tests`, `tests/server/Nx.Application.Tests`, `tests/server/Nx.Host.Tests`, `tests/wasm/Nx.Web.Tests`) printing `Passed!`; `Native AOT publish` jobs green.
- [ ] All `Verification` commands exit `0` with `0 Warning(s), 0 Error(s)`.

## Verification

```pwsh
# Run sequentially. Never run dotnet build/test in parallel; target .csproj files directly.
$p = '-p:EnableSourceLink=false', '-p:EnableSourceControlManagerQueries=false'
dotnet build server/Nx.Host/Nx.Host.csproj -c Release @p
dotnet test tests/server/Nx.Application.Tests/Nx.Application.Tests.csproj -c Release --verbosity minimal @p
dotnet test tests/server/Nx.Host.Tests/Nx.Host.Tests.csproj -c Release --verbosity minimal @p
dotnet test tests/contracts/Nx.Contracts.Tests/Nx.Contracts.Tests.csproj -c Release --verbosity minimal @p
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal @p
dotnet test tests/client/Nx.Socket.Tests/Nx.Socket.Tests.csproj -c Release --verbosity minimal @p
dotnet test tests/app/Nx.UI.Tests/Nx.UI.Tests.csproj -c Release --verbosity minimal @p
# Windows-leg equivalent (integration tests skipped), to prove the new service tests run without Docker:
dotnet test tests/server/Nx.Application.Tests/Nx.Application.Tests.csproj -c Release --verbosity minimal --filter "Category!=Integration" @p
dotnet publish server/Nx.Host/Nx.Host.csproj -c Release -r linux-x64 @p
```

## Out of scope

- Any wire, opcode, `OpStatus`, enum-member, `WireProtocol.Version` or `wire-manifest.v1.txt` change; removing or logging `WireHello.Build`/`Platform` (Finding D); changing `HandlerFaultMiddleware` or its log level; `AGENTS.md` edits (already correct on `origin/master`; the repo layout line there still says `app/Nx.Socket` while the tree has `client/Nx.Socket`, a separate doc fix); client, portal or localization changes (clients already render `Invalid` generically).
- Rate-limit or log-volume tuning for repeated faults; a generic "validate every `long` wire field" framework.
- Rewriting the "Lessons distilled from existing systems" table or removing the public-product names (Matrix, Mattermost, Rocket.Chat, Slack) from it.

## Open questions for the owner (defaults apply if unanswered)

1. **Legacy-system wording (Task 12).** Default: reword and delete the migration row (Finding E). Alternative: delete `parity-and-lessons.md` entirely. Is a "migrate history from the old system" requirement real? If yes it needs its own prompt and a non-legacy name for the source.
2. **Negative timestamps.** Default: `FromUnixMs`/`ToUnixMs`/`DueAtUnixMs < 0` become `Invalid` (previously ignored as "unset"). Alternative: keep "`<= 0` means unset" and only add the upper bound.
3. **Undefined-enum guards (rows 7-11).** Default: included. Drop Task 9 and the matching tests if the owner wants only the timestamp fixes.
4. **`Dapper` in `s_bannedPackages`.** Default: ban. Alternative: just delete the quarantine row.
