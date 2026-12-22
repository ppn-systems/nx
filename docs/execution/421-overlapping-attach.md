# 421 — Overlapping sign-ins of one account leave no session behind

> **Type:** fix
> **Scope:** ui
> **Depends on:** none (PR #544 is merged)
> **Declared paths:**
> - `ui/Nx.UI.ViewModels/Shell/**`
> - `tests/app/Nx.UI.Tests/Shell/**`

## Findings

- Verified by the review of PR #544: with A attached and its close held open, attach X and then Y for the same account. Y finishes first and is active; when A's close ends, X replaces Y in `WorkspaceScopeRegistry.Set`, which overwrites without disposing. Y keeps its connection and its event subscriptions, even after the shell is disposed. No way to reach it through today's screens is known; a sign-in from a push or a second window would.
- Verified by the same review: when a load throws, `AttachSessionAsync` removes the scope, which disposes the session, and then `RestoreLastSessionAsync` (its `finally`) and `PrivacyGateCoordinator.AttachPendingAsync` (its `catch`) release the same session again. Harmless today because both calls are idempotent, but nobody can say who owns the session.
- Verified: `DisposeAllAsync` enumerates the dictionary across an `await`, so an attach that lands meanwhile throws.

## Tasks

1. One rule for the owner of a session, written on `AttachSessionAsync`: from the call on, the shell owns it and disposes it exactly once, however the attach ends. Callers release only what they never handed over.
2. Of two overlapping attaches of one account, the one started last wins, and every other one is disposed. No scope is overwritten without being disposed. Attaches of different accounts stay independent.
3. Disposing the shell while an attach runs disposes both the old and the new session, once each.
4. Keep what #544 established: no disposed workspace is ever active, a replaced load changes nothing the caller sees.

## Definition of done

- [ ] Tests for both orders of the overlap, a load that throws on restore and on the privacy gate, and shell disposal during an attach. They count disposals and live subscriptions, use held tasks instead of delays, and fail without the change.
- [ ] `AttachSessionRaceTests` and `WorkspaceScopeLifecycleTests` still pass. One is changed only if it pinned a second release.
- [ ] Every `Verification` command exits `0`.

## Verification

```bash
dotnet build app/Nx.Desktop/Nx.Desktop.csproj -c Release
dotnet test tests/app/Nx.UI.Tests/Nx.UI.Tests.csproj -c Release --verbosity minimal
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
```

## Out of scope

- The sign-in form, the privacy notice itself, and the session classes in `app/`.
