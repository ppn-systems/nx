# 444 — A satellite finishes the sends in flight when it stops

> **Type:** fix
> **Scope:** satellites, deploy
> **Depends on:** none. PR #587 (prompt 441) changes the SIGTERM handler in `satellites/Nx.FCM/Program.cs` and adds `tests/deploy/satellite-smoke.sh`; leave those lines to it and merge `master` when it lands.
> **Declared paths:**
> - `satellites/Nx.Satellites.Runtime/**`, `satellites/Nx.FCM/**`
> - `satellites/Nx.Connector.Zalo/Outbound/**`, `satellites/Nx.Connector.Zalo/Runtime/ZaloConnectorSupervisor.cs`, `satellites/Nx.Connector.Zalo/Program.cs`
> - `satellites/Nx.Connector.Messenger/Outbound/**`, `satellites/Nx.Connector.Messenger/Runtime/MessengerConnectorSupervisor.cs`, `satellites/Nx.Connector.Messenger/Program.cs`
> - `deploy/docker-compose.yml`, `deploy/README.md`
> - `tests/satellites/**`, `tests/deploy/**`
> - `.agents/skills/omnichannel/SKILL.md`, only for a line that this change makes wrong

## Findings

Read in the code at `58a366a1`; not reproduced.

- One token carries both "stop taking work" and "abandon the call". When a connector stops, `ProviderCall.RunAsync` cancels a send that has passed the send fence. The job stays `sending` until `SendLease` (10 minutes) ends, and then the message is failed with `send_outcome_unknown`, although the customer may have received it. Every deploy can do this to one message per account.
- The same token goes to `CompleteOutboundJobAsync` and `FailOutboundJobAsync`. A stop between the provider's answer and that write loses a known outcome: the customer has the message, the agent sees a failure.
- `ConnectorRunLoop` already waits for running passes for a budget of 10 seconds, but those passes were cancelled at the same moment, so the wait saves nothing.
- `PushWorker.ProcessOrganizationAsync` records a batch only after every send of it ended. A stop cancels the sends, `Task.WhenAll` throws and nothing is recorded, not even for the pushes already delivered. After `StaleClaimAge` (5 minutes) they are sent again, so a device shows the same notification twice.
- `deploy/docker-compose.yml` sets no `stop_grace_period`, so Docker kills a service after 10 seconds. The shutdown budgets in the code add up to more than that: Zalo waits 10 seconds for the passes and up to 10 for the sessions.

## Tasks

1. After the stop signal a satellite takes no new work: no new claim, no new provider call, no wait for a pacing slot. Jobs that were claimed and not started are released at once, as today.
2. A provider call that has started may finish within a fixed drain time. Past it the call is cancelled and the outcome stays unknown, as today; it is never sent again automatically.
3. A known outcome is always written. The write after a provider call does not take the stop signal; it has a short time limit of its own.
4. `Nx.FCM` records the outcomes it has when the drain ends. Jobs whose send never started go back to pending without waiting for the stale-claim age, if the store can already do this; otherwise leave them and say so in the PR.
5. Set `stop_grace_period` for the satellites so that drain, write and closing the sessions fit in it with a margin, and state the sum next to the constants. An idle satellite still stops at once.
6. The drain belongs in the shared runtime, once for both connectors: a new platform gets it without code of its own (owner decision D15).

## Definition of done

- [ ] Tests for both connectors through the shared contract tests: the stop comes during the provider call and the call then succeeds: the job is completed with the provider's id. The stop comes between the answer and the write: the job is completed. The call outlasts the drain: one call, no second send, the outcome is unknown. A claimed job that was not started is released.
- [ ] Tests for `Nx.FCM`: a stop in the middle of a batch records the pushes that were delivered, and a send that hangs does not hold the process past the drain.
- [ ] Each of these fails on the old code, or the PR says which one describes unchanged behaviour. Existing tests that fix the old behaviour (`Characterize_ShutdownCancellation_AfterFence_DoesNotFailTheJob` is one) are rewritten for the new one, not kept beside it.
- [ ] Tests use a fake clock or signals, not real waits of seconds.
- [ ] No message text, phone number, token or name in a log line.
- [ ] Every `Verification` command exits `0`.

## Verification

```bash
dotnet test tests/satellites/Nx.Satellites.Runtime.Tests/Nx.Satellites.Runtime.Tests.csproj -c Release --verbosity minimal
dotnet test tests/satellites/Nx.Connector.Zalo.Tests/Nx.Connector.Zalo.Tests.csproj -c Release --filter "Category!=Integration" --verbosity minimal
dotnet test tests/satellites/Nx.Connector.Messenger.Tests/Nx.Connector.Messenger.Tests.csproj -c Release --filter "Category!=Integration" --verbosity minimal
dotnet test tests/satellites/Nx.FCM.Tests/Nx.FCM.Tests.csproj -c Release --filter "Category!=Integration" --verbosity minimal
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
bash tests/deploy/run.sh
```

## Out of scope

- The retry policy, the leases and `MaxAttempts`; SQL and schema; the inbound path; `Nx.Host` and `Nx.Sidecar`.
