# 365 — Split identity sessions into sign-in, resume and revocation

> **Type:** refactor
> **Scope:** `server/identity`
> **Depends on:** none
> **Declared paths:**
> - `server/Nx.Application/Identity/IdentitySessionService.cs`
> - `server/Nx.Application/Identity/PasswordSignInFlow.cs`
> - `server/Nx.Application/Identity/SessionResumeFlow.cs`
> - `server/Nx.Application/Identity/SessionRevoker.cs`
> - `tests/architecture/Nx.Architecture.Tests/AccountAccessPolicyStructureTests.cs`
> - `tests/architecture/Nx.Architecture.Tests/IdentityAndPushBoundaryTests.cs`
> - `tests/architecture/Nx.Architecture.Tests/IdentityHandlerStructureTests.cs`
> - `tests/architecture/Nx.Architecture.Tests/MemberTargetAuthorityStructureTests.cs`
> - `tests/server/Nx.Application.Tests/SessionRevokerTests.cs`

## Context

`IdentitySessionService` holds three unrelated responsibilities: proving a password, resuming and rotating a session token, and ending sessions. The first two are security-critical methods of more than a hundred lines, and the third repeats one sequence four times.

## Findings

- Verified: `SignInWithPasswordAsync` and `AppendSignInFailureAsync` use the organization store, member directory, throttle, permission resolver, session store and audit writer.
- Verified: `AuthenticateSessionAsync` uses the session store, the resume snapshot, push devices and realtime control.
- Verified: the sequence "revoke in the store, invalidate push devices, disconnect realtime" is written out in the token-reuse branch, in both branches of `SignOutAsync`, and in `RevokeDeviceSessionAsync`.
- Verified: about 30 test files construct `IdentitySessionService` directly, and `IIdentitySessionService` is the only production entry point. Its constructor must therefore stay as it is.
- Verified: the sequences differ in one point. `RevokeDeviceSessionAsync` stops when the store reports nothing revoked; sign-out and token reuse continue with push and realtime regardless of the result.
- Suspected: none.

## Tasks

1. `SessionRevoker` (internal sealed): one method for one session and one for all sessions of a member. Each revokes, invalidates push devices when a registry is present, and disconnects, in that order. The single-session method takes a flag or has a separate overload for "stop when nothing was revoked", and returns whether a row was revoked.
2. `PasswordSignInFlow` (internal sealed): the current sign-in code with its failure audit. Break the method into named private steps: validate, look up, verify, reject, complete. Move the dummy hash with it.
3. `SessionResumeFlow` (internal sealed): the current resume code. Token reuse goes through `SessionRevoker`. Build the success outcome in one place.
4. `IdentitySessionService` keeps its public constructor, creates the three collaborators and delegates. `RevokeDeviceSessionAsync` keeps its authority checks there and ends through `SessionRevoker`.
5. Tests: add `SessionRevokerTests` for the order of calls, no push registry, and the stop rule. In the four declared architecture files, keep tree-wide rules and point them at the new files; delete tests that only pin the text of `IdentitySessionService.cs` when behaviour tests cover the outcome, and list them in the PR.

## Constraints

- `identity-and-deployment`, `csharp-aot`, `testing`, `do-not-do`.
- Behaviour is unchanged, including: exactly one PBKDF2 verification on every path; the failure audit awaited whenever the organization exists; account state revealed only after the password is proven; fixed-time token comparison; no email, slug, token or hash in a log; event id `2002`.
- Every store call keeps `organizationId`.
- Plausible wrong fixes: returning early before the PBKDF2 call; making the four sequences identical although their stop rule differs; registering the flows separately, which would break the constructor used by the tests.
- Before opening the PR, fetch `origin/master`; if it moved, merge it into the branch (no rebase) and verify again.
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue, not an ad-hoc change.

## Definition of done

- [ ] The public constructor of `IdentitySessionService` and `IIdentitySessionService` are unchanged.
- [ ] Only `SessionRevoker.cs` calls both a revoke method of the session store and `ISessionRealtimeControl` among the four production files.
- [ ] No behaviour test outside the declared files changed, and all pass.
- [ ] `SessionRevokerTests` pass.
- [ ] Every `Verification` command exits `0` with `0 Warning(s), 0 Error(s)`.

## Verification

```pwsh
dotnet build server/Nx.Host/Nx.Host.csproj -c Release
dotnet test tests/server/Nx.Application.Tests/Nx.Application.Tests.csproj -c Release --verbosity minimal
dotnet test tests/server/Nx.Host.Tests/Nx.Host.Tests.csproj -c Release --verbosity minimal
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
```

## Out of scope

- Token lifetime, throttle limits, packets, SQL, `MemberAccountService`, and composition.
