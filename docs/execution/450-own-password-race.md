# 450 — A member's password change cannot undo a reset, a disable or an erasure

> **Type:** fix
> **Scope:** server
> **Depends on:** nothing (PR #591 is on `master`)
> **Declared paths:**
> - `server/Nx.Application/Identity/**`
> - `server/Nx.Abstractions/Persistence/Identity/**`
> - `server/Nx.Infrastructure/Persistence/Identity/**`
> - `tests/server/Nx.Application.Tests/**`, `tests/server/Nx.Server.TestDoubles/**`, `tests/server/Nx.Host.Tests/**`

## Findings

PR #591 made the sign-in write conditional on the password hash and the status it verified. The member's own password change has the same gap. Read in the code, not reproduced; start with a failing test.

- `MemberAccountService.ChangeOwnPasswordAsync` reads the member, verifies the current password, hashes the new one (slow on purpose) and calls `UpdateMemberPasswordAsync`.
- `MemberSql.UpdateMemberPassword` has no condition beyond the id. An admin reset, a disable or an erasure that commits in between is overwritten: the reset password stops working, `must_change_password` is cleared, an erased member gets a password hash again. The audit log then shows a change that should have been refused.
- `PostgresMemberAdministrationStore.ResetMemberPasswordAsync` uses the same statement under a member lock and is right to have no such condition.
- With `RevokeOtherSessions`, the password and the revocation are two transactions. If the second fails, the password is changed and the other devices stay signed in, while the member gets an error.

PR #591 has another rule without a test: a sign-in whose write is refused keeps the failed-attempt counters (`PasswordSignInFlow`, the two lines after the write).

## Tasks

1. Write the new hash only while the member still has the verified hash and may still act. A refused write leaves nothing: no audit row, no revocation. Take the shape #591 uses and keep the admin statement as it is.
2. Answer a refused write with an existing status, such that no client tells the member the password was changed. Say in the PR what the member sees in the app and in the portal. No new wire value.
3. Decide whether the password and the revocation of the other sessions belong in one transaction, and say why. If yes, keep the lock order of #591: `member` before `device_session`. Pushes and disconnects stay after the commit.
4. Add the missing test for the counters.

## Definition of done

- [ ] Integration tests on PostgreSQL, each failing on `master`: a reset, a disable and an erasure that commit between the check and the write. Without a race the change still works, also for a member who has no password hash yet.
- [ ] Two own changes at once: exactly one wins.
- [ ] The test double refuses in the same cases as PostgreSQL.
- [ ] No hash or password in a log line or an exception.
- [ ] Every `Verification` command exits `0`; what needs Docker is named in the PR.

## Verification

```bash
dotnet build server/Nx.Host/Nx.Host.csproj -c Release
dotnet test tests/server/Nx.Application.Tests/Nx.Application.Tests.csproj -c Release --filter "Category!=Integration" --verbosity minimal
dotnet test tests/server/Nx.Host.Tests/Nx.Host.Tests.csproj -c Release --filter "Category!=Integration" --verbosity minimal
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
```

## Out of scope

- The connection side of a revoked session (prompt 451), clients, contracts, migrations.
