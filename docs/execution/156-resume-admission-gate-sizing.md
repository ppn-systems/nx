# 156 — Size the session-resume admission gate from the node (connections, Npgsql pool, CPUs), add one optional override, and log denials without PII

> **Coordinator decisions (binding):**
> - Use the author's formula and numbers: clamp(min((pool-3)/6, cpus×8, maxConnections), 2, 64). The default stays at 16.
> - Add one optional `NX_RESUME_MAX_CONCURRENT`.
> - Keep the in-band `OpStatus.RateLimited` reply.
> - Logs and counters carry no PII.
> - Merge origin/master and never rebase. Deploy files are hot: keep both sides on any conflict.


> **Coordinator decisions (binding):** Narrow, no wire change, no architecture cap raised. The gate keeps its shape (slots + 2 s queue wait, `RateLimited` reply); only its **numbers** become derived and observable. No second limiter, no new Nalix replacement. Merge origin/master; never rebase.

> **Type:** fix
> **Scope:** `server/Nx.Handlers` (`ResumeAdmissionGate`, `Logging`, `IdentityHandlers` default) + `server/Nx.Host` (sizing + one optional env key + one call in `Startup.cs`) + deploy wiring for that ONE variable + tests. No contract, wire, migration, handler-attribute or client change.
> **Depends on:** 131 and 136 (merged), 154 (merged: Nalix 14.4.4 per-connection rate limits). Parallel prompts, no shared file intended: 150 (client, `app/**`, `ui/**`), 155 (Messenger attachment re-hosting: Host inbound and connector).
> **Branch:** `fix/156-resume-admission-gate-sizing`
> **Migration:** none.
> **Contracts / wire:** none. `WireProtocol.Version` stays unchanged; `wire-manifest.v1.txt` and `wire-dto-manifest.v1.txt` are not edited.
> **Commit read:** `origin/master` after `git fetch origin master`; every `path:line` below is `git show origin/master:<path>`; re-verify with `git grep -n <pattern> origin/master -- <paths>`.
> **Declared paths:**
> - `server/Nx.Handlers/Session/ResumeAdmissionGate.cs`
> - `server/Nx.Handlers/Internal/Logging.cs`
> - `server/Nx.Handlers/Identity/IdentityHandlers.cs`
> - `server/Nx.Host/Configuration/ResumeAdmissionSizing.cs` (new)
> - `server/Nx.Host/Configuration/HostOptions.cs`
> - `server/Nx.Host/Startup.cs`
> - `tests/server/Nx.Host.Tests/ResumeAdmissionGateTests.cs`
> - `tests/server/Nx.Host.Tests/ResumeAdmissionSizingTests.cs` (new)
> - `tests/server/Nx.Host.Tests/ResumeStormWebSocketIntegrationTests.cs` (only if the gate constructor change forces it)
> - `tests/architecture/Nx.Architecture.Tests/DeploymentConfigParityTests.cs` (only if it enumerates host variables and fails without the new key)
> - `deploy/.env.example`
> - `deploy/docker-compose.yml`
> - `.github/workflows/deploy.yml`
> - `docs/deploy/secrets-and-variables.md`
> - `scripts/gh-bootstrap-environments.sh`

## Context

`AuthenticateSession` (`0x1004`) is the resume path every client takes after a Host restart. Prompt 131 bounded it with `ResumeAdmissionGate` (per node) and 136 made its storm test deterministic; the **sizing** was left as a follow-up. Today it is a pair of constants unrelated to the node: 16 slots and a 2 s queue wait. Prompt 154 moved Nalix packet rate limits to per-connection buckets, so the per-connection `[PacketRateLimit(20, 10)]` no longer protects the database from a 4096-connection reconnect storm; this gate is now the only node-level bound on resume database work. This prompt derives the slot count from `MaxConnections`, the Npgsql pool size and the CPU count, makes it observable without PII, and adds at most one optional override. A denied resume already reaches the client as an explicit reply (see Findings), so no wire change is needed.

## Findings

- Verified: the gate is `internal sealed`, `SemaphoreSlim` of `maxConcurrent`, non-blocking fast path then a timed wait; a miss returns `false`, caller cancellation propagates — `server/Nx.Handlers/Session/ResumeAdmissionGate.cs:28-61`.
- Verified: current numbers are constants: `DefaultMaxConcurrent = 16`, `DefaultQueueWait = 2 s` (documented as "well under the 5 s packet timeout") — `ResumeAdmissionGate.cs:19-22`. The 16 comes from "about 97 usable database connections, one resume is about 5 sequential checkouts", not from any node setting.
- Verified: the gate is a static property initialised to those constants and swappable only by tests — `server/Nx.Handlers/Identity/IdentityHandlers.cs:49`; used once, read once into a local so enter and release cannot split — `:190`, slot held across the service call and `BindAuthenticatedConnectionAsync`, released in `finally` — `:195-222`. `Startup.cs` never sets it (it only maps `new IdentityHandlers(...)` at `server/Nx.Host/Startup.cs:170`).
- Verified: denial signalling is in-band, not a Nalix directive. A busy gate yields the shared outcome `s_authenticateBusy` (`Failure = IdentityAuthFailure.RateLimited`, `IdentityHandlers.cs:46`), and the reply is `AuthenticateSessionReply { Status = OpStatus.RateLimited (6), Failure = RateLimited (8), RotatedSessionToken empty }` via `MapFailureToOpStatus` (`:443`). The service is not called, so the token is not rotated (asserted by `ResumeStormWebSocketIntegrationTests.RejectedResume_DoesNotRotateTheToken_SoTheSameTokenResumesAfterwards`). The client already maps `RateLimited` to a localized message (`ui/Nx.UI.ViewModels/Onboarding/ConnectionErrorLocalizer.cs:51`). Because it is a normal reply, Nalix `WithFailOnDirective` (prompt 150) does not apply to it and is not needed; **keep this status, do not move it to a directive and do not add a `RetryAfter` field** (that would be a wire change).
- Verified: no pool is configured: `PostgresDataSourceFactory.BuildConnectionString` only touches `Max Auto Prepare` / `Auto Prepare Min Usages` — `server/Nx.Infrastructure/Persistence/PostgresDataSourceFactory.cs:34-52`; deploy connection strings carry no pool key (`deploy/docker-compose.yml:171`). So Npgsql's default `Maximum Pool Size` (100) applies; `NpgsqlConnectionStringBuilder.MaxPoolSize` returns that default when unset. The pool is shared with every request handler and the inbound workers (prompt 101 recorded the same).
- Verified: no logging or counter exists for denials: `IdentityHandlers` holds no `ILogger`; `server/Nx.Handlers/Internal/Logging.cs` has EventId blocks 1001-1004 and 1101+; `RealtimeFailureLog` shows the repo's pattern for suppressed, PII-free logs (`server/Nx.Handlers/Realtime/RealtimeFailureLog.cs:53-86`). There is no `Meter`/`ActivitySource` anywhere under `server/` — do NOT introduce one here (no OpenTelemetry dependency).
- Verified: env patterns to follow: `HostOptions.FromEnvironment()` reads `NX_MAX_CONNECTIONS` (`HostOptions.cs:82-86`, default 4096) and delegates throttling to `ThrottlingOptions.Parse` (`ThrottlingOptions.cs:31-40`) whose `ParseInt` names only the variable in errors, never the value (`:42-53`). Each optional host variable is mirrored in `deploy/.env.example` (`:22-32`), `deploy/docker-compose.yml` (`:161-167`), `.github/workflows/deploy.yml` (`:93-98`), `docs/deploy/secrets-and-variables.md` (rows at `:78-85` and `:167-174`, two tables) and `scripts/gh-bootstrap-environments.sh` (`:60-67`), and guarded by `tests/architecture/Nx.Architecture.Tests/DeploymentConfigParityTests.cs`.
- Verified: `Nx.Handlers` exposes internals to `Nx.Host` and `Nx.Host.Tests` (`server/Nx.Handlers/Nx.Handlers.csproj:4-5`), so `Nx.Host` can build an `internal` `ResumeAdmissionGate`.
- Suspected (confirm before relying): `Environment.ProcessorCount` honours container CPU limits in .NET 10 (documented runtime behaviour; the executor does not need to test it, only call it through an injectable `int cpuCount` parameter so tests never depend on the machine). Resume does not run PBKDF2 (token lookup and rotation only), so CPU is a secondary bound, not the primary one.

## Decisions (made by the author; the executor implements, does not re-decide)

1. **Derived formula** in a pure `internal static class ResumeAdmissionSizing` (`server/Nx.Host/Configuration/ResumeAdmissionSizing.cs`):
   `int Compute(int maxConnections, int poolMax, int cpuCount, int? overrideSlots)`:
   - If `overrideSlots` has a value, return it (already validated 1..256 by the parser).
   - `usable = max(poolMax - 3, 1)` (3 = the Postgres superuser reserve the 131 analysis used; keeps today's 97).
   - `byPool = usable / 6` (one resume is ~5 sequential checkouts, never concurrent; 6 leaves a sixth of the pool for resumes and five sixths for chat/inbound traffic; at default pool 100 this gives 16, **the same as today**).
   - `byCpu = max(cpuCount, 1) * 8` (resume is IO-bound; this only stops a 1-2 core node from queueing dozens of continuations: 1 CPU -> 8, 2 -> 16, 4 -> 32).
   - `byConnections = max(maxConnections, 1)` (never more slots than possible callers).
   - Result `Math.Clamp(Math.Min(byPool, Math.Min(byCpu, byConnections)), 2, 64)`. Hard ceiling 64 so a raised pool cannot silently exceed the architecture's DB budget.
   - Resulting table the tests must pin: (4096, 100, 8, null) = 16; (4096, 100, 1, null) = 8; (4096, 100, 2, null) = 16; (4096, 20, 8, null) = 2 (usable 17 / 6 = 2); (4096, 400, 32, null) = 64; (4, 100, 8, null) = 4; (1, 100, 8, null) = 2 (floor); (4096, 100, 8, 5) = 5.
   - Queue wait stays `DefaultQueueWait` = 2 s (below the 5 s `[PacketTimeout]`, so the client always gets the explicit reply first). Do NOT derive or expose it.
2. **Pool size source:** parse `HostOptions.PostgresConnectionString` with `NpgsqlConnectionStringBuilder` and read `MaxPoolSize` (default 100 when absent). Wrap in try/catch of `ArgumentException`/`FormatException` -> fall back to 100 (the data source construction reports the real error). When the connection string is null/blank (tests, no DB) use 100. Never log the connection string.
3. **Env key: add exactly one optional variable `NX_RESUME_MAX_CONCURRENT`** (integer 1..256, empty = derived). Justification (to repeat in the PR body): the Host cannot see a PgBouncer or a lower `max_connections` in front of the pool (`docs/deploy/README.md:97` already documents PgBouncer setups), so an operator needs one escape hatch; a single numeric key mirrors `NX_MAX_CONNECTIONS_PER_IP`. No key for queue wait, reserve or ceiling. Parse in `HostOptions` the same way as `ThrottlingOptions.ParseInt` (errors name the variable only). Store as `int? ResumeMaxConcurrent` on `HostOptions`. If the executor finds the parser cannot be shared without editing `ThrottlingOptions.cs`, duplicate the 8-line `ParseInt` inside `ResumeAdmissionSizing` as `internal static int? ParseOverride(string? raw)` rather than touching `ThrottlingOptions.cs` (not a declared path).
4. **Wiring:** in `Startup.BuildHost`, before `builder.MapHandlers(() => new IdentityHandlers(...))` (`Startup.cs:166-170`), compute the slots and assign `IdentityHandlers.ResumeGate = new ResumeAdmissionGate(slots, ResumeAdmissionGate.DefaultQueueWait, TimeProvider.System, logger)`; then log the sizing once (Decision 5). One block, no other `Startup.cs` edit. Keep the `internal static ResumeGate { get; set; }` property and its comment; its initialiser stays the 16/2 s constants so tests that never call `Startup` keep working.
5. **Logging/metrics without PII (no Meter):**
   - `ResumeAdmissionGate` gains an optional `ILogger? logger = null` constructor parameter and process-lifetime counters (`long _admitted`, `long _denied`, `int _inFlight`, `int _peakInFlight`, updated with `Interlocked`), read through `Admitted`, `Denied`, `PeakInFlight` properties. Denials are logged through a time-gated, suppressing logger (one line per 10 s via the injected `TimeProvider`, carrying the number suppressed since the last line, same shape as `RealtimeFailureLog`'s `SuppressedSinceLast`). The line carries only: slots, available, denied-total, suppressed count. **No connection id, no token, no device id, no member/org id, no IP.**
   - `Logging.cs` gets two source-generated messages in a new EventId block `1201`-`1202`: `1201` Information `ResumeGateSized` (slots, queue wait ms, source = `derived` | `override`, pool max, max connections, cpu count) logged once at startup from `Startup`; `1202` Warning `ResumeGateDenied` as above.
   - `Logging` is `internal static partial` in `Nx.Handlers`; `Startup` is in `Nx.Host` and already has `ILogger logger` (`Startup.cs:42,127`) and internals access, so call the `1201` extension from `Startup` only if it is reachable; otherwise add an `internal static void LogSizing(ILogger, ...)` helper on the gate and call that.
6. **Denial status:** unchanged (`OpStatus.RateLimited` + `IdentityAuthFailure.RateLimited`, empty rotated token). Add no field. State this in the PR body so prompt 150's reviewer does not look for a directive.

## Tasks

1. Create `server/Nx.Host/Configuration/ResumeAdmissionSizing.cs` (2-line header, `namespace Nx.Host.Configuration`, `internal static class`): `internal const string OverrideVariable = "NX_RESUME_MAX_CONCURRENT";`, `internal static int? ParseOverride(string? raw)` (empty/whitespace -> `null`; otherwise integer 1..256 else `InvalidOperationException` naming only the variable), `internal static int ResolvePoolMax(string? connectionString)` (Decision 2), and `internal static int Compute(int maxConnections, int poolMax, int cpuCount, int? overrideSlots)` (Decision 1). All pure; no environment access inside `Compute`.
2. `server/Nx.Host/Configuration/HostOptions.cs`: add `public int? ResumeMaxConcurrent { get; init; }` with an XML summary naming `NX_RESUME_MAX_CONCURRENT`; in `FromEnvironment()` set `ResumeMaxConcurrent = ResumeAdmissionSizing.ParseOverride(ReadOptional(ResumeAdmissionSizing.OverrideVariable))` next to the `Throttling = ...` line (`:129`).
3. `server/Nx.Handlers/Session/ResumeAdmissionGate.cs`: add the optional `ILogger? logger = null` parameter, the counters and the time-gated denial log from Decision 5 (explicit types, `this.`, 2-line header kept). Keep `TryEnterAsync`/`Release` semantics byte-for-byte (fast path, timeout, cancellation). Increment `_denied` on both false returns; maintain `_inFlight`/`_peakInFlight` on successful enter and in `Release`. Update the `DefaultMaxConcurrent` XML summary to say it is the fallback used when the node is not sized (tests, or no `Startup`), not the production value.
4. `server/Nx.Handlers/Internal/Logging.cs`: add EventIds `1201` and `1202` (Decision 5) and extend the header comment's EventId block list.
5. `server/Nx.Handlers/Identity/IdentityHandlers.cs`: only the comment on `ResumeGate` (`:48`) changes — say production assigns it from `Startup` using `ResumeAdmissionSizing`. No logic change in the handler.
6. `server/Nx.Host/Startup.cs`: the single block from Decision 4.
7. Deploy wiring for `NX_RESUME_MAX_CONCURRENT`, copying exactly the surrounding style of `NX_MAX_CONNECTIONS_PER_IP`:
   - `deploy/.env.example`: `NX_RESUME_MAX_CONCURRENT=` (empty) with a one-line comment, near `:22-32`.
   - `deploy/docker-compose.yml`: `NX_RESUME_MAX_CONCURRENT: ${NX_RESUME_MAX_CONCURRENT:-}` in the `host` service environment (near `:161-167`) only, not in satellites.
   - `.github/workflows/deploy.yml`: `NX_RESUME_MAX_CONCURRENT: ${{ vars.NX_RESUME_MAX_CONCURRENT }}` next to `:93-98`.
   - `scripts/gh-bootstrap-environments.sh`: `"variable|NX_RESUME_MAX_CONCURRENT|optional"` next to `:60-67`.
   - `docs/deploy/secrets-and-variables.md`: one row in **each** of the two tables (`:78-85` and `:167-174`): Variable, Optional (default derived), host, Vietnamese description (mirror neighbours): "Số tác vụ AuthenticateSession (khôi phục phiên) chạy đồng thời tối đa trên mỗi node; bỏ trống = tự suy ra từ `NX_MAX_CONNECTIONS`, `Maximum Pool Size` của Npgsql và số CPU; khoảng 1-256 (trần tự suy ra là 64)", example empty. Also one sentence in the PgBouncer paragraph of `docs/deploy/README.md`? NO: that file is not declared; mention the key only in `secrets-and-variables.md`.
8. Tests, all deterministic (no network, no sleep, `FakeTimeProvider` as `ResumeAdmissionGateTests` already uses):
   - `tests/server/Nx.Host.Tests/ResumeAdmissionSizingTests.cs`: `Compute_PinsTheDocumentedTable` (`[Theory]` over the eight rows in Decision 1), `Compute_NeverBelowTwoNorAboveSixtyFour`, `ResolvePoolMax_NoKeyBlankOrInvalid_Returns100`, `ResolvePoolMax_ExplicitMaximumPoolSize_IsUsed` (`"Host=h;Maximum Pool Size=40"` -> 40), `ResolvePoolMax_DoesNotEchoTheConnectionString` (invalid string: no exception, returns 100), `ParseOverride_EmptyIsNull_ValidIsUsed_InvalidThrowsNamingTheVariableOnly` (`"0"`, `"257"`, `"x"`, and assert the message contains `NX_RESUME_MAX_CONCURRENT` and not the offending value), `HostOptions_FromEnvironment_ReadsTheOverride` only if the existing tests already set env vars for `HostOptions` (check `ThrottlingOptionsTests` style; otherwise skip this one).
   - `tests/server/Nx.Host.Tests/ResumeAdmissionGateTests.cs`: add `Counters_TrackAdmittedDeniedAndPeak` (gate of 2: enter, enter, third denied with `queueWait: Zero` -> `Admitted == 2`, `Denied == 1`, `PeakInFlight == 2`; release both; `PeakInFlight` stays 2) and `DenialLog_IsTimeGated_AndCarriesNoIdentifiers` using a capturing `ILogger` fake: five denials at the same fake instant produce exactly one `1202` entry; after advancing the `FakeTimeProvider` by 10 s the next denial produces a second entry whose suppressed count is 4; the formatted message contains none of: a `Guid` pattern, `nxs_`, an IP-like pattern.
   - `ResumeStormWebSocketIntegrationTests`: only adjust the constructor call at `:55` if the new optional parameter breaks it (it should not, because `logger` is optional).
9. If `DeploymentConfigParityTests` fails without a change (it compares `.env.example`, compose, `deploy.yml`, docs and the bootstrap script), extend its expected-key list with `NX_RESUME_MAX_CONCURRENT`, host-only; otherwise leave it untouched.

## Constraints

- Skills: `nalix-core`, `chat-domain`, `identity-and-deployment`, `csharp-aot`, `testing`, `review-gates`, `do-not-do`. Native AOT, warnings as errors: no reflection, no `System.Security.Cryptography` in `server/`, source-generated logging only (`[LoggerMessage]`), explicit types (no `var`), `this.` on instance members (`_field` names as in `ResumeAdmissionGate`), 2-line PPN Systems header on every new file, no `Nx`/`Nalix` type prefixes. `NpgsqlConnectionStringBuilder` is already AOT-safe in this repo (`PostgresDataSourceFactory.cs:36`).
- Never raise architecture caps: the derived default at the shipped pool equals today's 16; the hard ceiling is 64 and the override tops at 256. Do not touch `NX_MAX_CONNECTIONS` (4096), `ConnectionQuotaOptions`, `TokenBucketOptions`, `[PacketRateLimit(20, 10)]`, `[PacketTimeout(5_000)]` or `ConnectionAuthThrottle`.
- Plausible wrong fixes: (a) sizing slots from `MaxConnections` alone (4096 slots would let a restart storm exhaust the 100-connection pool, which is exactly what 131 prevents); (b) adding `Maximum Pool Size` to deploy connection strings or `PostgresDataSourceFactory` here (owned by a `deploy/**` prompt per 131; this prompt only **reads** the pool size); (c) returning a Nalix directive or a new status/field for "retry later" (wire change; the client already handles `RateLimited` and 150's fail-fast applies to directives only); (d) adding `System.Diagnostics.Metrics` (no consumer, new surface); (e) logging connection ids, tokens, device ids or IPs in the denial line.
- Merge hygiene: 150 touches `app/**`/`ui/**`; 155 touches Host inbound/connector code. This prompt edits `Startup.cs` and `HostOptions.cs` in one small place each; if either has moved, merge `origin/master` and re-apply, never rebase. The deploy files are hot (every optional key edits the same five files): add the new line **adjacent to** the `NX_RATE_LIMIT_ENDPOINT_AGGREGATE_MULTIPLIER` / `NX_MAX_CONNECTIONS_PER_IP` entries and expect a trivial textual conflict if another prompt added a key at the same spot; resolve by keeping both lines.
- Stay strictly inside `Declared paths`; any other required edit is a blocker issue, not an ad-hoc change.

## Definition of done

- [ ] `ResumeAdmissionSizing.Compute` returns exactly: (4096,100,8,null)=16, (4096,100,1,null)=8, (4096,100,2,null)=16, (4096,20,8,null)=2, (4096,400,32,null)=64, (4,100,8,null)=4, (1,100,8,null)=2, (4096,100,8,5)=5 (`ResumeAdmissionSizingTests.Compute_PinsTheDocumentedTable`).
- [ ] `ResolvePoolMax("Host=h;Maximum Pool Size=40")` = 40; with no key, blank, null or an unparsable string = 100.
- [ ] `ResumeAdmissionSizing.ParseOverride("0")`, `("257")`, `("x")` throw `InvalidOperationException` whose message contains `NX_RESUME_MAX_CONCURRENT` and not the supplied value; `ParseOverride("")` = `null`.
- [ ] `Startup.BuildHost` assigns `IdentityHandlers.ResumeGate` with the computed slot count and logs EventId `1201` once with source `derived` or `override`; with the shipped defaults the production gate has 16 slots on a node with at least 2 CPUs.
- [ ] A busy gate still produces `AuthenticateSessionReply` with `Status == OpStatus.RateLimited`, `Failure == IdentityAuthFailure.RateLimited`, empty `RotatedSessionToken` (`ResumeStormWebSocketIntegrationTests` unchanged and green); `contracts/**` and both wire manifests have no diff.
- [ ] `ResumeAdmissionGateTests.Counters_TrackAdmittedDeniedAndPeak` and `DenialLog_IsTimeGated_AndCarriesNoIdentifiers` pass: five same-instant denials give one `1202` entry; after +10 s the next entry reports 4 suppressed; no entry contains a GUID, `nxs_` or an IP.
- [ ] `NX_RESUME_MAX_CONCURRENT` appears in `.env.example`, the compose `host` service only, `deploy.yml`, `gh-bootstrap-environments.sh` (as `optional` variable) and both tables of `secrets-and-variables.md`; `DeploymentConfigParityTests` passes.
- [ ] All Verification commands exit `0` with `0 Warning(s), 0 Error(s)`.

## Verification

```pwsh
# Run sequentially — never run dotnet build/test in parallel, and target .csproj directly:
dotnet build server/Nx.Handlers/Nx.Handlers.csproj -c Release
dotnet build server/Nx.Host/Nx.Host.csproj -c Release
dotnet test tests/server/Nx.Host.Tests/Nx.Host.Tests.csproj -c Release -p:EnableSourceLink=false -p:EnableSourceControlManagerQueries=false --verbosity minimal --filter "FullyQualifiedName~ResumeAdmissionSizingTests|FullyQualifiedName~ResumeAdmissionGateTests|FullyQualifiedName~ResumeStormWebSocketIntegrationTests|FullyQualifiedName~ThrottlingOptionsTests|FullyQualifiedName~ConnectionQuotaWebSocketIntegrationTests|FullyQualifiedName~IdentityConnectionRulesWebSocketIntegrationTests|FullyQualifiedName~WireHandlerParityTests"
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
dotnet test tests/contracts/Nx.Contracts.Tests/Nx.Contracts.Tests.csproj -c Release --verbosity minimal
```

## Out of scope

- Any wire, contract or manifest change, a `RetryAfter` field, or moving the denial to a Nalix directive (150 owns client fail-fast).
- `Maximum Pool Size` or `max_connections` in `deploy/**` connection strings, compose `command:` overrides, `PostgresDataSourceFactory` (a separate `deploy/**` prompt owns database headroom, per 131 Owner question 4).
- Deriving or exposing the queue wait, the 3-connection reserve, the 6x divisor or the ceiling as env keys; a second gate for `SignInWithPassword`; `ConnectionAuthThrottle`; per-organization fairness.
- `System.Diagnostics.Metrics`, OpenTelemetry, dashboards or alert rules.
- Nalix 14.4.5 / `WithFailOnDirective` adoption, client reconnect/backoff, `ConnectionQuotaOptions`, `TokenBucketOptions` (154), `NX_MAX_CONNECTIONS` default.
