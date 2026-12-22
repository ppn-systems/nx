# 462 — Every Zalo call ends in time

> **Type:** fix
> **Scope:** satellites
> **Depends on:** none
> **Declared paths:**
> - `satellites/Nx.Connector.Zalo/**`
> - `satellites/Nx.Satellites.Runtime/**` only for the shared bounded-call helper
> - `tests/satellites/**`

## Findings

- `NX_ZALO_CALL_TIMEOUT_SECONDS` (`ZaloConnectorOptions.CallTimeout`, 30 s) limits outbound sends, older history and conversation markers. Other calls to Zalo have no limit of their own:
  - `ZaloFriendCommandHandler` (find by phone, friend request, undo) and `ZaloThreadCommandHandler` (seen, recall) pass `Timeout.InfiniteTimeSpan` to `ProviderCall.RunAsync`;
  - `ZaloLoginCommandHandler` (`LoginWithSessionAsync`), `ZaloGroupDirectory` (`GetAllGroupsAsync`), `ZaloAvatarRefresher` (`GetUserProfileAsync`), and what `ZaloBackfillCoordinator`, `ZaloSessionBootstrap` and `ZaloAccountRuntime` call: check each.
- A call that never answers keeps its command running until the Host expires it, holds what it holds meanwhile (for example the gate of an entry in `ZaloGroupDirectory`, a slot of the avatar refresher), and delays the stop of the connector.
- `ZaloHistoryCommandHandler.CallAsync` writes by hand what `ProviderCall.RunAsync` does.

## Tasks

1. List every call into `Zalo.Net` in the PR, with the limit it had and the one it has now. Every one ends within `CallTimeout`, or within another limit for which the PR gives the reason (a QR login waits for a person).
2. All of them use the one shared helper.
3. A time-out is told apart from a stop of the connector. For a call that may have taken effect (friend request, undo, recall, seen) a time-out never means "not done": it is recorded with the outcome the contract has for "not known", as a stop during such a call is today, and the call is not made again by itself.
4. A call that Zalo answers after the time-out does nothing any more and is observed, so that no unobserved exception and no late write follows.

## Constraints

- No automatic repeat of any call. The rate limits per account (owner decision D16, `omnichannel` skill) count a timed-out call as made.
- No phone number, name or message text in a log.
- `Zalo.Net` itself is not changed. If a call ignores its token, bound it from outside and name it in the PR.

## Definition of done

- [ ] For each changed call a test with a double that never answers and a fake clock: the command ends, with the right outcome, and the next command of that account runs. It fails on `master`.
- [ ] A test that a group directory or avatar entry can be used again after a time-out.
- [ ] A test that no path calls `ProviderCall` with an infinite limit, or a type that makes it impossible.
- [ ] Every `Verification` command exits `0`.

## Verification

```bash
dotnet build satellites/Nx.Connector.Zalo/Nx.Connector.Zalo.csproj -c Release
dotnet test tests/satellites/Nx.Connector.Zalo.Tests/Nx.Connector.Zalo.Tests.csproj -c Release --verbosity minimal --filter "Category!=Integration"
dotnet test tests/satellites/Nx.Satellites.Runtime.Tests/Nx.Satellites.Runtime.Tests.csproj -c Release --verbosity minimal --filter "Category!=Integration"
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
```

## Out of scope

- The Messenger connector, new command outcomes in the contracts, the Host.
