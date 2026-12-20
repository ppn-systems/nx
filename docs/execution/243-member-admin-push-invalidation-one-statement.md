# 243 — Invalidate a disabled or password-reset member's push devices with one statement instead of one per revoked session

> **Coordinator decisions (binding):**
> - Nx is in the dev phase. This prompt changes no wire contract, no schema and no migration; `WireProtocol.Version` stays 1; no golden manifest changes.
> - Never rebase: merge `origin/master` into the branch. Branch name: `perf/243-member-admin-push-invalidation-one-statement`.
> - The executor has no Docker. Run only the `.csproj` commands below; the declared test classes use in-memory doubles. State in the PR body that no Testcontainers test was run.
> - Never skip or weaken a test. Never add a per-file line-count pin or cap (owner decision, prompt 215): the new architecture test asserts structure only. Never write the abbreviation "Org" (write "Organization"). No `Nx` prefix on new C# type names.
> - Another open PR owns `server/Nx.Infrastructure/Persistence/Push/**`, `server/Nx.Abstractions/Persistence/Push/IPushDeliveryStore.cs` and `tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.cs`. Do not touch them. This prompt needs no new store method.

> **Type:** perf
> **Scope:** `server/identity` (application service) plus its behaviour and architecture tests
> **Depends on:** none
> **Declared paths:**
> - `server/Nx.Application/Identity/MemberAdminService.cs`
> - `tests/server/Nx.Application.Tests/MemberAdminServiceTests.cs`
> - `tests/architecture/Nx.Architecture.Tests/MemberSessionPushInvalidationStructureTests.cs`

## Context

Disabling a member and an administrator password reset both revoke every device session of the target in the store transaction, then `MemberAdminService.DisconnectAsync` walks the returned session ids. For each id it awaits one `IPushDeviceRegistry.InvalidateDevicesForSessionAsync`, which is one `UPDATE push_device` statement and one pooled connection round trip, and then the in-memory realtime disconnect. A member with N sessions therefore costs N sequential database writes after the revoke transaction has already committed. The registry already exposes `InvalidateDevicesForMemberAsync`, a single `UPDATE ... WHERE organization_id = $1 AND member_id = $2`, and `IdentitySessionService.SignOutAsync(allDevices: true)` already uses it for the same "all sessions of this member" situation. This prompt applies the same one-statement call to the two administrator paths, keeps the per-session realtime disconnects (they are in-memory and carry the revoked session id), and locks both the behaviour and the structure with tests.

## Findings

- Verified: `MemberAdminService.DisconnectAsync` loops `for (int i = 0; i < sessionIds.Count; i++)` and inside it awaits `_pushDevices.InvalidateDevicesForSessionAsync(organizationId, sessionIds[i].Value, ct)` and then `_realtimeControl.DisconnectDeviceSessionAsync(...)` — `server/Nx.Application/Identity/MemberAdminService.cs:384-402`.
- Verified: its only two callers are `SetDisabledAsync` (`:153`, reason `AccountDisabled`) and `ResetMemberPasswordAsync` (`:290`, reason `AdminRevoked`), each passing `outcome.RevokedSessionIds` — `MemberAdminService.cs:153,290`.
- Verified: both store calls revoke ALL sessions of the member, not a subset: `DeviceSessionRevocation.RevokeAllSessionsCoreAsync` is invoked by `DisableMemberAsync` and `ResetMemberPasswordAsync` — `server/Nx.Infrastructure/Persistence/Identity/PostgresMemberAdministrationStore.cs:65,176`, returned as `MemberMutationOutcome(Applied, revoked)` (`:69,180`; record at `server/Nx.Domain/Identity/MemberMutationOutcome.cs:27-30`). Replacing per-session invalidation by per-member invalidation therefore never touches a device the loop did not already touch, except devices registered without a `device_session_id` (the member is disabled or has a new password, so invalidating those is correct and strictly safer).
- Verified: the member-wide statement exists and is organization-scoped: `PushSql.InvalidateDevicesForMember` = `UPDATE push_device SET invalidated_at = $3, updated_at = $3 WHERE organization_id = $1 AND member_id = $2 AND invalidated_at IS NULL` — `server/Nx.Infrastructure/Persistence/Push/PushSql.cs:118-122`; port method `IPushDeviceRegistry.InvalidateDevicesForMemberAsync(OrganizationId, MemberId, CancellationToken)` — `server/Nx.Abstractions/Persistence/Push/IPushDeviceRegistry.cs:28`; in-memory double `tests/server/Nx.Server.TestDoubles/InMemoryPushDeviceRegistry.cs:86-87`.
- Verified: the sign-out-all precedent — `IdentitySessionService.SignOutAsync` calls `_pushDevices.InvalidateDevicesForMemberAsync(...)` once, then `_realtimeControl.DisconnectMemberAsync` — `server/Nx.Application/Identity/IdentitySessionService.cs:412-434`.
- Verified: `DisconnectDeviceSessionAsync` must stay per session in `DisconnectAsync`: it names the revoked `DeviceSessionId` and existing tests assert the `(member, session, reason)` tuples — `tests/server/Nx.Application.Tests/MemberAdminServiceTests.cs:86,161`. `SessionRealtimeControl.DisconnectMemberAsync` passes `DeviceSessionId.Empty` instead — `server/Nx.Handlers/Realtime/SessionRealtimeControl.cs:47-54` — so switching the realtime part would change the event content; do not.
- Verified: `MemberAdminServiceTests.Fixture.CreateAsync` constructs `new MemberAdminService(store, store, store, resolver, realtime, time)` with no push registry (`MemberAdminServiceTests.cs:~351`), so today no test exercises the push branch of `DisconnectAsync` at all.
- Verified (left alone): `MemberAccountService` has the same per-session loop at `server/Nx.Application/Identity/MemberAccountService.cs:210-225`, but there the current session is deliberately kept (`RevokeOtherMemberSessionsAsync`), so a member-wide statement would be wrong. Fixing it needs a batched `InvalidateDevicesForSessionsAsync` in `PostgresPushDeliveryStore`/`PushSql`, which another open PR owns. Not part of this prompt.
- Suspected: none.

## Tasks

1. In `server/Nx.Application/Identity/MemberAdminService.cs` rewrite `DisconnectAsync` (`:384-402`) so that, when `sessionIds.Count > 0` and `_pushDevices is not null`, it awaits exactly one `_pushDevices.InvalidateDevicesForMemberAsync(organizationId, memberId, ct)` before the loop, and the loop keeps only `await _realtimeControl.DisconnectDeviceSessionAsync(organizationId, memberId, sessionIds[i], reason, ct)`. No `InvalidateDevicesForSessionAsync` call may remain in this file. Keep the `sessionIds.Count > 0` guard so a member with no revoked session still causes no extra write (behaviour identical to today for that case). Update the method's `<summary>` (add one if missing) to say it issues a single member-wide push invalidation because both callers revoked every session of the member. Do not change signatures, constructor parameters or the two call sites.
2. In `tests/server/Nx.Application.Tests/MemberAdminServiceTests.cs` extend the private `Fixture` so a test can pass a push registry: add an optional parameter `IPushDeviceRegistry? pushDevices = null` to `CreateAsync` and pass it as the 7th constructor argument of `MemberAdminService` (existing callers stay unchanged). Add a private nested `CountingPushRegistry : IPushDeviceRegistry` that wraps `InMemoryPushDeviceRegistry` (from `Nx.Server.TestDoubles`), forwards every method, and counts calls per method in public `int` properties `ForSessionCalls` and `ForMemberCalls` (field + `this.`; `Interlocked` not needed, single-threaded). Add `using Nx.Abstractions.Persistence.Push;` and `using Nx.Domain.Push;` as needed.
3. Add these `[Fact]` tests to `MemberAdminServiceTests` (seed with `f.AddMemberAsync`, `f.AddSessionAsync` three times for the target, and `inner.UpsertDeviceAsync` rows: two devices for the target with distinct `DeviceSessionId`s, one device for the target with `DeviceSessionId = null`, one device for another member in the same organization; give every row a unique `Token` and a valid `PushProvider`/`PushPlatform`):
   - `SetDisabled_MemberWithThreeSessions_InvalidatesPushDevicesWithOneMemberWideCall`: after `SetDisabledAsync(f.Owner, target, true)` returns `OpStatus.Ok`, `ForMemberCalls == 1`, `ForSessionCalls == 0`, `f.Realtime.Disconnected` contains all three `(target, session, SessionRevokeReason.AccountDisabled)` tuples (three entries, one per session), the three target rows have `InvalidatedAt is not null` (including the one with no session id), and the other member's row has `InvalidatedAt is null`.
   - `ResetMemberPassword_MemberWithThreeSessions_InvalidatesPushDevicesWithOneMemberWideCall`: same assertions via `ResetMemberPasswordAsync` (use the exact public method and a valid new password already used by the existing reset test in the same file) with reason `SessionRevokeReason.AdminRevoked`.
   - `SetDisabled_MemberWithoutSessions_MakesNoPushInvalidationCall`: target with zero sessions; after `OpStatus.Ok`, `ForMemberCalls == 0` and `ForSessionCalls == 0`.
   - `SetDisabled_ForbiddenTarget_MakesNoPushInvalidationCall`: an admin caller acting on the owner (the same setup as the existing `SetDisabled_HigherPriorityTarget_ReturnsForbidden`) gets `OpStatus.Forbidden` and both counters stay 0.
4. Create `tests/architecture/Nx.Architecture.Tests/MemberSessionPushInvalidationStructureTests.cs` (namespace `Nx.Architecture.Tests`, two-line header, `public sealed class MemberSessionPushInvalidationStructureTests`, reading source through `RepositoryLayout.Root` exactly like `MemberTargetAuthorityStructureTests.cs`). Structural assertions only, no line counts:
   - `MemberAdminService_DoesNotInvalidatePushDevicesPerSession`: the text of `server/Nx.Application/Identity/MemberAdminService.cs` does not contain `InvalidateDevicesForSessionAsync(` and does contain `InvalidateDevicesForMemberAsync(`.
   - `IdentityServices_NeverAwaitPushInvalidationInsideALoop`: for every `*.cs` under `server/Nx.Application/Identity` except `MemberAccountService.cs` (which keeps its documented single-session loop until a batched port method exists; name that exception in a comment), strip `//` comments, then for every `for (`, `foreach (` or `while (` statement body found by brace matching from the first `{` after the loop header, assert the body does not contain `InvalidateDevicesFor`. Include a self-test `LoopScanner_FlagsAnInvalidationInsideALoop` that runs the same private scanner over an in-memory string with a `for` loop containing `await _pushDevices.InvalidateDevicesForSessionAsync(...)` and asserts one hit, and over a string where the call sits before the loop (zero hits), so the guard cannot silently pass.
   - `MemberAdminService_KeepsPerSessionRealtimeDisconnect`: the same file still contains `DisconnectDeviceSessionAsync(` and does not contain `DisconnectMemberAsync(` (guards the event-content decision in Findings).
5. Run the Verification commands. In the PR body list the four new behaviour tests and three architecture tests, and state that the per-session statement count for a three-session member went from 3 `UPDATE push_device` to 1.

## Constraints

- Follow `identity-and-deployment`, `csharp-aot`, `testing`, `review-gates`, `do-not-do`. Two-line PPN Systems Apache-2.0 header on the new file, explicit types (no `var`), `this.` on instance members and `_`-prefixed private fields as the surrounding file already does, no `Nx`-prefixed type names, never "Org".
- Every statement stays organization-scoped: the call passes the actor's `context.OrganizationId` through `organizationId` unchanged; add no new SQL.
- Wrong fix 1: calling `_realtimeControl.DisconnectMemberAsync` instead of the per-session disconnect. It changes the pushed event (`DeviceSessionId.Empty` instead of the revoked session id) and would also drop sessions the store did not revoke in other flows. Wrong fix 2: adding `InvalidateDevicesForSessionsAsync` to `IPushDeviceRegistry`/`PostgresPushDeliveryStore`/`PushSql`; those files are owned by another open PR and member-wide already fits these two paths. Wrong fix 3: touching `MemberAccountService` or using the member-wide call there; it must keep the caller's current session working.
- Never add a line-count pin or cap to the new architecture file.
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue, not an ad-hoc change.

## Definition of done

- [ ] `MemberAdminServiceTests.SetDisabled_MemberWithThreeSessions_InvalidatesPushDevicesWithOneMemberWideCall` passes: `ForMemberCalls == 1`, `ForSessionCalls == 0`, three `AccountDisabled` disconnect tuples recorded, the target's three device rows invalidated (including the row with `DeviceSessionId == null`), the other member's row still active.
- [ ] `MemberAdminServiceTests.ResetMemberPassword_MemberWithThreeSessions_InvalidatesPushDevicesWithOneMemberWideCall` passes with the same counters and `AdminRevoked` tuples.
- [ ] `SetDisabled_MemberWithoutSessions_MakesNoPushInvalidationCall` and `SetDisabled_ForbiddenTarget_MakesNoPushInvalidationCall` pass with both counters equal to 0.
- [ ] `MemberSessionPushInvalidationStructureTests.MemberAdminService_DoesNotInvalidatePushDevicesPerSession`, `IdentityServices_NeverAwaitPushInvalidationInsideALoop`, `LoopScanner_FlagsAnInvalidationInsideALoop` and `MemberAdminService_KeepsPerSessionRealtimeDisconnect` pass; reverting the `MemberAdminService.cs` change (restoring the per-session call inside the loop) makes the first two fail (state in the PR body that this was checked locally by temporarily reverting).
- [ ] `git grep -n "InvalidateDevicesForSessionAsync" -- server/Nx.Application/Identity/MemberAdminService.cs` prints nothing; the existing `MemberAdminServiceTests` (including the lines asserting `Disconnected` tuples) still pass unchanged.
- [ ] All Verification commands exit `0` with `0 Warning(s), 0 Error(s)`.

## Verification

```pwsh
# Run sequentially, never in parallel, target .csproj directly:
dotnet build server/Nx.Application/Nx.Application.csproj -c Release
dotnet test tests/server/Nx.Application.Tests/Nx.Application.Tests.csproj -c Release --filter "FullyQualifiedName~MemberAdminServiceTests" --verbosity minimal
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
```

## Out of scope

- `MemberAccountService` per-session loop (`RevokeOtherSessions`): needs a batched registry method in files owned by another open PR; follow-up prompt after that PR merges.
- Any change to `IPushDeviceRegistry`, `PostgresPushDeliveryStore`, `PushSql`, `ISessionRealtimeControl`, `SessionRealtimeControl`, stores, migrations, wire contracts or manifests.
- `IdentitySessionService` sign-in/resume read paths (already batched and covered by `SessionResumeReadBatchTests`), `MemberPermissionResolver`, `OrganizationRbacService`, and `DataSubjectErasureRunner` (its per-session loop runs only the in-memory disconnect).
- Line-count pins or caps of any kind.
