# 447 — A sign-in cannot win against a disable, a password change or an erasure

> **Type:** fix
> **Scope:** server
> **Depends on:** PR #586 (merged)
> **Declared paths:**
> - `server/Nx.Infrastructure/Persistence/Identity/**`, `server/Nx.Infrastructure/Persistence/DataSubjects/**`
> - `server/Nx.Application/Identity/PasswordSignInFlow.cs`, `server/Nx.Application/Identity/MemberAccountService.cs`
> - `server/Nx.Abstractions/Persistence/Identity/**`, `server/Nx.Domain/Identity/**`
> - `tests/server/Nx.Application.Tests/**`, `tests/server/Nx.Host.Tests/**`, `tests/server/Nx.Server.TestDoubles/**`

## Findings

Read in the code at `058ee69f`; not reproduced. Start with failing tests.

- `PasswordSignInFlow` reads the member, verifies the password (PBKDF2, so this takes a while) and checks the status. `CompletePasswordSignInAsync` then writes the session without looking again. What commits in between is ignored:
  - A password reset or change revokes the sessions of that moment. A sign-in with the old password that was already verified adds a live session afterwards, and it stays valid until it expires.
  - A disable: `ActivateMember` sets the status to active whatever it is now. A member who signs in for the first time while an admin disables the account is active again.
  - An erasure: the same statement would make an erased member active and write `last_seen_at` again.
- `ScrubMemberAsync` locks the sessions and then the `member` row. A sign-in, a disable and a password reset lock the `member` row first. Two of them at once can deadlock, and the one that is aborted may be the erasure or the disable.

## Tasks

1. The transaction that writes the session proves, under the lock of the `member` row, that the status and the password hash are still the ones that were verified. If not, nothing is written: no session, no status, no `last_seen_at`, no success in the audit log. The reply is the one the member would get when signing in at that moment, and it tells an outsider nothing new.
2. A change that waits for the sign-in instead revokes the session that the sign-in wrote.
3. `ChangeOwnPasswordAsync` writes the password and revokes the other sessions in two transactions. Check that task 1 closes the gap between them, and say in the PR why, or put them in one.
4. Erasure locks the `member` row first, like the others. Look for any other transaction that takes the two tables in the opposite order.
5. No extra round trip on the normal sign-in path; `SessionResumeRoundTripIntegrationTests` and its neighbours count them.

## Definition of done

- [ ] Database tests with two overlapping transactions, each in both orders: sign-in against disable (first sign-in and later ones), password reset, own password change with "sign out other devices", and erasure. After each no live session exists that the later change should have ended, and the status is the one it set. The ones that describe the faults above fail on `master`.
- [ ] A test for erasure against disable that fails on `master` with a deadlock, or the PR says why it cannot be forced.
- [ ] The hash is compared inside PostgreSQL or with `FixedTimeEquals`, and appears in no log, exception or audit row.
- [ ] Integration tests need PostgreSQL. Run them against a local one if you can; otherwise say so and leave them to CI.
- [ ] Every `Verification` command exits `0`.

## Verification

```bash
dotnet build server/Nx.Host/Nx.Host.csproj -c Release
dotnet test tests/server/Nx.Application.Tests/Nx.Application.Tests.csproj -c Release --filter "Category!=Integration" --verbosity minimal
dotnet test tests/server/Nx.Host.Tests/Nx.Host.Tests.csproj -c Release --filter "Category!=Integration" --verbosity minimal
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
```

## Out of scope

- A schema change, the wire contract, the lockout rules, session resume, the clients.
