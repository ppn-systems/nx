# 136 — Make `ResumeStormWebSocketIntegrationTests` deterministic: event-driven sequential retries instead of wall-clock pacing, and a generous failure-only cap

> **Type:** fix
> **Scope:** `tests/server-host` — one existing test file in `tests/server/Nx.Host.Tests`. Test-only. No production, wire, contract, client, migration, composition-root, deploy or CI change.
> **Depends on:** 131 (merged as PR #180: `ResumeAdmissionGate`, `IdentityHandlers.ResumeGate`, the test being fixed). Parallel prompts: 127 (omnichannel quick-reply wire), 128 (chat wire: `contracts/Nx.Contracts.Chat`, chat handlers, `SocketSession.Chat*`, client chat files, golden manifests), 133 (`satellites/Nx.Sidecar`, migrations, server Omnichannel persistence), 134 (`deploy/`, `docs/deploy`, `deploy.yml`, Messenger connector options), 135 (`ui/Nx.UI.Storage/LocalStore/FileScopeKeyStore.cs` and its test). This prompt shares no file with any of them (see Declared paths).
> **Branch:** `fix/136-resume-storm-test-event-driven-retries`
> **Migration:** none.
> **Contracts / wire:** none. `WireProtocol.Version` stays `1`; no golden file is edited.
> **Commit read:** `origin/master` after `git fetch origin master`. Every `path:line` below is `git show origin/master:<path>`; the working tree is not at master, so re-verify with `git grep -n <pattern> origin/master -- <paths>`.
> **Declared paths:**
> - `tests/server/Nx.Host.Tests/ResumeStormWebSocketIntegrationTests.cs`

## Context

Prompt 131 added a per-node admission gate in front of `AuthenticateSession` and a WebSocket integration test for it. On the Windows CI job (`gh api repos/ppn-systems/nx/actions/jobs/155672513574/logs`, step `dotnet test tests/server/Nx.Host.Tests/Nx.Host.Tests.csproj`) `ResumeStormWebSocketIntegrationTests.ConcurrentResumes_BeyondTheGateSize_AreRejectedFastWithRateLimited_ThenAllEventuallySucceed` failed with `System.TimeoutException : The operation has timed out.` after exactly 10 s, at `ResumeStormWebSocketIntegrationTests.cs:216` (called from `:230`), on a PR that did not touch any of this. It passed on the other 284 tests of that run and on the PR that introduced it. The test's own stated reason for its design is that Nalix `RateLimitMiddleware` drops surplus requests without a reply (comment at `:146-148`), and the test then relies on 60 ms of client-side wall-clock pacing (`:191-195`) to stay under that limiter, plus a fixed 10 s `WaitAsync` as the only deadline (`:38`). This prompt removes the timing assumptions from the test. It changes no production behaviour.

## Findings

- [1] Verified: the failing line is the final join of the whole retry storm. `:216` is `await Task.WhenAll(resumes).WaitAsync(s_hangGuard)`; `:230` is the `finally` that disposes the clients (the stack trace shows both because the exception propagates through the `finally`). The earlier waits `Started` (`:212`) and `firstRejection` (`:213`) both passed, so the gate **did** saturate and at least one `RateLimited` reply **was** received; the failure is entirely in the retry phase after `ReleaseAll` (`:214`).
- [2] Verified: the retry phase is wall-clock paced and not event-driven. All three rejected clients wake together on `ReleaseAll` (`:183`), queue on `retryTurn` (`:184`), and each holds the turn for `Task.Delay(60)` after its reply (`:193`, comment `:191-192`: "the endpoint's token bucket refills 20 tokens/s, so spacing retries by 60 ms keeps the retries inside it"). The test therefore assumes (a) a refill rate of Nalix's limiter that is not in this repo, (b) that `Task.Delay(60)` is at least 50 ms on a loaded Windows runner (timer resolution about 15.6 ms), and (c) that no retry arrives while the limiter's bucket is empty.
- [3] Verified: retries are launched before the gate is actually free, so they are wasted and burn limiter tokens. `ReleaseAll` completes (`:214`) while the two admitted resumes are still inside `IdentitySessionService.AuthenticateSessionAsync` plus `BindAuthenticatedConnectionAsync`; the gate slot is released only afterwards, in the handler's `finally` (`server/Nx.Handlers/Identity/IdentityHandlers.cs:219-222`), and the reply is sent **after** that `finally` (`:233-246`). A retry that reaches the server in that window is answered `RateLimited` again (`gateOfNode.TryEnterAsync` with `queueWait: TimeSpan.Zero`, `ResumeAdmissionGate.cs:39-47`), is counted (`:202-205`) and loops, each extra round costing one more request against the endpoint's bucket and another 60 ms. The number of requests the test sends is therefore not fixed (5 first-wave requests plus an unbounded, timing-dependent number of retries, loop cap 5,000 at `:172`).
- [4] Verified: the 10 s failure cap equals the client's own per-request timeout. `DefaultRequestTimeoutMs = 10_000` (`client/Nx.Socket/Session/SocketSession.cs:30`), used by `AuthenticateSessionAsync` (`client/Nx.Socket/Session/SocketSession.Identity.cs:74-76`), and `s_hangGuard` is also 10 s (`ResumeStormWebSocketIntegrationTests.cs:38`). So a single request that never gets a reply and the whole test taking more than 10 s are indistinguishable and race each other; both surface as `TimeoutException`. The same 10 s cap is used as a state wait (`:212`, `:213`, `:255`, `:265-266`, `:303`, `:310-311`), i.e. as a timing assumption on a slow runner, not only as a hang guard.
- [5] Verified: production has no slot leak and no path without a reply that the gate introduced. The slot is taken only after the Conflict check (`IdentityHandlers.cs:176-182`), released in a `finally` that wraps both the service call and the bind (`:195-222`); the per-connection auth gate is released in its own outer `finally` (`:224-227`); a busy outcome falls through to the normal reply code (`:233-246`) with `MapFailureToOpStatus` -> `OpStatus.RateLimited`. The gate itself cannot leak a permit on timeout or cancellation (`ResumeAdmissionGate.cs:49-61`, unit-tested by 131's `ResumeAdmissionGateTests`). Conclusion: the flake is **not** a production slot leak.
- [6] Verified: a request that Nalix drops silently (the rate limiter, which runs before the handler, see middleware order `server/Nx.Host/Startup.cs:226-231`; the skill documents denials as a `Directive` "throttled by `DirectiveGuard`", `.agents/skills/nalix-core/reference/handlers-and-middleware.md:118`, so a denial is not guaranteed to produce a typed reply) leaves the caller with no reply, but the real client does **not** hang. The request has a 10 s timeout (Finding 4), and `SessionLifecycle` treats any non-cancellation exception during resume as `AttemptKind.Unreachable`: `IsTransportFailure(ex) => ex is not (OperationCanceledException or OutOfMemoryException)` (`client/Nx.Client.Sessions/SessionLifecycle.cs:304`), caught at `:547-550`, which keeps the vault entry and escalates `ReconnectBackoff`. So in production a dropped resume costs one 10 s timeout and then a backed-off retry. This is a latency cost, not a hang or a bug that this prompt needs to fix; it is the same limiter-behaviour question already raised as Owner question 2 of prompt 112 and handled by prompt 130.
- [7] Suspected (not provable from the log, which has no per-request trace): the most likely trigger of the 10 s on Windows is that one retry (Finding 3 makes the retry count timing dependent) was dropped by the limiter or answered after the 10 s client timeout elapsed, so `WhenAll` never completed before the cap. The Nalix limiter source is not in this repo (`PolicyRateLimiter`, per `docs/execution/130-...md:36`, keyed by `connection.NetworkEndpoint` and policy), so its exact refill, burst and whether a denial is replied cannot be confirmed here. **The fix must not depend on the answer**: it removes the retries that race the limiter instead of tuning them (Task 2). If, after the fix, 20 consecutive runs still fail, that proves the limiter drops at 8 requests and the executor stops and files a blocker with the per-attempt trace (Task 3), not a longer delay.
- [8] Verified: what the test must keep proving (131 Definition of done 3): 12 became 5 clients (`:149`, comment `:146-148`), a gate of 2 (`:50`), all resumes end `OpStatus.Ok` with a non-empty rotated token (`:218-222`), `MaxInFlight == 2` (`:223`), at least one `RateLimited` seen (`:224`), and at least one rejected reply carries `Failure == IdentityAuthFailure.RateLimited` with an empty `SessionToken` (`:225`).
- [9] Verified: the rest of the file is already event-driven apart from the 10 s cap: `RejectedResume_DoesNotRotateTheToken_SoTheSameTokenResumesAfterwards` (`:236-280`) and `DuplicateResumeOnABoundConnection_ReturnsConflict_WithoutTakingAGateSlot` (`:282-320`) send each request once and await replies, so they send 4 and 3 `AuthenticateSession` requests and cannot hit the limiter. They only need the cap changed.
- [10] Verified: each test builds its own host and port (`InitializeAsync`, `:42-111`), so the limiter's per-IP bucket (`127.0.0.1`) is fresh for each test and is shared only by that test's own clients. The class is in the serialized `NxHostWebSocket` collection (`:34`).

## Tasks

All edits are in `tests/server/Nx.Host.Tests/ResumeStormWebSocketIntegrationTests.cs`. Keep the 2-line header, explicit types (no `var`), `this.` on instance members where the file already uses it (the file currently uses `_fields`; keep the file's existing style), and the existing helper types.

### 1. Replace the fixed 10 s deadline with a failure-only cap

- Replace `s_hangGuard` (`:38`) with `private static readonly TimeSpan s_failureCap = TimeSpan.FromSeconds(60);` and a one-line comment: "Failure-only cap: never reached when the test passes, so it is not a timing assumption; it must stay above the client's 10 s per-request timeout (`SocketSession.cs:30`) so a lost reply surfaces as that request's own `TimeoutException`, not as this cap." Replace every use (`:212`, `:213`, `:216`, `:255`, `:265`, `:266`, `:303`, `:310`, `:311`) with `s_failureCap`. No other deadline, no `Task.Delay`, no `Thread.Sleep` anywhere in the file after this task (`git grep -n -E "Task.Delay|Thread.Sleep" -- tests/server/Nx.Host.Tests/ResumeStormWebSocketIntegrationTests.cs` must be empty).

### 2. Rewrite the retry phase of `ConcurrentResumes_BeyondTheGateSize_AreRejectedFastWithRateLimited_ThenAllEventuallySucceed` as strictly sequential and event-driven

Keep `const int N = 5`, the 5 connections, the gate size 2, the first wave of 5 concurrent `AuthenticateSessionAsync` calls, and the comment explaining why N is 5 (update it to the new fact: the test now sends exactly `N + (N - 2) = 8` requests to the endpoint). Replace `retryTurn`, the `attempt` loop, `Task.Delay(60)` and the `5_000` cap with this flow:

1. Start the 5 first-wave tasks with `AuthenticateSessionAsync(token, deviceId)` once each (no retry inside them). Keep `GatedIdentityService` unchanged.
2. `await _gated.Started.Task.WaitAsync(s_failureCap)`: two resumes are inside the service, the gate is full.
3. Await the **three rejected first-wave replies** (the three tasks that are not the two blocked ones; they complete while `ReleaseAll` is still not set, because the gate wait is zero). Identify them with `Task.WhenAny` in a loop over the pending tasks, or by awaiting a `TaskCompletionSource` per client that the first-wave continuation sets with its outcome; do not poll and do not delay. Assert each of these 3 outcomes has `Status == OpStatus.RateLimited`, `Failure == IdentityAuthFailure.RateLimited` and an empty `RotatedSessionToken`. This is the event "RateLimited observed" and replaces `firstRejection`.
4. `_ = _gated.ReleaseAll.TrySetResult();` then await the **two admitted** first-wave tasks. Their replies are sent after the gate slot was released (Finding 3), so when both have completed with `OpStatus.Ok` the gate is provably free (`ResumeGate.Available == 2`, assert it through `IdentityHandlers.ResumeGate.Available`).
5. Retry the 3 rejected clients **one at a time**: `for` over them, `await` each `AuthenticateSessionAsync(sameToken, sameDeviceId)` before starting the next. With at most one resume in flight and the gate free, none can be rejected, so no `RateLimited` loop and no pacing exist; the order of events is the synchronization. Assert each retry returns `OpStatus.Ok` with a non-empty rotated token (this proves the rejection did not rotate the token and that every client eventually succeeds).
6. Final assertions, all kept from today's test: all 5 outcomes (2 admitted + 3 retried) `OpStatus.Ok` with non-empty `RotatedSessionToken`; `_gated.MaxInFlight == 2`; `_gated.Calls == 5` (2 from the first wave, 3 from the retries; the rejected first-wave requests never reached the service); at least one rejected reply with `Failure == IdentityAuthFailure.RateLimited` and an empty token (now asserted in step 3 for all three, keep one explicit `Assert.Contains` equivalent so the original assertion text still exists).
7. `finally`: `ReleaseAll.TrySetResult()` and dispose every client, as today.

### 3. Make a lost reply diagnosable instead of a bare `TimeoutException`

Wrap each awaited `AuthenticateSessionAsync` in the test (first wave and retries) so that an exception is rethrown as `InvalidOperationException($"client {index} {phase}: no reply within the client request timeout", ex)` where `phase` is `"first wave"` or `"retry"`. Use one small private static async helper `ResumeAsync(SocketSession client, int index, string phase, string token, Guid deviceId)` for this. No logging of the token or device id in the message. This turns a future silent drop into a failure that names the exact request, which is what Finding 7 needs to be answered if the flake ever returns.

### 4. The two other tests

Only the Task 1 cap replacement; no flow change (Finding 9). Do not rename any test method.

## Constraints

- Skills: `do-not-do`, `testing`, `csharp-aot` (test code still compiles with warnings as errors), `nalix-core`, `review-gates`. Read `do-not-do` and `testing` first.
- Tests are deterministic: `TaskCompletionSource` and awaiting replies only; no `Task.Delay`, `Thread.Sleep`, polling loops or retry-until-it-works loops. The only time value left is the 60 s failure-only cap, which a passing run never waits on.
- Never skip the test (`[Fact(Skip=...)]`, `Skip.If`), never wrap the whole test in a retry, never remove or weaken an assertion in Finding 8 (the new flow adds assertions, it removes none).
- The plausible wrong fixes, and why each is wrong:
  - (a) "Raise the 10 s cap, or `Task.Delay` longer, or pace retries by 100 ms": still a wall-clock assumption about a limiter whose parameters are not in this repo; it hides the lost-reply case instead of removing the cause (Findings 2, 3, 4).
  - (b) "Raise `[PacketRateLimit(20, 10)]` on `AuthenticateSession`, change `Startup.cs`, or set the Nalix limiter to unlimited for the test": production limits are never raised to make a test pass, and the shared composition root is out of scope (also 130 may edit it).
  - (c) "Lower the gate size or `N`, or raise `queueWait` so no resume is rejected": the test must prove saturation and the `RateLimited` reply; with a non-zero wait the rejection is no longer deterministic.
  - (d) "Fix it in `ResumeAdmissionGate` or `IdentityHandlers`": Finding 5 shows no leak or missing reply there; changing production for a test-only race is wrong.
  - (e) "Make the client retry `RateLimited` inside `SocketSession`": the lifecycle layer already owns the backoff (`SessionLifecycle.cs:516-519`, `ReconnectBackoff`); a hidden retry in the transport would double it.
  - (f) "Restore N = 12": the endpoint's per-IP token bucket and the silent drop of surplus requests are the reason 131 dropped to 5 (Finding 8); the new flow sends exactly 8 requests and must stay at or below that.
- Stay strictly inside `Declared paths`; any required edit outside them (for example a harness helper in another file, or a change in `server/`) is a blocker note in the PR body, not an ad-hoc change. Never raise or edit an architecture cap.

## Definition of done

- [ ] `ConcurrentResumes_BeyondTheGateSize_AreRejectedFastWithRateLimited_ThenAllEventuallySucceed` sends exactly 8 `AuthenticateSession` requests: 5 concurrent first-wave requests (3 receive `Status == OpStatus.RateLimited` with `Failure == IdentityAuthFailure.RateLimited` and empty `RotatedSessionToken`, 2 receive `OpStatus.Ok`) and 3 sequential retries with the original tokens, each `OpStatus.Ok` with a non-empty `RotatedSessionToken`; `_gated.MaxInFlight == 2`; `_gated.Calls == 5`; `IdentityHandlers.ResumeGate.Available == 2` after the two admitted replies.
- [ ] `git grep -n -E "Task\.Delay|Thread\.Sleep|retryTurn|s_hangGuard|5_000" -- tests/server/Nx.Host.Tests/ResumeStormWebSocketIntegrationTests.cs` prints nothing; `s_failureCap` is 60 s.
- [ ] A forced lost reply is diagnosable: an exception from `AuthenticateSessionAsync` surfaces as `InvalidOperationException` whose message names the client index and phase (no token or device id).
- [ ] `RejectedResume_DoesNotRotateTheToken_SoTheSameTokenResumesAfterwards` and `DuplicateResumeOnABoundConnection_ReturnsConflict_WithoutTakingAGateSlot` pass with their assertions unchanged.
- [ ] The test class passes **20 consecutive local runs** (shell loop in Verification, every iteration exit `0`, `Passed: 3`), and in **both** CI OS jobs (`ubuntu-latest` and `windows-latest`, `.github/workflows/ci.yml:29`, `:139`) on the PR; report the Windows job result explicitly.
- [ ] `git diff origin/master --stat` shows only the declared path. Zero changes under `server/`, `client/`, `app/`, `ui/`, `contracts/`, `tests/contracts/`, `tests/architecture/`, `.github/`, `deploy/`, `.agents/`, `docs/` (except nothing: this prompt file itself is added by the author branch, not the executor), any `.csproj`, `Directory.Packages.props`; `WireProtocol.Version` is `1`.
- [ ] The PR body states: root cause is test-only (Findings 1-5); Finding 6 (a dropped request costs the real client one 10 s timeout then a backed-off retry, no hang) with its `file:line` evidence; Finding 7 labelled suspected, with the 20-run results and, if any run failed, the per-attempt exception message.
- [ ] All Verification commands exit `0` with `0 Warning(s), 0 Error(s)` on the build step.

## Verification

```pwsh
# Run sequentially, never in parallel, target .csproj directly.
dotnet build tests/server/Nx.Host.Tests/Nx.Host.Tests.csproj -c Release -p:EnableSourceLink=false -p:EnableSourceControlManagerQueries=false
dotnet test tests/server/Nx.Host.Tests/Nx.Host.Tests.csproj -c Release --no-build -p:EnableSourceLink=false -p:EnableSourceControlManagerQueries=false --verbosity minimal --filter "FullyQualifiedName~ResumeStormWebSocketIntegrationTests|FullyQualifiedName~ResumeAdmissionGateTests|FullyQualifiedName~IdentityConnectionRulesWebSocketIntegrationTests|FullyQualifiedName~StandaloneAuthWebSocketIntegrationTests|FullyQualifiedName~IdentityWebSocketIntegrationTests"
# 20 consecutive runs of the fixed class; any non-zero exit is a failure of the prompt.
for ($i = 1; $i -le 20; $i++) {
  dotnet test tests/server/Nx.Host.Tests/Nx.Host.Tests.csproj -c Release --no-build -p:EnableSourceLink=false -p:EnableSourceControlManagerQueries=false --verbosity minimal --filter "FullyQualifiedName~ResumeStormWebSocketIntegrationTests"
  if ($LASTEXITCODE -ne 0) { Write-Error "run $i failed"; break }
}
# bash equivalent:
#   for i in $(seq 1 20); do dotnet test tests/server/Nx.Host.Tests/Nx.Host.Tests.csproj -c Release --no-build -p:EnableSourceLink=false -p:EnableSourceControlManagerQueries=false --verbosity minimal --filter "FullyQualifiedName~ResumeStormWebSocketIntegrationTests" || { echo "run $i failed"; break; }; done
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release -p:EnableSourceLink=false -p:EnableSourceControlManagerQueries=false --verbosity minimal
```

## Out of scope

- Any production change: `ResumeAdmissionGate`, `IdentityHandlers`, `Startup.cs`, `HostOptions`, the `[PacketRateLimit]` values, Nalix limiter or `ConnectionQuotaOptions` configuration, real-client-IP handling (130).
- Making Nalix reply to a rate-limited request, or a client-side shorter timeout for `AuthenticateSession` (a dropped request costing one 10 s timeout is a latency question for prompt 112's Owner question 2, not a hang, Finding 6).
- Editing prompt 131's document (its Definition of done still says 12 clients; the test was already reduced to 5 in the merged PR) or any other test file.
- Restoring N = 12 or adding a new storm-size test.

## Owner questions (defaults apply unless the owner decides otherwise)

1. **Silent drop on rate limit.** If Nalix really drops a rate-limited `AuthenticateSession` with no typed reply, a throttled client waits the full 10 s before backing off. A follow-up could set a shorter per-request timeout for resume or confirm from the Nalix source that denials send a `Directive` the client SDK turns into an exception. **Default: not changed here; the lifecycle already recovers (Finding 6).**
