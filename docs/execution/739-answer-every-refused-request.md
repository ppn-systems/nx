# 739 — Answer every request the rate limiter refuses

> **Type:** fix
> **Scope:** `server/Nx.Host`, throttling
> **Depends on:** nothing. In parallel: 729 (`tests/server/Nx.Host.Tests/Nx.Host.Tests.csproj` and the test scripts; you change neither) and 733 (portal).
> **Declared paths:**
> - `server/Nx.Host/Configuration/ThrottlingOptions.cs`
> - `tests/server/Nx.Host.Tests/`
> - `.agents/skills/wire-and-handlers/SKILL.md`, only if it says something about refusals that this makes wrong

## Context

A member who sends faster than allowed should be told so at once, and the client then waits and goes on. Today some refusals get no answer at all, and the client waits until its own limit of 10 seconds. It shows as issue 970: `CustomerBookHostIntegrationTests.ALongImportAndExport_…` fails now and then. A real shop can meet it: the portal's export of a long customer book stops with an error and starts again from page one, and a long import stalls for 10 seconds at a time.

## Findings

Read in the source; which refusal hit the failed runs was **not observed**.

- Import and export each have `[PacketRateLimit(20, 10)]` per connection (`server/Nx.Handlers/Omnichannel/OmnichannelCustomerBookHandlers.cs`).
- Nalix 14.4.5 drops a refused packet before the handler. Its `RateLimitMiddleware` sends the RATE_LIMITED directive only when `DirectiveGuard.TryAcquire` allows it: once per `DirectiveGuardOptions.DefaultCooldownMs` for a connection, whatever the opcode. The default is 1000 ms, and `0` turns the suppression off (`[ValueRange(0, 60000)]`). `server/`, `socket/` and `tests/` never set it.
- The export is sent without retry on purpose (`socket/Nx.Socket/Omnichannel/CustomerBookClient.cs`), because the server keeps the place. The test and the portal (`wasm/Nx.Web.ViewModels/Screens/RateLimitPause.cs`) wait 500 ms after a refusal, so a second refusal within the second is silent.
- The database is not the cause: measured pages of 2,000 customers take 1 to 5 ms, with and without statistics.
- `ThrottlingOptions.Apply` sets Nalix options, which are process-wide.

## Decided

1. `DefaultCooldownMs = 0`, set explicitly in `ThrottlingOptions.Apply`, with one line of reason. The cost is one small directive for each refused packet; the buckets, the violation count and the hard lockout stay as they are and still end a flood.
2. No client, pause, limit, retry or time limit changes.

## Tasks

1. First write the regression test and see it fail on the present code: on one connection, with the real Host, send enough requests beyond the burst that at least two refusals fall within one second. Every request ends in its reply or in RATE_LIMITED within a short limit; none runs into a timeout. Prefer a request that needs no long set-up, and do not depend on the speed of the machine: send them beside each other and count that at least two were refused.
2. Set the option.
3. Find out what else `DirectiveGuard` suppresses (time-out and permission directives) and say in the PR what changes for them.
4. Check that the option reaches the guard: it reads its options once, in a static constructor. If a host started earlier in the same process can make the order matter, say so and cover it.

## Constraints

- D1, D5. No packet, opcode or wire version changes.
- Do not raise a time limit, add a retry to the export or change the 500 ms pause: none of them touches the cause.
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue, not an ad-hoc change.

## Definition of done

- [ ] The new test fails without the option and passes with it; the PR shows both runs.
- [ ] A connection that floods is still locked out: name the test that proves it, or add one.
- [ ] The PR closes issue 970 and says that its cause was found in the source and is confirmed, or not, by the new test.

## Verification

```bash
dotnet build tests/server/Nx.Host.Tests/Nx.Host.Tests.csproj -c Release
dotnet test tests/server/Nx.Host.Tests/Nx.Host.Tests.csproj -c Release --no-build --filter "Category!=Integration" --verbosity minimal
dotnet build tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --no-build --verbosity minimal
```

If the new test needs PostgreSQL, a local server works through `NX_TEST_POSTGRES_ADMIN_CONNECTION`; otherwise CI runs it.

## Out of scope

- Issue 243 (a hello without an answer), the pace of the portal's export, new limits.
