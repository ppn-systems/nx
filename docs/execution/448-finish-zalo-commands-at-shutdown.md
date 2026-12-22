# 448 — Zalo commands and marker pushes finish at shutdown

> **Type:** fix
> **Scope:** satellites
> **Depends on:** PR #589 (prompt 444)
> **Declared paths:**
> - `satellites/Nx.Connector.Zalo/**`, `satellites/Nx.Satellites.Runtime/**`
> - `server/Nx.Abstractions/Persistence/Omnichannel/**`, `server/Nx.Infrastructure/Persistence/Omnichannel/**`, only if a claimed command that never started needs a way back to pending
> - `deploy/docker-compose.yml`, only `stop_grace_period` of the Zalo connector and its comment
> - `tests/satellites/**`, `tests/server/Nx.Application.Tests/**`, `tests/server/Nx.Server.TestDoubles/**`

## Findings

PR #589 lets a running send finish after the stop signal. It leaves out what else the Zalo connector asks of Zalo. Read in the code, not reproduced; start with failing tests.

- Commands (recall, friend request, withdraw, find by phone, seen, older history) hand the stop token to the provider call. A stop cuts the call, `HandleSafelyAsync` drops the exception and the command stays running until it expires. A friend request or a recall may have reached Zalo while Nx shows that it did not.
- `RecallAsync` writes `MarkRecalledByProviderIdAsync` with the stop token: a recall that Zalo has confirmed can be lost.
- `ZaloConnectorSupervisor.WhenIdleAsync` waits for the send and marker pumps only. Nothing waits for `ZaloCommandProcessor.WhenIdleAsync`, so the sessions close and the process ends under a running command.
- A command that was claimed and never started is not given back either.
- `ZaloConversationMarkerFlusher` hands the stop token to the call, to the write after it and to the release of the rows that were not reached.

## Tasks

1. A provider call that has started may finish within the drain time, and its outcome is written, as for sends. Use what the shared runtime has (`ProviderCall`, `ShutdownTiming`, the write limit); add no second way to do it.
2. After the stop no command and no marker call starts. What was claimed and not started becomes available to the next start at once, if it has not expired.
3. Friend requests, withdrawals, phone lookups and recalls stay at most once: a call whose outcome is unknown is never made again by the connector, and the agent sees "not known", not "failed", where the wire contract has a way to say so. If it has none, say it in the PR and change no contract.
4. The run loop waits for running commands. A sign-in by QR code and a history load may take minutes: they end at the stop and do not use up the drain.
5. Add up the worst case again in `ShutdownTiming` and keep `stop_grace_period` above it.

## Definition of done

- [ ] Tests, each failing on `master` or named in the PR as unchanged behaviour: a stop during a recall and during a friend request that then succeed; a stop between the answer and the write; a claimed command that never started; a stop during a marker call and between two marker rows; a call that outlasts the drain is made once and not repeated after a restart.
- [ ] A test that a QR sign-in in progress does not delay the stop.
- [ ] Clocks and signals, no real waiting.
- [ ] No phone number, name, greeting or message text in a log line, a result or an exception (D16, D17). No limit of D16 changes.
- [ ] Every `Verification` command exits `0`.

## Verification

```bash
dotnet test tests/satellites/Nx.Satellites.Runtime.Tests/Nx.Satellites.Runtime.Tests.csproj -c Release --filter "Category!=Integration" --verbosity minimal
dotnet test tests/satellites/Nx.Connector.Zalo.Tests/Nx.Connector.Zalo.Tests.csproj -c Release --filter "Category!=Integration" --verbosity minimal
dotnet test tests/satellites/Nx.Connector.Messenger.Tests/Nx.Connector.Messenger.Tests.csproj -c Release --filter "Category!=Integration" --verbosity minimal
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
```

If `server/` changes, also build `server/Nx.Host` and run `Nx.Application.Tests` without the integration tests.

## Out of scope

- Message sends (done in #589), `Nx.FCM`, a schema change, new Zalo features, the clients.
