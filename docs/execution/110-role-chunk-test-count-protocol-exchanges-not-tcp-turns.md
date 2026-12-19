# 110 — Make the role-summary chunk round-trip test immune to TCP-level noise: count PostgreSQL protocol exchanges, warm both shapes, assert one physical connection, and print a trace on failure

> **Type:** fix (tests only; no production defect is proven, see Findings)
> **Scope:** `tests/server/Nx.Application.Tests`: the Postgres turn-counting relay gains an additive protocol-framed counter; `UpdateMemberRoleSummaries_MoreThanChunkSize_UsesTwoStatements` switches to it. Closes ppn-systems/nx#147.
> **Depends on:** none (prompt 90 / PR #130 is already on `origin/master`).
> **Branch:** `fix/110-role-chunk-test-count-protocol-exchanges`
> **Migration:** none. **Contracts / wire:** none (`WireProtocol.Version` unchanged). **New packages:** none.
> **Declared paths:**
> - `tests/server/Nx.Application.Tests/PgTurnCountingRelay.cs` (existing file, additive edit only: new members plus a few lines in `AcceptLoopAsync`, `PumpAsync`, `Reset`; the existing `Turns` logic is not changed)
> - `tests/server/Nx.Application.Tests/PgFrameCounter.cs` (new)
> - `tests/server/Nx.Application.Tests/PgFrameCounterTests.cs` (new, no Docker)
> - `tests/server/Nx.Application.Tests/RoleChangeRefreshRoundTripIntegrationTests.cs` (edit only the body of `UpdateMemberRoleSummaries_MoreThanChunkSize_UsesTwoStatements`)
> - `docs/execution/110-role-chunk-test-count-protocol-exchanges-not-tcp-turns.md`
>
> Not declared, do not edit: everything under `tests/server/Nx.Server.TestDoubles/**` (prompts 105, 106, 107 edit it in parallel; this prompt needs nothing there), every other `*IntegrationTests.cs` that reads `PgTurnCountingRelay.Turns` (see Out of scope), `server/**`, `tests/architecture/**`, `contracts/**`, migrations.

## Context

CI (Ubuntu, Docker integration tests) failed twice on PR #140 (a tests-only PR) in `RoleChangeRefreshRoundTripIntegrationTests.UpdateMemberRoleSummaries_MoreThanChunkSize_UsesTwoStatements` with `expected 4, actual 5`; the same test passed on Ubuntu in PR #130 and in PRs #126 and #141 after they merged master, so it is intermittent. The test measures "client-to-server turns" through `PgTurnCountingRelay`, a byte relay that cannot see PostgreSQL messages. This prompt replaces the measurement with a protocol-framed count that does not depend on how bytes are split across socket writes or reads, removes statement-preparation state as a variable, proves no second physical connection was opened, and makes any remaining failure print a trace that names the extra exchange. The test must still fail if chunk batching is removed or one statement per member is issued (`AGENTS.md`: `testing` skill, deterministic, no sleeps, no skips).

## Findings

- Verified: the failing assertion is `Assert.Equal(oneChunk * 2, twoChunks)`, with `oneChunk` read after a warm-up call and `twoChunks` read after one call with 501 updates — `tests/server/Nx.Application.Tests/RoleChangeRefreshRoundTripIntegrationTests.cs:179-201` (read at `origin/master` f9fe159).
- Verified: production code per chunk is exactly one `OrganizationDbSession.OpenDeferredAsync` (connection + `BeginTransactionAsync`), one `NpgsqlBatch` of two commands (tenant pin + `UpdateMemberRoleSummariesAndBumpEpoch`), one `CommitAsync`, then dispose; `ChunkSize = 500`, so 501 updates are exactly two chunks — `server/Nx.Infrastructure/Persistence/Identity/PostgresMemberRoleBatchStore.cs:15,82-125`, `server/Nx.Infrastructure/Persistence/OrganizationDbSession.cs:108-130,132-148,196-211`. Expected cost: `N(chunk)` identical messages per chunk, so `twoChunks == 2 * oneChunk` by construction. Observed `oneChunk = 2`, `twoChunks = 5` (the CI numbers): the second chunk contributed 3 instead of 2, or one extra burst appeared anywhere in the window.
- Verified: `PgTurnCountingRelay` counts a turn whenever a client-to-server read follows server output (or follows `Reset()`); it does not parse PostgreSQL frames and has one global direction flag shared by all connections — `tests/server/Nx.Application.Tests/PgTurnCountingRelay.cs:20-40,88-135`. It lives in `tests/server/Nx.Application.Tests/`, not in `tests/server/Nx.Server.TestDoubles/`.
- Verified: the relayed data source uses `MaxPoolSize = 1, MinPoolSize = 1`, built by `PostgresDataSourceFactory.Create(connectionString)` with default options `MaxAutoPrepare = 64`, `AutoPrepareMinUsages = 5` — `RoleChangeRefreshRoundTripIntegrationTests.cs:43-52`, `server/Nx.Infrastructure/Persistence/PostgresDataSourceFactory.cs:17-47`, `server/Nx.Infrastructure/Persistence/PostgresDataSourceOptions.cs:14-15`. Each test method has its own harness, relay and data source (`InitializeAsync`), and xUnit runs the methods of one class serially, so another test bumping `_relay.Turns` is not possible; every other class owns its own relay.
- Verified: this test is the only turn-counting test whose request burst exceeds Npgsql's default 8192-byte write buffer and the relay's 16 KiB read buffer: the first chunk binds three arrays of 500 elements (about 10 KB of `uuid[]`, 3 KB of `smallint[]`, 4 KB of `int[]`), which Npgsql must flush in several socket writes. Every other measured burst carries at most 100 ids (`InboxVisibleConversationsIntegrationTests.cs:150-158`) or 25 members (`RoleChangeRefreshRoundTripIntegrationTests.cs:84-103`). Arithmetic is verified; that this size is the cause is **suspected** (see candidate C2).
- Verified (evidence against auto-prepare as the cause): `DeferredSessionAdoptionIntegrationTests.MeasureTurnsAsync` runs one warm-up plus five measured repeats of the same statements and asserts all five counts are equal (`DeferredSessionAdoptionIntegrationTests.cs:331-345`), so the fifth-use auto-prepare threshold is crossed inside a measured window there and CI stays green. Auto-prepare adding a turn is therefore unlikely, but not excluded for the array-parameter batch used here.
- Verified: no commit after 0d9c77d touched `OrganizationDbSession.cs`, `PostgresMemberRoleBatchStore.cs`, `PgTurnCountingRelay.cs`, or this test, and `Npgsql` is pinned at 10.0.3 (`Directory.Packages.props`). Issue #147's hypothesis of a production statement-count regression from #139/#97 has no support in the code path; "4 statements" in the issue are protocol turns, not statements.
- Suspected, with the exact check that confirms or refutes each (Task 2 runs these checks):
  - C1: a second physical connection (reconnect, startup/auth/parameter exchange) opened inside the window. Check: `ConnectionsAccepted` grew during the window, or the trace begins a connection with a tagless startup frame.
  - C2: one logical request split by Npgsql into several socket writes, with server bytes interleaved so the relay's direction flag flips mid-request. Check: the failing trace shows two consecutive exchange boundaries with no protocol `Sync`/`Query` between the extra burst's bytes, i.e. `Turns` is one more than `Exchanges` in the failing window.
  - C3: auto-prepare (`Parse` of a named statement) causing an additional round trip when a statement reaches its fifth use. Check: failing trace contains a `P` (Parse) followed by its own `S` (Sync) before the `B`/`E`/`S` of the same batch; also warm-up removes it.
  - C4: an extra internal command from connection reset on pool return (`DISCARD ALL` or reset batch) sent as its own burst. Check: failing trace contains a `Q` that is not `BEGIN`, `COMMIT` or the tenant pin.
  - C5: trailing bytes of the previous call arriving after `Reset()`. Check: failing trace starts with an exchange that is not `BEGIN`.

## Tasks

Commit in the order below (three commits), each green on its own.

1. **Protocol frame counter and relay hooks (additive, committed first).**
   - New `tests/server/Nx.Application.Tests/PgFrameCounter.cs`: `internal sealed class PgFrameCounter` that consumes the client-to-server byte stream of ONE connection in arbitrary slices and counts PostgreSQL frontend messages. Rules: the first message on a connection is the tagless startup frame (`int32` length that includes itself, then payload; `SslMode=Disable` is set, so no `SSLRequest`); every later message is `byte tag` + `int32` length (length excludes the tag) + payload. State must survive a header or payload split at any byte (keep the partial header bytes and a remaining-payload counter). Public surface: `void Feed(ReadOnlySpan<byte> bytes)`; `int Exchanges` (number of `S` Sync plus `Q` Query messages seen, read with `Volatile.Read`); and a bounded trace appended per message as a char tag (cap 256 entries, newest kept, startup recorded as `'^'`). One exchange = one request the server must answer.
   - Edit `PgTurnCountingRelay.cs`, additive only: add `internal int Exchanges`, `internal int ConnectionsAccepted`, `internal string Trace` (the aggregated per-message tags since `Reset()`, plus `Turns` at the time of reading), a per-connection `PgFrameCounter` created in `AcceptLoopAsync` and handed to the client-to-server `PumpAsync` call, `counter.Feed(buffer.AsSpan(0, read))` right after the `read == 0` check on the client-to-server direction only, `Interlocked.Increment` of `ConnectionsAccepted` per accepted connection, and clearing `Exchanges` and the trace in `Reset()`. `ConnectionsAccepted` is cumulative and is NOT cleared by `Reset()`. Do not change the `Turns` algorithm or any signature that other tests call (`Start`, `Port`, `Turns`, `Reset`, `DisposeAsync`).
   - New `PgFrameCounterTests.cs` (xUnit, no Docker, no `[Trait("Category","Integration")]`): (a) startup frame followed by `Q`, then `P B D E S` yields `Exchanges == 2`; (b) the identical byte stream fed one byte at a time, in two halves split inside a header, and in 7 uneven slices yields the same `Exchanges`; (c) a `B` message with a 20,000-byte payload fed in slices of 1,500 bytes counts exactly one `S`; (d) `X` (Terminate) is not counted. Build the byte streams with a local helper, not with Npgsql.
2. **Reproduce and record (no code change committed in this step).** On Linux with Docker, with the Task 1 commit checked out:
   - Temporarily (do not commit) change the chunk test to read `_relay.Exchanges` and `_relay.Trace` next to `Turns` and print `oneChunk`, `twoChunks`, both `Exchanges` values, `ConnectionsAccepted` before/after, and both traces via `ITestOutputHelper` or `Assert.True(false, message)`.
   - Run `dotnet test tests/server/Nx.Application.Tests/Nx.Application.Tests.csproj -c Release --filter "FullyQualifiedName~RoleChangeRefreshRoundTripIntegrationTests.UpdateMemberRoleSummaries_MoreThanChunkSize_UsesTwoStatements" -p:EnableSourceLink=false -p:EnableSourceControlManagerQueries=false` 50 times (loop in the shell, sequential), then 25 more times under `taskset -c 0` to approximate the two-vCPU CI runner.
   - Put the table below, filled in with the observed counts and any failing trace, into the PR description. If the test never fails in 75 runs, say so; Task 3 is still required (the hardening is justified by the verified 17 KB-burst asymmetry and by CI evidence), but the PR description must state that the cause was not reproduced locally.
   - Decision table (every row ends in the same fix; the table only decides what the PR description may claim):

     | Observation in the failing window | Cause | Action |
     |:--|:--|:--|
     | `ConnectionsAccepted` grew | C1 | Task 3 as written; the connection assertion now reports it. Open a separate issue if the reconnect originates in production code (`PostgresDataSourceFactory`, pool settings). |
     | `Turns == Exchanges + 1` and trace shows no extra `Q`/`S` | C2 (relay artifact) | Task 3 as written (exchange counting removes it). |
     | trace has `P` plus its own `S` before the batch's `B E S` | C3 | Task 3 as written (warm-up passes the fifth-use threshold for both shapes). |
     | trace has a `Q` that is not `BEGIN`, `COMMIT` or the tenant pin | C4 | Task 3 as written; additionally open a follow-up issue naming the reset query, do NOT disable pool reset. |
     | trace starts with a non-`BEGIN` exchange | C5 | Task 3 as written; the warm-up that ends with a completed call plus the fixed `Reset()` ordering is the fix. |
     | `Exchanges` itself differs between `oneChunk * 2` and `twoChunks` | real extra statement in production | STOP: do not change the assertion. Open a blocker issue with the trace; the test is correct. |
3. **Fix the test.** In `RoleChangeRefreshRoundTripIntegrationTests.UpdateMemberRoleSummaries_MoreThanChunkSize_UsesTwoStatements` only:
   - Keep the seeding, the `real` update, and the 500 extra updates exactly as they are.
   - Build `many` once before measuring. Warm both shapes `PostgresDataSourceOptions.Default.AutoPrepareMinUsages + 1` times each (`[real]` and `many`) so every statement of both shapes is past the auto-prepare threshold and already prepared before any measurement.
   - Take `int connectionsBefore = _relay.ConnectionsAccepted;` after the warm-up. Measure `oneChunk` with `[real]` and `twoChunks` with `many`, each preceded by `_relay.Reset()` and each read as `_relay.Exchanges`, capturing `_relay.Trace` immediately after each call.
   - Assert, in this order, with a message that embeds `oneChunk`, `twoChunks`, `Turns` for each window, `ConnectionsAccepted` before/after and both traces: `Assert.True(oneChunk > 0, message)`; `Assert.True(_relay.ConnectionsAccepted == connectionsBefore, message)`; `Assert.True(twoChunks == oneChunk * 2, message)`; then the existing `_ = Assert.Single(result);`. Do not hard-code an exchange number, do not use a range, do not add retries or sleeps, and do not keep an assertion on raw `Turns`.
4. **Sabotage proof (not committed).** Temporarily edit `PostgresMemberRoleBatchStore.ChunkSize` to `1`, run the test: it fails on the `twoChunks == oneChunk * 2` assertion (501 chunks). Revert. Temporarily set it to `100000` (no chunking): the test fails the same assertion (`twoChunks == oneChunk`). Revert. Paste both failure lines into the PR description. `git diff origin/master -- server/` must be empty at the end.
5. **Flake proof.** After Task 3, run the single test 50 consecutive times plus 25 times under `taskset -c 0`; all 75 must pass. Then run the whole class once and `Nx.Application.Tests` integration category once (Verification).

## Constraints

- `testing`: deterministic, no `Thread.Sleep`, no fixed `Task.Delay`, no `Skip`, no retry-until-green, no quarantine trait. `do-not-do`: never loosen to a range (`<=`, tolerance, `InRange`) that a per-member-statement implementation would satisfy; the equality `twoChunks == oneChunk * 2` stays and is protected by the sabotage proof.
- Plausible wrong fixes: (a) change the expected count to 5 or add 1: hides a real extra exchange if one exists and is wrong whenever the extra burst does not occur; (b) `Skip` or loop-until-pass: forbidden; (c) raise `ChunkSize` or touch `server/`: no production defect is proven; (d) edit the shared `Turns` algorithm: other tests (`DeferredSessionAdoption`, `OmnichannelDeferredSessionAdoption`, `InboxVisibleConversations`, `RoleChangeRefresh` upsert/delete) depend on its current behaviour and are not in this PR's scope.
- Relay changes must be additive and keep existing member names and semantics, because prompts 105, 106, 107 and any test already reading `PgTurnCountingRelay` run in parallel.
- Test code style (`csharp-aot`, `AGENTS.md`): 2-line PPN Systems Apache-2.0 header, explicit types (no `var`), `this.` on instance members, no `Nx`/`Nalix` type prefixes, warnings as errors, no `System.Security.Cryptography` anywhere in `server/`.
- No log, assertion message or PR text may contain message text, names, phones or tokens (only counts and one-letter protocol tags).
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue, not an ad-hoc change.

## Definition of done

- [ ] `PgFrameCounterTests` pass: byte-at-a-time, split-in-header and 7-slice feeds all yield the same `Exchanges` as the single-slice feed for the startup + `Q` + `P B D E S` stream (`Exchanges == 2`); a 20,000-byte `B` payload fed in 1,500-byte slices counts exactly one `S`; `X` adds 0.
- [ ] `UpdateMemberRoleSummaries_MoreThanChunkSize_UsesTwoStatements` passes 50 consecutive local runs on Linux with Docker, and 25 further runs under `taskset -c 0`; the PR description lists the commands and the pass counts.
- [ ] Sabotage proof recorded in the PR description: with `ChunkSize = 1` the test fails on `twoChunks == oneChunk * 2`; with `ChunkSize = 100000` it fails on the same assertion; both reverted and `git diff origin/master -- server/` is empty.
- [ ] The filled-in decision table and observed counts from Task 2 are in the PR description, including whether the failure was reproduced locally.
- [ ] `git diff --stat origin/master` lists only the five Declared paths; `PgTurnCountingRelay.cs` shows no removed or modified existing lines except the additive hooks in `AcceptLoopAsync`, `PumpAsync` and `Reset`.
- [ ] The existing relay-based tests still pass unchanged: `RoleChangeRefreshRoundTripIntegrationTests` (all four), `DeferredSessionAdoptionIntegrationTests`, `OmnichannelDeferredSessionAdoptionIntegrationTests`, `InboxVisibleConversationsIntegrationTests`.
- [ ] All `Verification` commands exit `0` with `0 Warning(s), 0 Error(s)`.
- [ ] The PR description contains `Closes #147` and, if a comment is posted on #147, it ends with `_Generated by [Claude Code](https://claude.ai/code)_`.

## Verification

```pwsh
# Run sequentially — never run dotnet build/test in parallel, and target .csproj directly:
dotnet build tests/server/Nx.Application.Tests/Nx.Application.Tests.csproj -c Release -p:EnableSourceLink=false -p:EnableSourceControlManagerQueries=false
dotnet test tests/server/Nx.Application.Tests/Nx.Application.Tests.csproj -c Release --no-build --filter "FullyQualifiedName~PgFrameCounterTests" --verbosity minimal -p:EnableSourceLink=false -p:EnableSourceControlManagerQueries=false
dotnet test tests/server/Nx.Application.Tests/Nx.Application.Tests.csproj -c Release --no-build --filter "FullyQualifiedName~RoleChangeRefreshRoundTripIntegrationTests" --verbosity minimal -p:EnableSourceLink=false -p:EnableSourceControlManagerQueries=false
dotnet test tests/server/Nx.Application.Tests/Nx.Application.Tests.csproj -c Release --no-build --filter "Category=Integration" --verbosity minimal -p:EnableSourceLink=false -p:EnableSourceControlManagerQueries=false
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal -p:EnableSourceLink=false -p:EnableSourceControlManagerQueries=false
```

```bash
# 50 plain runs, then 25 single-CPU runs (Linux with Docker); every run must pass:
for i in $(seq 1 50); do dotnet test tests/server/Nx.Application.Tests/Nx.Application.Tests.csproj -c Release --no-build --filter "FullyQualifiedName~UpdateMemberRoleSummaries_MoreThanChunkSize_UsesTwoStatements" --verbosity quiet || break; done
for i in $(seq 1 25); do taskset -c 0 dotnet test tests/server/Nx.Application.Tests/Nx.Application.Tests.csproj -c Release --no-build --filter "FullyQualifiedName~UpdateMemberRoleSummaries_MoreThanChunkSize_UsesTwoStatements" --verbosity quiet || break; done
```

## Out of scope

- Production code (`server/**`): no defect is proven; the decision table's last row is the only path to a production change and it is a blocker issue, not part of this PR.
- Migrating the other turn-count assertions to `Exchanges`. They share the relay's byte-level counting but have bursts under 8 KB and have been green; they are listed here so a follow-up can decide: `DeferredSessionAdoptionIntegrationTests.cs:152-157,170-175,187-192,208-213,225-230,245-250,331-345`; `OmnichannelDeferredSessionAdoptionIntegrationTests.cs:535-540,542-556`; `InboxVisibleConversationsIntegrationTests.cs:150-171` (median of five, the only one already tolerant of a single outlier); `RoleChangeRefreshRoundTripIntegrationTests.cs:84-103,127-147` (single measurement each, no repeat). Prompts 105, 106, 107 add more exact turn assertions; they should reuse `Exchanges` once this PR merges.
- Changing `PostgresDataSourceFactory` defaults, pool settings, or disabling auto-prepare/reset in tests.
- Windows CI (it does not run the Docker integration tests).

## Owner questions

1. Should a follow-up convert the remaining relay tests to `Exchanges` (they would then agree with this one), or keep `Turns` where it has been stable?
2. If Task 2 finds C4 (a non-`BEGIN` reset query on its own burst), should production pool reset be tuned, or is that cost accepted?
