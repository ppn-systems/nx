# 409 — An event relay that stays bounded when the database is slow

> **Type:** perf
> **Scope:** server
> **Depends on:** none
> **Declared paths:**
> - `server/Nx.Host/Omnichannel/{OmnichannelEventRelay,OrganizationDispatchQueue}.cs` and new files next to them
> - `server/Nx.Host/Logging/**` or the file that holds the relay's log messages: only messages of the relay
> - `tests/server/Nx.Host.Tests/**`: only tests of the relay and the queue

## Findings

- Verified (review of PR #525): the listener now only queues each notification, so nothing slows it down when the relay cannot keep up. Every notification keeps a task chain in memory, without a limit.
- Verified: `OrganizationDispatchQueue` keeps the last task of every organization for the life of the process.
- Verified (same review): work that waits for a timeout of the database holds one of four slots for each notification. Four such organizations stop the relay of all others.
- Verified: a notification carries only ids. The relay reads the state when it runs, so two waiting notifications for the same row lead to the same event twice. Clients converge through sync when an event is missing.
- Hypothesis: joining equal waiting notifications and a limit for each organization are enough. When the limit is reached, dropping is allowed, because of the sync.

## Tasks

1. A notification equal to one that still waits is not queued again. One that arrives while its equal is already running must run again, or the last state is lost.
2. Limit what waits for one organization. Beyond it drop, and log that once for each episode with a count and no ids of rows, not once for each notification.
3. Hold nothing for an organization that has no work.
4. Find out whether one stalled organization can be kept from using the slots again and again, so that healthy ones go on. If a small change does it, do it; else say what it would take.

## Constraints

- The order within one conversation stays: a later event never carries an older state than an earlier one.
- A login progress event of a QR code goes only to its requester and must not be dropped in favour of others without a reason in the PR.
- No new configuration variable. No payload in a log.

## Definition of done

- [ ] Tests without sleeps for: joining, the run-again case, the limit with one log entry, no entry left after idle, and a healthy organization that goes on while four others stall. Each fails without its change.
- [ ] Shutdown still waits for running work and drops waiting work.
- [ ] Every `Verification` command exits `0` with `0 Warning(s), 0 Error(s)`.

## Verification

```pwsh
dotnet build server/Nx.Host/Nx.Host.csproj -c Release
dotnet test tests/server/Nx.Host.Tests/Nx.Host.Tests.csproj -c Release --verbosity minimal
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
```

## Out of scope

- What the notifier publishes and to whom, and the satellites.
