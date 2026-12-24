# 552 — A Zalo connection that keeps being cut for silence is cut less and less often

> **Type:** fix (satellite)
> **Scope:** `Nx.Connector.Zalo`
> **Depends on:** 551 (merged)
> **Declared paths:**
> - `satellites/Nx.Connector.Zalo/Runtime/ZaloAccountRuntime.cs`
> - `satellites/Nx.Connector.Zalo/Runtime/ZaloRestartState.cs`
> - `satellites/Nx.Connector.Zalo/Runtime/ZaloClientFactory.cs`
> - `satellites/Nx.Connector.Zalo/Internal/Logging.cs` (only if the line of event 5269 gains the limit)
> - `tests/satellites/Nx.Connector.Zalo.Tests/`
> - `docs/execution/552-zalo-silence-limit-backs-off.md`

## Findings (master 122524b4)

1. `Zalo.Net` 1.1.2 cuts a connection after `ZaloWebClient.SilenceTimeout` (3 minutes by default) without data, once the server has answered three periodic syncs, and logs in again. Whether Zalo answers every sync on a quiet account is not known. If it answered three and then stopped on a healthy connection, a quiet account would be cut and logged in again about every 5 minutes, 250 to 300 times a day (measured from the package's timings in the review of #721). Many logins in a short time risk a ban, as the summary of `ZaloRestartState` says, and nothing in nx slows this down: a reconnect inside the library records no fault.
2. `ZaloWebClient.SilenceTimeout` is settable and is read each time the library starts a listener, so a value set when a loss is reported applies to the next connection. `IZaloClient` does not have the member; `IZaloClientFactory` is the seam that knows the concrete type.
3. `ZaloAccountRuntime.TrackConnection` knows at each loss how long the connection had lasted. The library reports the cause only as text, which must not be matched.

## Tasks

1. Keep the limit for the next connection per account in `ZaloRestartState`, so that it outlives a run: it starts at 3 minutes; at each loss, a connection that lasted 2 hours or less doubles it, up to 30 minutes, and only one that lasted longer than a fixed 2 hours (its own constant, separate from `StableRun`) sets it back to 3 minutes. Name the numbers as constants and say in the summary why (a cut for silence can then repeat quickly only while the limit climbs; a message that arrives now and then on a quiet account must not set it back; 30 minutes still finds a path that is really dead). Changed after the review of #722: the first rule, short meaning no longer than twice the limit in force, did not back off when anything arrived after the first syncs.
2. Give the client that limit when it is created and at each loss, before the library connects again. `OnStatus` runs on the listener thread while the library waits for it, so setting it there is in time; do no I/O there. State which threads read and write the value and make that safe.
3. A person's start (`AllowNow`) and a changed proxy set the limit back to 3 minutes, like the restart delay.
4. Correct the comment above `TrackConnection`: a stop for the proxy does count as a loss; only a stop, a lost lease and a terminal status do not.

## Definition of done

- [ ] A test drives losses at about the limit plus 100 s and sees 3, 6, 12, 24, 30, 30 minutes given to the client, each before the next `Connected`.
- [ ] Tests show that connections of 400 s each climb to 30 minutes and stay, that a loss after 61 minutes with 30 in force stays at 30, and both sides of the 2-hour boundary; one shows the value survives a new runtime object for the same account.
- [ ] A test shows a manual start and a changed proxy set it back.
- [ ] A test on the real `ZaloWebClient` (no network) shows the factory's seam sets `SilenceTimeout`.
- [ ] A test covers the loss logged when the proxy ends the run (missing since #721).
- [ ] Each new test fails when its change is reverted.
- [ ] The PR text says, with the calculation, the highest number of logins a day that cuts for silence alone can cause over any mix of connection lengths, and that losses of a broken network are not bounded by this.

## Constraints

- No new setting, column or contract value. No change to `RecordFault` and its delays.
- Never match the text of a library status.

## Verification

`Nx.Connector.Zalo.Tests` and `Nx.Architecture.Tests` as `AGENTS.md` says.

## Out of scope

Changes in `Zalo.Net`; showing the limit in the app or the portal.
