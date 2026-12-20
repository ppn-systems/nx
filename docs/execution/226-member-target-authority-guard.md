# 226 — Extract MemberTargetAuthorityGuard: one "caller may act on target member" authority check for member admin, session revoke and role assignment

> **Type:** refactor
> **Scope:** `server/identity` (Application + Domain) plus tests
> **Depends on:** none
> **Declared paths:**
> - `server/Nx.Domain/Identity/RoleAuthorizationPolicy.cs`
> - `server/Nx.Application/Identity/MemberTargetAuthorityGuard.cs` (new)
> - `server/Nx.Application/Identity/MemberAdminService.cs`
> - `server/Nx.Application/Identity/IdentitySessionService.cs`
> - `server/Nx.Application/Identity/OrganizationRbacService.cs`
> - `tests/server/Nx.Application.Tests/MemberTargetAuthorityGuardTests.cs` (new)
> - `tests/architecture/Nx.Architecture.Tests/MemberTargetAuthorityStructureTests.cs` (new)

## Context

Three Application services each re-implement the same authority decision "the caller strictly outranks the target member and holds every effective permission the target holds": resolve the target's `EffectivePermissionSet` through `IMemberPermissionResolver`, then call `RoleAuthorizationPolicy.HasStrictPriorityAuthority(...) && RoleAuthorizationPolicy.CallerHoldsAllEffectivePermissions(...)`, mapping failure to `OpStatus.Forbidden`. This prompt moves the pure decision into `Nx.Domain` as one static policy method and the "resolve + decide + map to status" step into one internal Application guard, then makes the three services use it. Every `OpStatus` result and every call order stays identical. Model: prompt 217 (`docs/execution/217-room-moderation-actor-guard.md`, `server/Nx.Application/Chat/CallerRoomAccessGuard.cs`). Per owner decision there are no line-count tests; the design is locked structurally.

## Findings

- Verified duplicate 1: `MemberAdminService.GuardTargetAsync` (`server/Nx.Application/Identity/MemberAdminService.cs:347-387`) runs, in order: empty target id -> `NotFound` (`:353-356`); `GetMemberAsync(context.OrganizationId, ...)` null -> `NotFound` (`:358-364`, a target of another organization is never found because the lookup is scoped by the caller's `OrganizationId`); `target.Id == context.MemberId` -> `Invalid` (`:366-369`); erased disabled target -> `Conflict` (`:371-377`); then the authority pair at `:379-385` -> `Forbidden`. Used by `SetDisabledAsync` (`:123`), `UpdateAsync` (`:200`), `ResetPasswordAsync` (`:266`).
- Verified duplicate 2: `IdentitySessionService.RevokeDeviceSessionAsync` (`server/Nx.Application/Identity/IdentitySessionService.cs:471-545`): after the session row/owner-claim checks (`:478-496`), when `row.MemberId != context.MemberId` it loads the owner (`:498-505`, null -> `NotFound`), resolves `ownerPermissions` through `_permissionResolver` (`:507-509`) and applies the identical authority pair at `:511-515` -> `Forbidden`. Self revoke skips it (`:498`).
- Verified duplicate 3: `OrganizationRbacService.SetMemberRolesAsync` (`server/Nx.Application/Identity/OrganizationRbacService.cs:283-324`): empty target/slugs -> `Invalid` (`:296-299`), `GetMemberAsync` null -> `NotFound` (`:301-308`), resolves `targetCurrent` through `_resolver` (`:310-312`), identical authority pair at `:314-319` -> `Forbidden`. It deliberately has NO self-target rejection (a sole owner re-assigning self is covered by the store's last-owner `Conflict`, `IdentityGuardsServiceTests.cs:33-45`), so the new guard must not add one.
- Verified, NOT a duplicate worth merging: `DataSubjectService.GuardMemberErasureAsync` (`DataSubjectService.cs:293-311`) checks self/last-owner -> `Conflict` and strict priority ONLY (no `CallerHoldsAllEffectivePermissions`) plus a confirmation string; merging would change its result (stricter), so leave it untouched. `OrganizationRbacService` role-level checks (`:88`, `:136`, `:245`) compare a ROLE priority, not a member; leave them.
- Verified: last-owner protection is not duplicated; it lives in the store (`SetMemberRolesOutcome`/`MemberMutationOutcome` -> `Conflict`, see `MemberAdminServiceTests.cs:41` and `IdentityGuardsServiceTests.cs:33`). Do not move it.
- Verified: `RoleAuthorizationPolicy` is the existing pure domain policy (`server/Nx.Domain/Identity/RoleAuthorizationPolicy.cs:42-45` `HasStrictPriorityAuthority`, `:94-117` `CallerHoldsAllEffectivePermissions`; both already used by `ResolveAssignableRoles` for roles at `:167-168`). Owner short-circuit: `IsStandingOwner` (`:33-36`).
- Verified: `Nx.Application` already exposes internals to tests (`server/Nx.Application/Nx.Application.csproj:10` `InternalsVisibleTo Include="Nx.Application.Tests"`); `Nx.Application.Tests` references `Nx.Domain` (`tests/server/Nx.Application.Tests/Nx.Application.Tests.csproj:28`).
- Verified: existing coverage that must stay green unmodified: `MemberAdminServiceTests.cs` (`SetDisabled_Self_ReturnsInvalid :30`, `SetDisabled_LastOwner_ReturnsConflict :41`, `SetDisabled_HigherPriorityTarget_ReturnsForbidden :58`, `ResetPassword_TargetHoldsPermissionCallerLacks_ReturnsForbidden... :213`, `...OwnerCallerOnAuditorTarget_StillSucceeds :272`), `IdentityGuardsServiceTests.cs`, `IdentitySessionServiceTests.cs`, `StandaloneAuthAndRbacTests.cs`. Test fixtures to copy: `MemberAdminServiceTests.Fixture` (`:315-446`: `InMemoryIdentityStore`, `ServerBootstrapService`, `MemberPermissionResolver`, `ContextForAsync`, `AddMemberAsync`, `RecordingRealtimeControl`).
- Suspected (executor confirms before asserting in tests): the in-memory store's `GetMemberAsync` returns null for a member id that exists in a different organization. If the fake does not scope by organization, report a blocker instead of changing the fake (it is outside Declared paths).
- No file in Declared paths is in the in-flight list.

## Tasks

1. `server/Nx.Domain/Identity/RoleAuthorizationPolicy.cs`: add `public static bool CanActOnMemberPermissions(EffectivePermissionSet caller, EffectivePermissionSet target)` returning `HasStrictPriorityAuthority(caller, target.MaxPriority) && CallerHoldsAllEffectivePermissions(caller, target)` (null-check both args with `ArgumentNullException.ThrowIfNull`, XML doc `<summary>`). Do not change any existing method.
2. `server/Nx.Application/Identity/MemberTargetAuthorityGuard.cs` (new, `internal static class`, namespace `Nx.Application.Identity`, 2-line header): `public static async Task<OpStatus> RequireAuthorityOverAsync(IMemberPermissionResolver permissionResolver, EffectivePermissionSet callerPermissions, MemberRecord target, CancellationToken ct = default)` that calls `permissionResolver.ResolveEffectivePermissionsAsync(target, ct).ConfigureAwait(false)` exactly once and returns `RoleAuthorizationPolicy.CanActOnMemberPermissions(callerPermissions, targetPermissions) ? OpStatus.Ok : OpStatus.Forbidden`. It does NOT look up the member, does NOT reject self, does NOT check erasure: those remain per-caller (see Constraints).
3. `MemberAdminService.cs`: in `GuardTargetAsync` replace `:379-385` (resolve + the `HasStrictPriorityAuthority`/`CallerHoldsAllEffectivePermissions` pair) with `OpStatus authority = await MemberTargetAuthorityGuard.RequireAuthorityOverAsync(_permissionResolver, context.Permissions, target, ct).ConfigureAwait(false); return authority == OpStatus.Ok ? (OpStatus.Ok, target) : (authority, null);`. Keep steps 1-4 (empty id, lookup, self, erased) in the same order before it; keep `GuardTargetAsync` as the single private entry used by the three mutations.
4. `IdentitySessionService.cs`: replace `:507-515` (resolve `ownerPermissions` + pair + `return OpStatus.Forbidden`) with a call to `MemberTargetAuthorityGuard.RequireAuthorityOverAsync(_permissionResolver, context.Permissions, owner, ct)`; if the result is not `OpStatus.Ok`, return it. Keep the `row.MemberId != context.MemberId` condition and the owner lookup/`NotFound` exactly as they are.
5. `OrganizationRbacService.cs`: replace `:310-319` (resolve `targetCurrent` + pair) with `MemberTargetAuthorityGuard.RequireAuthorityOverAsync(_resolver, context.Permissions, targetMember, ct)`; return a non-Ok result. `targetCurrent` is not used afterwards (verify by compiling; if the compiler shows a later use, keep a single resolve inside the guard and report it). Keep `Invalid`/`NotFound` steps before it and the "no self rejection" behaviour.
6. Remove `using` directives that become unused only if the compiler/analyzers flag them (warnings are errors).
7. `tests/server/Nx.Application.Tests/MemberTargetAuthorityGuardTests.cs` (new, namespace `Nx.Application.Tests`, `csharp-aot` style: explicit types, `this.`, `.ConfigureAwait(true)`). Pure policy tests on `RoleAuthorizationPolicy.CanActOnMemberPermissions` using `EffectivePermissionSet` built from the standard system roles (see how `MemberAdminServiceTests.ContextForAsync :359-383` obtains `context.Permissions`; use that or `EffectivePermissionSet.FromAssignedRoles(...)` with `SystemRoleCatalog.CreateSystemRoles`):
   - `CanActOn_OwnerOverAnyMember_IsTrue`
   - `CanActOn_AdminOverMember_IsTrue` (higher priority, superset permissions)
   - `CanActOn_EqualPriority_IsFalse` (admin over admin)
   - `CanActOn_LowerPriorityActorOverAdmin_IsFalse` (member over admin)
   - `CanActOn_HigherPriorityButTargetHoldsPermissionCallerLacks_IsFalse` (custom role the caller outranks but holds a node the caller does not; mirrors `MemberAdminServiceTests.cs:213-241`)
   Guard test: `RequireAuthorityOver_ResolvesTargetOnceAndMapsToStatus` using a counting/recording `IMemberPermissionResolver` stub: exactly one `ResolveEffectivePermissionsAsync` call, `OpStatus.Ok` for owner over member, `OpStatus.Forbidden` for equal priority.
   Service-level parity tests on the three callers (reuse `MemberAdminServiceTests.Fixture` shape by copying a small private fixture; build `IdentitySessionService`/`OrganizationRbacService` as `IdentityGuardsServiceTests.Harness` does, `IdentityGuardsServiceTests.cs:26-` ):
   - `SetDisabled_TargetInOtherOrganization_ReturnsNotFound_AndWritesNoAudit` (second organization bootstrapped in the same `InMemoryIdentityStore`; asserts `OpStatus.NotFound`, not `Forbidden`, so existence is not leaked; no `AuditAction.MemberDisabled` row)
   - `SetMemberRoles_TargetInOtherOrganization_ReturnsNotFound`
   - `RevokeDeviceSession_SessionOfOtherOrganizationMember_ReturnsNotFound_AndRevokesNothing`
   - `SetDisabled_EqualPriorityTarget_ReturnsForbidden` (admin disables another admin)
   - `SetMemberRoles_EqualPriorityTarget_ReturnsForbidden`
   - `RevokeDeviceSession_EqualPriorityOwner_ReturnsForbidden_AndRevokesNothing`
   - `SetDisabled_LowerPriorityActor_ReturnsForbidden` (plain member with `OrganizationMemberDisable` granted via a custom role is unnecessary: a caller lacking the permission returns `Forbidden` before the guard, so instead use admin acting on owner)
   - `SetDisabled_SoleOwnerTarget_ByAdmin_ReturnsForbidden_NotConflict` (priority guard fires before the store's last-owner `Conflict`) and keep the existing `SetDisabled_LastOwner_ReturnsConflict` untouched.
   Each asserts the exact `OpStatus`. If any assertion contradicts current behaviour of the unmodified code, fix the test to the pre-refactor behaviour (this is a pure refactor) and note it in the PR.
8. `tests/architecture/Nx.Architecture.Tests/MemberTargetAuthorityStructureTests.cs` (new, namespace `Nx.Architecture.Tests`, model on `RoomModerationGuardStructureTests.cs`; read sources via `File.ReadAllText(Path.Combine(RepositoryLayout.Root, "server", "Nx.Application", "Identity", ...))`). No line-count assertions:
   - `IdentityServices_DoNotInlineThePriorityAndPermissionPair`: `MemberAdminService.cs`, `IdentitySessionService.cs`, `OrganizationRbacService.cs` do not contain `CallerHoldsAllEffectivePermissions(` (member-level pair); `HasStrictPriorityAuthority(` may remain only in `OrganizationRbacService.cs` (role-level checks) and `DataSubjectService.cs`.
   - `MemberAdminService_IdentitySessionService_OrganizationRbacService_UseTheSharedGuard`: each of the three sources contains `MemberTargetAuthorityGuard.RequireAuthorityOverAsync(`.
   - `MemberTargetAuthorityGuard_IsTheOnlyApplicationCallerOfTheMemberPolicy`: scan every `*.cs` under `server/Nx.Application` (excluding `obj`/`bin`); `CanActOnMemberPermissions(` appears only in `MemberTargetAuthorityGuard.cs`, and `CallerHoldsAllEffectivePermissions(` appears in no `server/Nx.Application` file at all.
   - `RoleAuthorizationPolicy_StaysPure`: `server/Nx.Domain/Identity/RoleAuthorizationPolicy.cs` contains `CanActOnMemberPermissions(` and does not contain `Task`, `async ` or `IMemberPermissionResolver`.

## Constraints

- Skills: `csharp-aot`, `identity-and-deployment`, `testing`, `do-not-do`, `review-gates`. Explicit types (no `var`), `this.` on instance members, header on new files, `.ConfigureAwait(false)` in `server/`, `.ConfigureAwait(true)` in tests.
- Plausible wrong fix 1: folding the lookup, self-rejection or erasure checks into the new guard. `SetMemberRolesAsync` must still allow a self-target (no `Invalid`), and `RevokeDeviceSessionAsync` must keep its `NotFound` ordering (row/owner mismatch before authority). The guard is only "resolve + decide + map to `Forbidden`".
- Plausible wrong fix 2: routing `DataSubjectService.GuardMemberErasureAsync` through the guard. That adds a `CallerHoldsAll...` requirement it does not have today and changes results; leave it.
- Plausible wrong fix 3: reordering so the authority check runs before `NotFound`/`Invalid`, which would leak existence of cross-organization or missing targets as `Forbidden`.
- No contract, wire, DB or migration change; `WireProtocol.Version` stays 1; no handler change; do not edit existing tests; no per-file line-count tests.
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue, not an ad-hoc change.

## Definition of done

- [ ] `MemberAdminService.cs`, `IdentitySessionService.cs`, `OrganizationRbacService.cs` contain no `CallerHoldsAllEffectivePermissions(` and each contains `MemberTargetAuthorityGuard.RequireAuthorityOverAsync(`; `MemberTargetAuthorityStructureTests` (4 tests) pass.
- [ ] `RoleAuthorizationPolicy.CanActOnMemberPermissions` returns `true` for owner-over-member and admin-over-member and `false` for admin-over-admin, member-over-admin and the "target holds a permission the caller lacks" case.
- [ ] `SetDisabled`, `SetMemberRoles` and `RevokeDeviceSession` with a target (or session owner) in another organization return `OpStatus.NotFound` and write no audit row; equal-priority targets return `OpStatus.Forbidden`; admin over owner returns `OpStatus.Forbidden` (not `Conflict`).
- [ ] All pre-existing tests in `MemberAdminServiceTests`, `IdentityGuardsServiceTests`, `IdentitySessionServiceTests`, `StandaloneAuthAndRbacTests`, `DataSubjectServiceTests` pass unmodified; `DataSubjectService.cs` is unchanged.
- [ ] All Verification commands exit `0` with `0 Warning(s), 0 Error(s)`.

## Verification

```pwsh
# Run sequentially — never run dotnet build/test in parallel, and target .csproj directly:
dotnet build server/Nx.Domain/Nx.Domain.csproj -c Release
dotnet build server/Nx.Application/Nx.Application.csproj -c Release
dotnet test tests/server/Nx.Application.Tests/Nx.Application.Tests.csproj -c Release --verbosity minimal --filter "FullyQualifiedName!~Integration"
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
```

## Out of scope

- `DataSubjectService` erasure guard, role-level priority checks in `OrganizationRbacService`, omnichannel agent/assignee target validation (`MemberTargetValidationCharacterizationTests` area; a different, batch-read concern).
- Changing who may administer whom, any `OpStatus`, store/SQL, last-owner protection, handlers or `IMemberAdminService`/`IIdentitySessionService` signatures.
- Removing line-count pins elsewhere (prompt 215), splitting any service, or DI changes (`IdentityServices.cs` untouched).
