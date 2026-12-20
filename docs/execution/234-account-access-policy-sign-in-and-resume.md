# 234 — Extract AccountAccessPolicy: one pure Domain decision for "may this member sign in / resume / act as self", replacing four inlined status checks

> **Coordinator decisions (binding):**
> - Dev phase: no wire, contract, migration or SQL change; `WireProtocol.Version` stays 1; golden manifests untouched. Every `IdentityAuthFailure` and `OpStatus` result stays identical for every input.
> - No path in `inflight.txt` is touched (no Identity path is in flight; verified by grep).
> - Owner decision: no line-count pin, cap or budget in any test. Lock the design with structural tests only.
> - The executor has no Docker: run only non-Testcontainers tests (`--filter "FullyQualifiedName!~Integration"`).

> **Type:** refactor
> **Scope:** `server/identity` (Domain policy + Application services) plus unit and architecture tests
> **Depends on:** none (226 `MemberTargetAuthorityGuard` is already merged and untouched)
> **Declared paths:**
> - `server/Nx.Domain/Identity/AccountAccessPolicy.cs` (new)
> - `server/Nx.Application/Identity/IdentitySessionService.cs`
> - `server/Nx.Application/Identity/MemberAccountService.cs`
> - `tests/server/Nx.Application.Tests/AccountAccessPolicyTests.cs` (new)
> - `tests/server/Nx.Application.Tests/SignInAccountStateTests.cs` (new)
> - `tests/architecture/Nx.Architecture.Tests/AccountAccessPolicyStructureTests.cs` (new)

## Context

The rule "which organization/member states may authenticate" is an identity business rule, but it is written as raw enum comparisons inside `IdentitySessionService` twice (once for password sign-in, once for session resume) with a deliberate asymmetry (an `Invited` member may sign in, which activates them, but may not resume a session), and `MemberAccountService` repeats a third form ("must be `Active`") twice. This prompt follows prompts 218/225/226: one pure static Domain policy with a full decision table, services decide through it, and an architecture test fails if the comparisons are re-inlined. Behaviour is unchanged; this is a pure refactor.

## Findings

- Verified: sign-in gate in `server/Nx.Application/Identity/IdentitySessionService.cs:136-146`: `organization.Status == OrganizationStatus.Suspended` -> `IdentityAuthFailure.OrganizationSuspended` (checked first, `:136`), then `member.Status != MemberStatus.Active && member.Status != MemberStatus.Invited` -> `IdentityAuthFailure.AccountDisabled` (`:142`). Each branch also appends a failed-sign-in audit row with that failure (`:138`, `:144`); the audit calls must stay.
- Verified: activation rule `bool activateMember = member.Status == MemberStatus.Invited;` at `IdentitySessionService.cs:167`, passed to `CompletePasswordSignInAsync`.
- Verified: resume gate at `IdentitySessionService.cs:342-350`: suspended -> `OrganizationSuspended` (`:342`), then `member.Status != MemberStatus.Active` -> `AccountDisabled` (`:347`). Invited is rejected here, pinned by `SessionResumeCharacterizationTests.Resume_MemberInvited_AccountDisabled_NoRotation` (`tests/server/Nx.Application.Tests/SessionResumeCharacterizationTests.cs:218`); suspended and disabled are pinned at `:180` and `:195`.
- Verified: `MemberAccountService.cs:173` (`ChangeOwnPasswordAsync`: `member is null || member.Status != MemberStatus.Active` -> `OpStatus.NotFound`) and `:306` (`UpdateOwnProfileAsync`: `current is null || current.Status != MemberStatus.Active` -> `OpStatus.Forbidden`). The null handling and the differing `OpStatus` stay in the service; only the "Active" predicate moves.
- Verified: password sign-in has NO service-level test for suspended organization, disabled member, or Invited activation (grep of `tests/server/Nx.Application.Tests` for `OrganizationSuspended`/`AccountDisabled` finds only the resume tests and `DataSubjectServiceTests.cs:472`). This prompt adds them against the unmodified behaviour first.
- Verified: `Nx.Domain` already references `Nx.Contracts.Identity` (`server/Nx.Domain/Nx.Domain.csproj`), where `IdentityAuthFailure` (`contracts/Nx.Contracts.Identity/IdentityAuthFailure.cs:9`, `AccountDisabled = 4`, `OrganizationSuspended = 5`, `None = 0`) and `MemberStatus` (`Invited = 1`, `Active = 2`, `Disabled`) live; `OrganizationStatus` is in `server/Nx.Domain/Identity/OrganizationStatus.cs:9`. Pure-policy precedent: `IdentityValidationPolicy`, `RoleAuthorizationPolicy` in `server/Nx.Domain/Identity/`.
- Verified: structural-test precedent `tests/architecture/Nx.Architecture.Tests/MemberTargetAuthorityStructureTests.cs` (reads sources via `RepositoryLayout.Root`, `File.ReadAllText`).
- Verified, NOT in scope: `MemberStatus.Active` checks in `server/Nx.Application/Chat/*` and `Omnichannel/Routing/*` are different (room/agent eligibility) concerns; leave them.
- Suspected (executor confirms): `IdentitySessionServiceTests.cs` has a harness (`harness.SignInPasswordAsync`, `:73`) that can seed an organization and member; to get a suspended organization or disabled/Invited member, mirror `SessionResumeCharacterizationTests` (`UpsertOrganizationAsync(organization with { Status = OrganizationStatus.Suspended })` at `:185`, `DisableMemberAsync` at `:198`, `SeedAsync(status: MemberStatus.Invited)` at `:222`) on `InMemoryIdentityStore`. If a needed seam is only reachable through a type outside Declared paths, copy a minimal private harness into `SignInAccountStateTests.cs`; if that is impossible, file a blocker and keep only the policy and structural tests.

## Tasks

1. `server/Nx.Domain/Identity/AccountAccessPolicy.cs` (new, `public static class AccountAccessPolicy`, namespace `Nx.Domain.Identity`, 2-line header, XML docs, explicit types, no `var`). Members:
   - `public static IdentityAuthFailure EvaluateSignIn(OrganizationStatus organizationStatus, MemberStatus memberStatus)`: suspended organization -> `OrganizationSuspended` first; else `Active` or `Invited` -> `None`; any other member status -> `AccountDisabled`.
   - `public static IdentityAuthFailure EvaluateSessionResume(OrganizationStatus organizationStatus, MemberStatus memberStatus)`: suspended -> `OrganizationSuspended` first; else only `Active` -> `None`; everything else (including `Invited`) -> `AccountDisabled`.
   - `public static bool RequiresActivationOnSignIn(MemberStatus memberStatus)` => `memberStatus == MemberStatus.Invited`.
   - `public static bool CanActAsSelf(MemberStatus memberStatus)` => `memberStatus == MemberStatus.Active` (self-service writes: password change, profile update).
   Pure: no `Task`, no I/O, no `DateTime`, no `Nx.Application`/`Nx.Abstractions` references.
2. `IdentitySessionService.cs`: in `SignInWithPasswordAsync` replace `:136-146` with one `IdentityAuthFailure gate = AccountAccessPolicy.EvaluateSignIn(organization.Status, member.Status);` and `if (gate != IdentityAuthFailure.None)` { append the failed-sign-in audit row with `gate` (same arguments as today: `organization.Id, member.Id, gate, TimeSpan.Zero, now, ct`) and return the outcome with `Failure = gate` }. Keep the comment "The password is proven: only now may the account state be revealed." and keep it AFTER the credential check and BEFORE `ClearConnection`. Replace `:167` with `AccountAccessPolicy.RequiresActivationOnSignIn(member.Status)`. In `AuthenticateSessionAsync` replace `:342-350` with `IdentityAuthFailure gate = AccountAccessPolicy.EvaluateSessionResume(organization.Status, member.Status);` returning `Failure = gate` when not `None`, in the same position (after the `organization is null || member is null` -> `NotProvisioned` check).
3. `MemberAccountService.cs`: replace `member.Status != MemberStatus.Active` (`:173`) with `!AccountAccessPolicy.CanActAsSelf(member.Status)` and `current.Status != MemberStatus.Active` (`:306`) with `!AccountAccessPolicy.CanActAsSelf(current.Status)`. Keep the `is null ||` short-circuit and each site's own `OpStatus`.
4. `tests/server/Nx.Application.Tests/AccountAccessPolicyTests.cs` (new, namespace `Nx.Application.Tests`, `this.`/explicit types/`.ConfigureAwait(true)` style). Full decision table via `[Theory]` over every `OrganizationStatus` x every `MemberStatus` value (use `Enum.GetValues`, so a new enum value forces a decision): `EvaluateSignIn_FullDecisionTable`, `EvaluateSessionResume_FullDecisionTable` (expected values spelled out in the test as an explicit table, not recomputed from the policy), plus `EvaluateSignIn_SuspendedOrganizationWinsOverDisabledMember_ReturnsOrganizationSuspended`, `EvaluateSessionResume_InvitedMember_ReturnsAccountDisabled_ButSignInAllowsIt` (documents the asymmetry), `RequiresActivationOnSignIn_OnlyInvited`, `CanActAsSelf_OnlyActive`.
5. `tests/server/Nx.Application.Tests/SignInAccountStateTests.cs` (new): service-level sign-in tests, written so they pass against the UNMODIFIED code first (pure refactor; if an assertion contradicts current behaviour, fix the test to current behaviour and note it in the PR): `SignIn_SuspendedOrganization_CorrectPassword_ReturnsOrganizationSuspended_NoSession`, `SignIn_DisabledMember_CorrectPassword_ReturnsAccountDisabled_NoSession`, `SignIn_InvitedMember_CorrectPassword_Succeeds_AndActivatesMember` (member status becomes `Active` afterwards), `SignIn_DisabledMember_WrongPassword_ReturnsInvalidCredentials` (state is not revealed before the password is proven). Also assert a `PasswordSignInFailed` audit row exists for the first two (read through the audit writer/store the harness uses).
6. `tests/architecture/Nx.Architecture.Tests/AccountAccessPolicyStructureTests.cs` (new, namespace `Nx.Architecture.Tests`, model on `MemberTargetAuthorityStructureTests.cs`, no line-count assertions):
   - `IdentitySessionService_DecidesSignInAndResumeThroughAccountAccessPolicy`: `IdentitySessionService.cs` contains `AccountAccessPolicy.EvaluateSignIn(`, `AccountAccessPolicy.EvaluateSessionResume(` and `AccountAccessPolicy.RequiresActivationOnSignIn(`, and does NOT contain `OrganizationStatus.Suspended` or `MemberStatus.Active` or `MemberStatus.Invited`.
   - `MemberAccountService_UsesCanActAsSelf`: `MemberAccountService.cs` contains `AccountAccessPolicy.CanActAsSelf(` and no `Status != MemberStatus.Active`.
   - `AccountAccessPolicy_IsPure`: `server/Nx.Domain/Identity/AccountAccessPolicy.cs` exists, is `static class`, and contains none of `Task`, `async `, `using Nx.Application`, `using Nx.Abstractions`, `DateTime`.
   - `AccountAccessPolicy_IsOnlyCalledFromTheIdentityApplicationServices`: scan `server/Nx.Application` `*.cs` (skip `obj`/`bin`); `AccountAccessPolicy.` appears only in `IdentitySessionService.cs` and `MemberAccountService.cs`.

## Constraints

- Skills: `csharp-aot`, `identity-and-deployment`, `testing`, `do-not-do`, `review-gates`. Header on new files, explicit types, `this.` on instance members, `.ConfigureAwait(false)` in `server/`, `.ConfigureAwait(true)` in tests.
- Plausible wrong fix 1: unifying sign-in and resume into one rule. Invited must sign in (activation) but must not resume; `Resume_MemberInvited_AccountDisabled_NoRotation` must stay green unmodified.
- Plausible wrong fix 2: evaluating the account state before the PBKDF2 verification, or returning `OrganizationSuspended`/`AccountDisabled` for a wrong password. The constant-time, no-enumeration order in `SignInWithPasswordAsync` (`:113-135`) must be untouched; the policy is called only after the password is proven.
- Plausible wrong fix 3: moving the audit append or `ClearConnection`/`ClearAccount` into the policy or reordering them; the policy returns a failure code only.
- Plausible wrong fix 4: widening `CanActAsSelf` to Invited, or applying the policy to Chat/Omnichannel `MemberStatus.Active` checks.
- No contract, wire, DB or migration change; no handler, `IIdentitySessionService` or DI change; do not edit existing tests; no line-count tests.
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue, not an ad-hoc change.

## Definition of done

- [ ] `IdentitySessionService.cs` contains no `OrganizationStatus.Suspended`, `MemberStatus.Active` or `MemberStatus.Invited`; `MemberAccountService.cs` contains no `Status != MemberStatus.Active`; `AccountAccessPolicyStructureTests` (4 tests) pass.
- [ ] `AccountAccessPolicy.EvaluateSignIn(Suspended, Disabled)` returns `IdentityAuthFailure.OrganizationSuspended`; `(Active, Invited)` and `(Active, Active)` return `None`; `(Active, Disabled)` returns `AccountDisabled`; `EvaluateSessionResume(Active, Invited)` returns `AccountDisabled`; table tests cover every enum combination.
- [ ] `SignInAccountStateTests` pass: suspended organization -> `OrganizationSuspended`, disabled member -> `AccountDisabled`, Invited member -> `Succeeded == true` and member status `Active`, wrong password -> `InvalidCredentials` regardless of state.
- [ ] All pre-existing `SessionResumeCharacterizationTests`, `IdentitySessionServiceTests`, `IdentityGuardsServiceTests`, `StandaloneAuthAndRbacTests` pass unmodified.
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

- `MemberStatus.Active` checks in `server/Nx.Application/Chat/*` and `Omnichannel/Routing/*`; `MemberTargetAuthorityGuard`; `DataSubjectService`; last-owner protection; `ConnectionAuthThrottle`.
- Any change to `IdentityAuthFailure`/`OpStatus` values, audit contents, handlers, DI (`IdentityServices.cs`), contracts or SQL.
- Moving `IdentityValidationPolicy` checks (already pure) or the duplicated `NormalizeSlug`/`IsValidSlug` call pairs (small, not a business rule).
