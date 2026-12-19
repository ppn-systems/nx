# 154 — Bump Nalix to 14.4.4 and switch packet rate limiting to the standard per-connection partition with a per-IP aggregate

> **Coordinator decisions (binding):** Use only the standard Nalix 14.4.4 options. Hard-code `Partition = Connection`. Defaults are capacity 64, refill 32, aggregate multiplier 100 (new env key `NX_RATE_LIMIT_ENDPOINT_AGGREGATE_MULTIPLIER`), and `MaxTrackedEndpoints = clamp(MaxConnections × 256, 100000, 4000000)`. Do not bump to 14.4.5 here. Merge origin/master; never rebase.


> **Type:** chore
> **Scope:** `shared: build/package configuration` (`Directory.Packages.props`) + `server/Nx.Host` (`ThrottlingOptions`, one call in `Startup.cs`, one property in `HostOptions.cs`) + deploy configuration for ONE new optional variable + tests + nalix-core skill/docs. No wire, contract, migration, handler-attribute or client change.
> **Depends on:** none. `origin/master` already carries 141, 142, 145 and 147 (verified in `docs/execution/`). Do NOT depend on Nalix 14.4.5 (SDK fail-fast on Directive, ppn-systems/nalix PR #997): it is not published and is out of scope.
> **Branch:** `chore/154-bump-nalix-14-4-4-and-per-connection-rate-limit-partition`
> **Migration:** none.
> **Contracts / wire:** none. `WireProtocol.Version` stays `1`; `tests/contracts/Nx.Contracts.Tests/wire-manifest.v1.txt` and `wire-dto-manifest.v1.txt` are not edited.
> **Commit read:** `origin/master` after `git fetch origin master`; every Nx `path:line` below is `git show origin/master:<path>`; re-verify with `git grep -n <pattern> origin/master -- <paths>`. Nalix facts are from `/home/user/nalix` tag `v14.4.4` (`git -C /home/user/nalix show v14.4.4:<path>`; the working checkout may be older, so never read the checkout's working tree).
> **Declared paths:**
> - `Directory.Packages.props`
> - `server/Nx.Host/Configuration/ThrottlingOptions.cs`
> - `server/Nx.Host/Configuration/HostOptions.cs`
> - `server/Nx.Host/Startup.cs`
> - `tests/server/Nx.Host.Tests/ThrottlingOptionsTests.cs`
> - `tests/server/Nx.Host.Tests/ConnectionQuotaWebSocketIntegrationTests.cs`
> - `tests/server/Nx.Host.Tests/HostThrottlingIsolationWebSocketIntegrationTests.cs`
> - `deploy/.env.example`
> - `deploy/docker-compose.yml`
> - `.github/workflows/deploy.yml`
> - `scripts/gh-bootstrap-environments.sh`
> - `docs/deploy/secrets-and-variables.md`
> - `.agents/skills/nalix-core/SKILL.md`
> - `.agents/skills/nalix-core/reference/handlers-and-middleware.md`
> - `.agents/skills/nalix-core/reference/hosting-and-transports.md`
> - Compile-break escape hatch only (keep minimal, list each in the PR body): any `*.cs` file under `server/`, `app/`, `satellites/` or `tests/` that fails to compile or whose test fails solely because of a 14.4.3 -> 14.4.4 API/behavior change. Anything bigger is a blocker issue.

## Context

Nx is an internal-team chat for schools and companies; many users share one office NAT address. Prompt 141 sized every per-address Nalix limit huge (600 connections, 1500/200 global bucket) because Nalix keyed rate-limit buckets on the client address only. Nalix 14.4.4 (ppn-systems/nalix PR #996, published on nuget.org) adds the standard fix: `TokenBucketOptions.Partition` (`RateLimitPartition.Endpoint` default, or `Connection`) and `EndpointAggregateMultiplier`. With `Connection`, every `[PacketRateLimit]` policy and the global fallback bucket is keyed per `ConnectionId` (same soft-violation and lockout rules, so one abusive connection only locks out itself), and an optional soft-only per-IP aggregate bucket bounds the whole address. Per the owner rule Nx uses standard Nalix components configured through options, never Nx-owned replacements (`feedback_prefer_nalix_standard`; prompt 145 already removed the Nx limiter). This prompt bumps the packages, enables the partition through the existing `Configure<TokenBucketOptions>`, and re-derives the now per-connection numbers.

## Findings

Verified (Nx):
- All eight Nalix packages are pinned `14.4.3` in `Directory.Packages.props:9-16` (Abstractions, Codec, Environment, Framework, Hosting, Network, Runtime, SDK). Central package management is in use.
- No `packages.lock.json` exists on `origin/master` (`git ls-tree -r origin/master --name-only | grep packages.lock` is empty) and `nuget.config` has only a source-mapping (`Nalix.*` -> nuget.org). So the bump is the eight version strings only; no lock file to regenerate.
- `server/Nx.Host/Configuration/ThrottlingOptions.cs:62-84` `Apply` sets `ConnectionQuotaOptions` (per-IP 600, window 1500, subnet = min(100000, 2x), `MinConnectionIntervalMs = 0`) and `TokenBucketOptions.CapacityTokens/RefillTokensPerSecond` only (comment: `HardLockoutSeconds`/`MaxSoftViolations` also feed every attributed handler's default, so they stay at Nalix defaults 30 / 5). Defaults `1500` / `200` live at `ThrottlingOptions.cs:24-26,31-34`.
- `ThrottlingOptions.Parse(perIp, window, capacity, refill)` is called at `server/Nx.Host/Configuration/HostOptions.cs:129` via `ReadOptional(...)`; `Apply` is called at `server/Nx.Host/Startup.cs:166`; `ConnectionGuardOptions.MaxConnections = options.MaxConnections` at `Startup.cs:163` (`HostOptions.MaxConnections` default `4096`, `HostOptions.cs:29`, env `NX_MAX_CONNECTIONS`, `HostOptions.cs:83`).
- `.agents/skills/nalix-core/reference/hosting-and-transports.md:42` shows an illustrative `Configure<TokenBucketOptions>` snippet using `cfg.RateCapacity`; the real call site is `ThrottlingOptions.Apply`.
- 97 distinct opcodes carry `[PacketRateLimit]` in `server/Nx.Handlers` (`git grep -h -o "PacketOpcode([^)]*)" origin/master -- server/Nx.Handlers | sort -u | wc -l` = 97; `PacketRateLimit` count = 97). Values range from `(5,10)` to `(120,60)`; the most common are `(20,10)` (45 handlers) and `(30,10)`.
- Existing pinning tests: `tests/server/Nx.Host.Tests/ThrottlingOptionsTests.cs:14-24` asserts defaults 600/1500/1500/200 and `:26-34` valid values; `ConnectionQuotaWebSocketIntegrationTests.cs:58-71` `Apply_SetsGlobalBucketThroughStandardTokenBucketOptions` asserts capacity 321, refill 45, `HardLockoutSeconds` 30, `MaxSoftViolations` 5 through `ConfigurationManager.Instance.Get<TokenBucketOptions>()`; `HostThrottlingIsolationWebSocketIntegrationTests.cs` builds hosts and evaluates a `TokenBucketLimiter`.
- Env-key plumbing for the four existing keys (the new key must appear in exactly the same places): `deploy/.env.example:28-34`, `deploy/docker-compose.yml:165-168`, `.github/workflows/deploy.yml:96-99`, `scripts/gh-bootstrap-environments.sh:63-66`, `docs/deploy/secrets-and-variables.md:81-84` and `:169-172` (two tables). `tests/architecture/Nx.Architecture.Tests/DeploymentConfigParityTests.cs:14-80` derives the key list from `deploy/.env.example` and asserts each key is forwarded by deploy.yml, referenced by compose, documented, and in the bootstrap catalog (it does not hard-code these four names, so it passes once all five files agree).
- Skill text to correct: `.agents/skills/nalix-core/SKILL.md:87` (middleware table row 50), `:118` (per-IP default), `:138` (the "per client address only ... Planned fix" bullet), `reference/handlers-and-middleware.md:105`, `reference/hosting-and-transports.md:27,42,111`.

Verified (Nalix `v14.4.4`, `/home/user/nalix`):
- `src/Nalix.Runtime/Options/TokenBucketOptions.cs`: `CapacityTokens` default 64, `RefillTokensPerSecond` default 32.0, `HardLockoutSeconds` 30, `MaxSoftViolations` 5, `TokenScale` 100, `MaxTrackedEndpoints` default 100_000 (`:93`, `[ValueRange(0, int.MaxValue)]`, 0 = unlimited), `Partition` default `RateLimitPartition.Endpoint` (`:125`), `EndpointAggregateMultiplier` default 0 (`:133`, `[ValueRange(0, 1_000_000)]`, 0 = off). `Validate()` rejects an undefined `Partition`, a negative multiplier, and `CapacityTokens * multiplier * TokenScale > long.MaxValue / 2`.
- `src/Nalix.Runtime/Options/RateLimitPartition.cs`: enum `Endpoint = 0`, `Connection = 1`, in namespace `Nalix.Runtime.Options` (already imported by `ThrottlingOptions.cs`).
- `src/Nalix.Runtime/Internal/RateLimiting/PartitionedRateLimit.cs`: under `Connection` each (connection, opcode) pair gets its own key, so ONE bucket (and lockout) per connection per opcode/policy, for both `[PacketRateLimit]` policies and the global fallback (`isGlobal`). The aggregate key is per (endpoint, opcode/policy), only created when the multiplier is > 0, sized `refill x multiplier` (rounded, `rps` clamped to `int.MaxValue`) and `capacity x multiplier` (clamped to 1e9), with `hardLockoutSec: 0` (soft throttle only, never a lockout). The aggregate is evaluated only when the per-connection bucket allowed the packet. Per-connection state is removed on `connection.ConnectionClosed` (`Subjects.OnConnectionClosed`).
- `src/Nalix.Runtime/Throttling/TokenBucketLimiter.cs:497-507,364,424`: per-connection and aggregate states live in the SAME shard maps as endpoint states, so `TokenBucketOptions.MaxTrackedEndpoints` must cover (live connections x distinct limited opcodes each uses) + (distinct IPs x distinct limited opcodes); past the cap new keys are denied (`endpoint-limit-reached-precheck`), meaning packets are rejected. `TokenBucketLimiter.Cleanup.cs:184-212` evicts stale entries beyond the cap.
- `ConnectionQuotaOptions.MaxTrackedEndpoints` (`src/Nalix.Network/Options/ConnectionQuotaOptions.cs:47`, default 50_000) is a DIFFERENT setting: it caps tracked IPs in the connection guard, not rate-limit keys. Do not touch it.
- `git diff v14.4.3 v14.4.4 --stat -- src` shows 66 files, mostly Runtime throttling plus SDK Directive/handshake/stream/time-sync touches and `Nalix.Runtime/Handlers/SessionHandlers.cs`, `SystemControlHandlers.cs`, `MiddlewarePipeline.cs`, `PacketPipeline.cs`. Nx uses the SDK (`app/Nx.Socket`) and the runtime pipeline, so behavior changes there may surface as test failures rather than compile errors.

Suspected (confirm, do not assume):
- Compile breaks: none expected (`PublicAPI.Unshipped.txt` for Runtime only adds the two options and the enum). Confirm with the first Release build.
- SDK/session behavior changes between 14.4.3 and 14.4.4 might alter an `app/Nx.Socket` or host handshake test. Confirm by running the test projects listed in Verification; fix only what is actually red and only minimally.

## Decisions (numbers and justification; the executor must use exactly these)

Under `Connection`, `NX_RATE_LIMIT_CAPACITY` / `NX_RATE_LIMIT_REFILL_PER_SECOND` become the per-CONNECTION, per-opcode global bucket for packets WITHOUT `[PacketRateLimit]` (handshake, keepalive, session and time-sync framework packets). One user connection sends only a handful of these per second, so the per-IP office sizing of 1500/200 is no longer needed or safe.

| Setting | New default | Range (Parse) | Why |
|:--|:--|:--|:--|
| `TokenBucketOptions.Partition` | `RateLimitPartition.Connection` (hard-coded in `Apply`, no env key) | n/a | The whole point; making it env-switchable would invite re-introducing the shared-bucket NAT bug. |
| `NX_RATE_LIMIT_CAPACITY` | `64` | 1 to 1,000,000 (unchanged) | Equals the Nalix default burst; ample for a reconnect handshake burst on one connection; one abusive connection is capped at 64 framework packets burst. |
| `NX_RATE_LIMIT_REFILL_PER_SECOND` | `32` | 1 to 100,000 (unchanged) | Equals the Nalix default sustained rate; keepalive/time-sync are about 1 packet per second per connection, so 32/s is 30x headroom. |
| `NX_RATE_LIMIT_ENDPOINT_AGGREGATE_MULTIPLIER` (NEW, optional variable) | `100` | 0 to 10,000 (0 = off) | Per-IP aggregate per opcode/policy = 100 x one connection's limit. An office NAT of up to ~100 users saturating the same policy at once is still admitted (their per-connection buckets are the binding limit), while a flood from one address is soft-throttled (never locked out) at 100 connections' worth. Nalix allows up to 1,000,000; capping Nx at 10,000 keeps `CapacityTokens x multiplier x TokenScale` far below the overflow check (1,000,000 x 10,000 x 100 = 1e12 < `long.MaxValue/2`). Larger offices raise it; `0` disables the aggregate (not recommended). A key is justified because office size differs per deployment and cannot be derived. |
| `TokenBucketOptions.MaxTrackedEndpoints` | `MaxConnections x 256` clamped to 100,000 .. 4,000,000 (default node: 4096 x 256 = 1,048,576); computed in `Apply`, NO env key | n/a | Worst case per node = live connections x distinct limited opcodes (97 attributed + about 10 framework, so budget 128 per connection) plus per-IP aggregate keys (at most one IP per connection, again 128 each) = 256 per connection. States are created lazily on first use so real usage is far lower; the cap exists to bound memory and, if hit, fails closed (new keys denied). The existing `NX_MAX_CONNECTIONS` (default 4096) is the single scaling knob; `NX_MAX_CONNECTIONS_PER_IP` (600) only bounds how many of those connections one address may hold. The default 100,000 would deny new keys after about 390 connections and must NOT be left in place. |
| `NX_MAX_CONNECTIONS_PER_IP` / `NX_CONNECT_ATTEMPTS_PER_IP_WINDOW` | unchanged (600 / 1500) | unchanged | Connection-guard quotas are unaffected by the partition and still needed for NAT; not in scope. |
| `HardLockoutSeconds`, `MaxSoftViolations`, `StaleEntrySeconds`, `ShardCount`, etc. | unchanged Nalix defaults | n/a | Must not be set here (they feed every attributed handler's default). |

Operator note for the docs: a deployment that explicitly set `NX_RATE_LIMIT_CAPACITY=1500` / `NX_RATE_LIMIT_REFILL_PER_SECOND=200` keeps working (it is merely a looser per-connection bucket); the docs recommend unsetting them.

## Tasks

1. **Bump packages.** In `Directory.Packages.props:9-16` change all eight `Nalix.*` `PackageVersion` entries from `14.4.3` to `14.4.4` (Abstractions, Codec, Environment, Framework, Hosting, Network, Runtime, SDK). Change nothing else in the file. Do not create lock files (none exist; `nuget.config` stays as is). Run `dotnet restore` per project (see Verification) to prove 14.4.4 resolves from nuget.org.
2. **`server/Nx.Host/Configuration/ThrottlingOptions.cs`:**
   a. Add `internal const string RateLimitAggregateMultiplierVariable = "NX_RATE_LIMIT_ENDPOINT_AGGREGATE_MULTIPLIER";` and `public int RateLimitAggregateMultiplier { get; init; } = 100;`.
   b. Change defaults: `RateLimitCapacity = 64`, `RateLimitRefillPerSecond = 32`; update the `Parse` fallbacks (`ParseInt(capacity, ..., 64, 1, 1_000_000)`, `ParseInt(refill, ..., 32, 1, 100_000)`). Change the `Parse` signature to add a FIFTH parameter `string? aggregateMultiplier` (after `refill`) parsed with `ParseInt(aggregateMultiplier, RateLimitAggregateMultiplierVariable, 100, 0, 10_000)`. Update every caller (`HostOptions.cs:129` and the tests below).
   c. Change `Apply(INetworkApplicationBuilder builder)` to `Apply(INetworkApplicationBuilder builder, int maxConnections)`. In the `Configure<TokenBucketOptions>` lambda additionally set, explicitly (Nalix option instances are process-wide, so a host must not inherit a previous host's values): `o.Partition = RateLimitPartition.Connection;`, `o.EndpointAggregateMultiplier = aggregate;`, `o.MaxTrackedEndpoints = TrackedEndpointBudget(maxConnections);`. Add `internal static int TrackedEndpointBudget(int maxConnections) => (int)Math.Clamp((long)maxConnections * 256L, 100_000L, 4_000_000L);` with a 2-line comment citing "128 opcode keys per connection + 128 per-IP aggregate keys".
   d. Update the class summary and the `Apply` comment: per-connection partition with a per-IP soft aggregate. Keep the existing "only these fields" comment about `HardLockoutSeconds`/`MaxSoftViolations`.
   e. Follow the existing style: PPN Systems header, explicit types (no `var`), `this.` on instance members, no `Nx`/`Nalix` type prefixes, no `System.Security.Cryptography`.
3. **`server/Nx.Host/Configuration/HostOptions.cs:129`:** pass `ReadOptional(ThrottlingOptions.RateLimitAggregateMultiplierVariable)` as the fifth argument; update the `<summary>` on `:71` to mention `NX_RATE_LIMIT_ENDPOINT_AGGREGATE_MULTIPLIER`. **`server/Nx.Host/Startup.cs:166`:** `builder = options.Throttling.Apply(builder, options.MaxConnections);`. Nothing else in `Startup.cs` changes.
4. **Deploy plumbing for the ONE new variable** (optional, empty means default, exactly like the existing four): add `NX_RATE_LIMIT_ENDPOINT_AGGREGATE_MULTIPLIER=` after `NX_RATE_LIMIT_REFILL_PER_SECOND=` in `deploy/.env.example` (with a comment line matching its neighbors); `NX_RATE_LIMIT_ENDPOINT_AGGREGATE_MULTIPLIER: ${NX_RATE_LIMIT_ENDPOINT_AGGREGATE_MULTIPLIER:-}` after `deploy/docker-compose.yml:168`; `NX_RATE_LIMIT_ENDPOINT_AGGREGATE_MULTIPLIER: ${{ vars.NX_RATE_LIMIT_ENDPOINT_AGGREGATE_MULTIPLIER }}` after `.github/workflows/deploy.yml:99`; `"variable|NX_RATE_LIMIT_ENDPOINT_AGGREGATE_MULTIPLIER|optional"` after `scripts/gh-bootstrap-environments.sh:66`; a row in BOTH tables of `docs/deploy/secrets-and-variables.md` (after `:84` and after `:172`), Vietnamese like the neighbors: optional, default `100`, range 0-10000, "0 tắt". In the same doc, update the `NX_RATE_LIMIT_CAPACITY` (`:83`, `:171`) and `NX_RATE_LIMIT_REFILL_PER_SECOND` (`:84`, `:172`) rows: scope is now per kết nối (per connection, per opcode), defaults `64` / `32`, and say the old `1500`/`200` values are unnecessary and may be unset. Append a short sentence that `MaxTrackedEndpoints` is derived from `NX_MAX_CONNECTIONS` (x 256, 100000 to 4000000) and has no key.
5. **Skill/docs (nalix-core):** in `.agents/skills/nalix-core/SKILL.md` rewrite row 50 (`:87`) to "per-connection token buckets (`TokenBucketOptions.Partition = Connection`) from `[PacketRateLimit]` plus a per-connection global bucket for packets without the attribute (`NX_RATE_LIMIT_CAPACITY` 64 / `NX_RATE_LIMIT_REFILL_PER_SECOND` 32), and a soft-only per-IP aggregate bucket sized `NX_RATE_LIMIT_ENDPOINT_AGGREGATE_MULTIPLIER` (100) x each limit"; replace the `:138` bullet (delete the "Planned fix" text; state that the connection quota `NX_MAX_CONNECTIONS_PER_IP` is still per address, rate limits are per connection, and `MaxTrackedEndpoints` must cover connections x limited opcodes or new keys are denied); keep `:118` correct. Mirror the same facts in `reference/handlers-and-middleware.md:105` and `reference/hosting-and-transports.md` (`:42` snippet must show `o.Partition = RateLimitPartition.Connection; o.EndpointAggregateMultiplier = ...; o.MaxTrackedEndpoints = ...`; add rows to its option table near `:111`). Also add one "Do not" bullet: do not switch `Partition` back to `Endpoint` and do not raise per-connection capacity to office-sized numbers (that was the pre-14.4.4 NAT workaround).
6. **Tests** (xUnit, `testing` skill; all in `tests/server/Nx.Host.Tests`):
   a. `ThrottlingOptionsTests`: update `Parse_NullEmptyAndWhitespace_UseOfficeSizedDefaults` to rename to `Parse_NullEmptyAndWhitespace_UsePerConnectionDefaults` and assert 600, 1500, 64, 32, aggregate 100; update `Parse_ValidValues_AreUsed` (add `"250"` as the aggregate and assert 250); fix every other `Parse(...)` call for the new fifth argument; add `Parse_InvalidAggregateMultiplier_ThrowsNamingTheVariableOnly` with `[InlineData("-1")] ["abc"] ["10001"]`; add `Parse_AggregateMultiplierZero_IsAccepted` (0 allowed); add `TrackedEndpointBudget_ScalesWithMaxConnectionsAndClamps` asserting `TrackedEndpointBudget(4096) == 1_048_576`, `TrackedEndpointBudget(1) == 100_000`, `TrackedEndpointBudget(100_000) == 4_000_000`.
   b. `ConnectionQuotaWebSocketIntegrationTests`: in `Apply_SetsGlobalBucketThroughStandardTokenBucketOptions` fix the `Parse` call for the fifth argument (pass `null`) and add asserts `RateLimitPartition.Connection == bucket.Partition`, `100 == bucket.EndpointAggregateMultiplier`, and `100_000 == bucket.MaxTrackedEndpoints` (the test host in `RunAsync` uses `MaxConnections = 64`, so the clamp floor applies). Add a NEW `[Fact]` `Apply_SetsConnectionPartitionAndAggregateThroughStandardTokenBucketOptions` (the named "partition is Connection after configuration" test): build with `ThrottlingOptions.Parse(null, null, "321", "45", "7")` and assert `Partition == RateLimitPartition.Connection`, `EndpointAggregateMultiplier == 7`, capacity 321, refill 45, `HardLockoutSeconds == 30`, `MaxSoftViolations == 5`. `Nalix.Runtime.Options` is already imported.
   c. `HostThrottlingIsolationWebSocketIntegrationTests`: fix any `Apply`/`Parse` call for the new signatures only; do not change its assertions unless they depend on the old 1500/200 numbers (if so, set the numbers explicitly in the test).
   d. Run `tests/architecture/Nx.Architecture.Tests` `DeploymentConfigParityTests` to prove the new key is wired in all five places; do not edit that test unless it hard-codes a key list (it does not on `origin/master`).
7. **Compile/behavior breaks from 14.4.3 -> 14.4.4:** if and only if the Release build or an existing test fails after step 1, fix the smallest possible thing (prefer adapting the one call site or test expectation; never add an Nx-owned wrapper, never suppress a warning, never skip a test). Record each such edit and the Nalix change that caused it (cite `git -C /home/user/nalix diff v14.4.3 v14.4.4 -- <file>`) in the PR body. If the fix needs a file outside the escape hatch or a design change, stop and open a `blocked` issue.

## Constraints

- Owner rule: standard Nalix options only; no Nx limiter, middleware or wrapper (`nalix-core`, `do-not-do`, `feedback_prefer_nalix_standard`). The plausible wrong fix is keeping the 1500/200 per-address numbers and merely adding `Partition = Connection`: per-connection buckets of 1500 burst give each of 600 connections an unbounded-in-practice allowance and defeat the limit; the new defaults are per connection and the aggregate carries the per-IP bound.
- Never raise an architecture cap, never skip or weaken a test, never edit the `Partition` back to `Endpoint` to make a test pass.
- Set `HardLockoutSeconds`/`MaxSoftViolations` NOWHERE (`ThrottlingOptions.cs` comment explains why).
- No new env key other than `NX_RATE_LIMIT_ENDPOINT_AGGREGATE_MULTIPLIER`; `Partition` and `MaxTrackedEndpoints` are not operator-configurable.
- AOT, warnings as errors (`csharp-aot`): 2-line PPN Systems Apache-2.0 header on any new file (none expected), explicit types, `this.` on instance members, no reflection serializers, no `System.Security.Cryptography` in `server/`.
- No wire/contract change; `WireProtocol.Version` stays `1` (`review-gates`).
- Do not touch Nalix 14.4.5 features (SDK Directive fail-fast): out of scope, not published.
- Stay strictly inside `Declared paths`; any other required edit is a blocker issue.
- Conflict risks: `Directory.Packages.props` is a shared build file (any other prompt bumping a package conflicts: rebase and keep both sets of edits); `deploy/.env.example`, `deploy/docker-compose.yml`, `.github/workflows/deploy.yml`, `scripts/gh-bootstrap-environments.sh` and `docs/deploy/secrets-and-variables.md` are hot files edited by deploy prompts (append-only rows after the `NX_RATE_LIMIT_REFILL_PER_SECOND` line; resolve by keeping both); `server/Nx.Host/Startup.cs` is a composition root (one line changed); `.agents/skills/nalix-core/**` is shared with other skill edits.

## Definition of done

- [ ] `git grep -n "14.4.3" -- Directory.Packages.props` returns nothing and all eight `Nalix.*` entries read `14.4.4`; `dotnet restore` of every project in Verification resolves `Nalix.Runtime 14.4.4` from nuget.org.
- [ ] `ThrottlingOptions.Parse(null, null, null, null, null)` returns `MaxConnectionsPerIp == 600`, `ConnectAttemptsPerWindow == 1500`, `RateLimitCapacity == 64`, `RateLimitRefillPerSecond == 32`, `RateLimitAggregateMultiplier == 100` (`ThrottlingOptionsTests.Parse_NullEmptyAndWhitespace_UsePerConnectionDefaults`).
- [ ] After `ThrottlingOptions.Apply`, `ConfigurationManager.Instance.Get<TokenBucketOptions>()` has `Partition == RateLimitPartition.Connection`, `EndpointAggregateMultiplier` equal to the parsed value (7 in the new test, 100 by default), `CapacityTokens`/`RefillTokensPerSecond` equal to the parsed values, `HardLockoutSeconds == 30`, `MaxSoftViolations == 5` (`ConnectionQuotaWebSocketIntegrationTests.Apply_SetsConnectionPartitionAndAggregateThroughStandardTokenBucketOptions`).
- [ ] `ThrottlingOptions.TrackedEndpointBudget(4096) == 1_048_576`, `(1) == 100_000`, `(100_000) == 4_000_000` (`ThrottlingOptionsTests.TrackedEndpointBudget_ScalesWithMaxConnectionsAndClamps`).
- [ ] `NX_RATE_LIMIT_ENDPOINT_AGGREGATE_MULTIPLIER` of `-1`, `abc`, `10001` makes `Parse` throw `InvalidOperationException` whose message contains the variable name and NOT the value; `0` is accepted.
- [ ] `DeploymentConfigParityTests` passes with the new key present in `deploy/.env.example`, `deploy/docker-compose.yml`, `.github/workflows/deploy.yml`, `scripts/gh-bootstrap-environments.sh` and `docs/deploy/secrets-and-variables.md` (both tables).
- [ ] `.agents/skills/nalix-core/SKILL.md` no longer contains "Planned fix" or "per client address only" for rate limits; `git grep -n "RateLimitPartition.Connection" -- .agents/skills/nalix-core` lists SKILL.md and `reference/hosting-and-transports.md`.
- [ ] `WireProtocol.Version` is still `1` and `wire-manifest.v1.txt` / `wire-dto-manifest.v1.txt` are unchanged (`git diff --stat` shows neither).
- [ ] All Verification commands exit `0` with `0 Warning(s), 0 Error(s)` and no test is skipped.

## Verification

Run sequentially from the repo root (never `Nx.sln`, never in parallel):

```pwsh
git fetch origin master
dotnet restore server/Nx.Host/Nx.Host.csproj
dotnet build server/Nx.Host/Nx.Host.csproj -c Release -warnaserror
dotnet build app/Nx.Socket/Nx.Socket.csproj -c Release -warnaserror
dotnet build satellites/Nx.Sidecar/Nx.Sidecar.csproj -c Release -warnaserror
dotnet build satellites/Nx.Connector.Zalo/Nx.Connector.Zalo.csproj -c Release -warnaserror
dotnet build satellites/Nx.Connector.Messenger/Nx.Connector.Messenger.csproj -c Release -warnaserror
dotnet test tests/server/Nx.Host.Tests/Nx.Host.Tests.csproj -c Release
dotnet test tests/server/Nx.Application.Tests/Nx.Application.Tests.csproj -c Release
dotnet test tests/app/Nx.Socket.Tests/Nx.Socket.Tests.csproj -c Release
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release
dotnet test tests/contracts/Nx.Contracts.Tests/Nx.Contracts.Tests.csproj -c Release
dotnet publish server/Nx.Host/Nx.Host.csproj -c Release -r linux-x64 -p:PublishAot=true
git grep -n "14.4.3" -- Directory.Packages.props
git grep -n "Planned fix" -- .agents/skills/nalix-core
git diff --stat origin/master -- tests/contracts
```

The last three must print nothing (`git diff --stat` for `tests/contracts` empty). If a listed `.csproj` path differs, locate it with `git ls-tree -r origin/master --name-only | grep <Name>.csproj` and use the real path; do not substitute `Nx.sln`.
