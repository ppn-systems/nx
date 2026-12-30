# 729 — Faster test fixtures, and parts dealt by measured seconds

> **Type:** perf
> **Scope:** `tests`, `scripts/test-in-parts.py`
> **Depends on:** none. In parallel with 728 (deletes tests): the two share no file, and a class it deletes only leaves an unused row in your table. Also beside 722, 726 and 727: they change `ci.yml`, you do not. You share only the two skills with them; merge `origin/master` before you open the PR.
> **Declared paths:**
> - `scripts/test-in-parts.py`
> - `scripts/test-seconds.json` (new)
> - `tests/server/Nx.Server.TestDoubles/PostgresTestCluster.cs`
> - `tests/server/Nx.Host.Tests/WireHelloWebSocketIntegrationTests.cs`, `tests/server/Nx.Host.Tests/ChatPollWebSocketIntegrationTests.cs`
> - `tests/app/Nx.UI.Tests/Timeline/PictureDecodeThreadHeadlessTests.cs`
> - `tests/architecture/Nx.Architecture.Tests/CiTestPartsTests.cs`
> - `.agents/skills/deploy-and-ci/SKILL.md`, `.agents/skills/testing/SKILL.md`

## Context

The owner wants the tests to run faster without testing less. The time is not in slow tests. It is in one queue for cloned databases, in serial collections that leave cores idle, and in parts of unequal size. The repository `ppn-systems/carbon` solved the last two with `tools/ci/shards.py`: classes dealt by measured seconds. It is public; read it if you can. What you need of it is described here.

## Findings

Seconds the script printed in four CI runs (52724758820, 52727788259, 52729753029, 52734006802):

| Process | Linux | Windows |
|:--|:--|:--|
| `Nx.Application.Tests` | 216, 313, 278, 249 | 24, 36, 42, 29 (no integration tests) |
| `Nx.Host.Tests` | 85, 113, 91, 86 | 63, 84, 95, 104 (no integration tests) |
| `Nx.UI.Tests`, part 1 | 166, 208, 205, 201 | 221, 171, 156, 191 |
| `Nx.UI.Tests`, part 2 | 104, 142, 139, 123 | 151, 126, 112, 132 |
| `Nx.UI.Tests`, part 3 | 101, 132, 131, 124 | 180, 152, 132, 148 |

Runs differ by up to 45 %, so one run before and one after prove nothing.

Verified in the code:

- `PostgresTestCluster.s_cloneGate` is `SemaphoreSlim(1, 1)`: every `CREATE DATABASE` of the process waits for the one before. Prompt 121 gave the reason "the template takes a lock for the copy". PostgreSQL takes a share lock there, and concurrent copies are allowed. What makes a copy fail is a session open on the template, which is why `BuildTemplateAsync` turns pooling off.
- `s_cloneCount`, `s_cloneTotalMs` and `s_cloneMaxMs` are plain fields, safe only because of that gate.
- `ChooseCloneStrategyAsync` times each strategy once, the default one cold and `FILE_COPY` after it.
- `ReportDiagnostics` writes to the console and to `GITHUB_STEP_SUMMARY`. The line is not in the job log: vstest drops what is written at process exit.
- The container has `max_connections=300`. Several classes set `MaxPoolSize = 100` on one data source (`InboxQueryStoreIntegrationTests`, `TagStoreIntegrationTests`, `AgentLoadIntegrationTests` and others).
- 50 files of `Nx.Host.Tests` are in the collection `NxHostWebSocket`, and most start a host for each test. That collection has to be serial inside a process, not between processes. Most are in the namespace `Nx.Host.Tests` itself, so the namespace lists of `PARTS` cannot split them.
- `Startup.BuildHost` writes the trusted-proxies file into Nalix's configuration directory, which all processes of a machine share. Nalix takes the base of its directories from `NALIX_BASE_PATH` on Linux and Windows; it reads `XDG_DATA_HOME` on Linux only.
- `run()` refuses parts together with `--without-integration`, which the Windows job uses.
- CI starts the script with `python3 -I`, which hides modules beside it: it has to stay one file. `CiTestPartsTests` runs it, and changed copies of it, from a temporary folder with invented projects: no table, no source and no assembly is there.
- `SweepLeftoversAsync` drops every `t_*` database of an external server (`NX_TEST_POSTGRES_ADMIN_CONNECTION`), also those of another running process.

Verified on Linux, in a throwaway project with our versions of xunit, its runner and the test SDK or with the built `Nx.Host.Tests` and `Nx.UI.Tests`:

- **The `duration` in a .trx file leaves out `InitializeAsync` and `DisposeAsync`.** A test with 3 s of set-up and tear-down reports 0.1 ms, while its `endTime` minus `startTime` is 3.0 s. Carbon weighs by `duration`; here that would weigh the host tests by almost nothing.
- `dotnet vstest artifacts/bin/<project>/release/<project>.dll --ListFullyQualifiedTests --ListTestsTargetPath:<file>` obeys `--TestCaseFilter:Category!=Integration`. It names methods without arguments, a nested class as `Outer+Inner`, and a theory whose rows cannot be serialized once although it runs several times. So equal totals are a poor check for `Nx.Host.Tests`.
- `(FullyQualifiedName~A.|FullyQualifiedName~B.)&Category!=Integration` works, also with 200 classes (15,000 characters). A filter naming all 485 classes of `Nx.UI.Tests` has about 33,000 characters, and a Windows command line ends at 32,767.
- A file written in `ProcessExit` of the test host arrives, although the console text does not.
- Two processes of `Nx.Host.Tests` at once, each with its own `NALIX_BASE_PATH`, `XDG_DATA_HOME` and `TMPDIR`, pass, and each writes its Nalix files into its own folder.
- The three changes of task 7 pass, and the first and the third fail with the break named there.

Suspected:

- `FILE_COPY` is the faster strategy: 27 ms against 36 ms for each test with four lanes, but on PostgreSQL 16 on another machine. CI decides.
- Four processes of `Nx.UI.Tests` fit in the memory of both runners.

## Tasks

1. **Measure first.** The first push holds only: a .trx file for each process, the seconds of its classes, and the cluster's line in the job log. Its run is the "before", together with the table above. A push cancels the run before it, so let each run you want to read finish. Get more runs of one commit with `gh api -X POST repos/ppn-systems/nx/actions/runs/<id>/rerun` (each attempt keeps its log). If that is refused, count the runs your real pushes give and say how many; never push an empty commit.
   - If 727 is merged first, no PR runs `Nx.Host.Tests` and `Nx.Application.Tests` on Windows any more. Start those runs yourself on your branch: `gh workflow run ci.yml --ref <branch>`; if you may not, ask for them in a `blocked` issue. Do not report the Windows part as done without them: a fault there would show only in the nightly run.
   - The seconds of a class are the sum of `endTime` minus `startTime` of its tests. Print all classes of a project that runs in parts, the ten slowest of the others.
   - Each process gets a file of its own through an environment variable, `ReportDiagnostics` appends its line there, and the script prints it after that process's log. Keep the step summary.
   - The line gains two values: the time clones waited for the gate, and the highest number of sessions seen on the server (client backends in `pg_stat_activity`, of all databases on purpose, read on a maintenance connection that is open anyway).
2. **The table, without an artifact.** An upload would need `ci.yml`, so the job log is the carrier: `test-in-parts.py --weigh <path>...` reads .trx files or downloaded job logs (a line may start with GitHub's time stamp, or with the job and step that `gh run view --log` adds), takes the median over the runs, and writes `scripts/test-seconds.json`: sorted, one line for each class, only projects that run in parts. A `--results <folder>` option keeps the .trx files of a run by hand. Commit a table made from at least three Linux runs. The script finds it beside itself and treats a missing file as an empty table.
3. **Clones at the same time.** A fixed limit, 4 to start with, in place of the gate; statistics with `Interlocked`, the maximum too. Remove the probe and fix one strategy, chosen from at least two CI runs with each; keep that comparison in the PR, not in the code.
4. **Deal by class.** `PARTS` becomes a number of parts for each project: 4 for `Nx.UI.Tests`, 3 for `Nx.Host.Tests`. `--print-filters` goes.
   - The classes come from the built assembly, under the same filter as the run. The heaviest goes first, each to the lightest part, ties by name, so the plan is the same every time.
   - A class that is not in the table weighs by its number of tests and still lands in a part. An entry without a class is ignored. No test and no CI step may demand a fresh table.
   - The script stops before it runs anything when the list fails or is empty, or when a class is in no part or in two. After the run, every listed method must have a result in the .trx files of its own part and in no other. This replaces the comparison of totals.
   - Start the longest processes first, whole projects included. At most as many processes as cores, as now.
   - It works with and without `--without-integration`. A part that would be empty is not started.
   - Judge the balance by the seconds of the processes, not by the sums of the table: parallel classes overlap, those of a serial collection do not. If the parts stay uneven for that reason, deal the classes of the serial collections first; `--weigh` can mark them in the table from the `[Collection]` attribute in the source.
5. **Nothing shared between processes.** Every test process, also of a project that runs whole, gets its own temporary folder (`TMPDIR`, `TMP`, `TEMP`), `NALIX_BASE_PATH` and, on Linux, an existing `XDG_DATA_HOME`. Keep these paths short: named pipes are socket files in the temporary folder on Linux, and a path of more than about 100 characters is refused. A file still in use on Windows must not fail the clean-up. With `NX_TEST_POSTGRES_ADMIN_CONNECTION` set, run one process at a time, because of the sweep.
6. **Eight test threads for `Nx.Application.Tests`**, only when its integration tests run: `-- xUnit.MaxParallelThreads=8` as the last arguments, after task 3. Keep it only if the highest number of sessions stays at or below 200 of 300, three runs in a row are green, and the project becomes faster than with four. Else take 6, or leave it out and give the numbers. Do not raise `max_connections` to make it fit.
7. **Three fixed waits in serial collections.** For each, break the behaviour, watch the changed test fail, restore it, and describe the break in the PR.
   - `WireHelloWebSocketIntegrationTests.SocketSession_ARequestBeingRetriedWhileTheReconnectStalls_NeverReachesTheUnprovedConnection`: `timeoutMs` 3,000 and the wait of 3,050 ms become 1,000 and 1,050. The gap before the retry stays 250 ms. The last wait of 1 s stays: it must outlast the retries of `BuildRequestOptions`. The break has to send the *retry* to the new connection: `SocketSession.SendAsync` repeats the attempt itself after a timeout or a `NetworkException`, 300 ms later, on the current `_session`. Taking `_session` in place of `_negotiated` for the first attempt only breaks the later request and proves nothing about the shorter wait. This test guards key pinning; if it becomes unstable, put the old values back.
   - `ChatPollWebSocketIntegrationTests.AHundredVotesInOneInterval_…`: 5 votes by each of the four voters in place of 25 paced by 120 ms. `VotePoll` allows a burst of 10, so the pause can go. The number stays odd so that all end on the first option. Rename the test. Every assertion stays. The break: `PollCountCoalescer.Mark` pushes on each vote.
   - `PictureDecodeThreadHeadlessTests` sleeps 3 s, because nothing says that the decode has ended. `ThumbnailImage.DecodeAsync` puts a picture with an `ObjectId` into `ThumbnailCache.Shared` immediately before it posts: clear the cache, give the image an id before its `Bytes`, wait with a limit until the cache holds it (width 256, the default), then 300 ms. The break: post to `Dispatcher.UIThread` read after the `await`, not to the one taken before it. If the test does not fail reliably with the break, keep the 3 s. No change to production code.
8. **`CiTestPartsTests`**, with a stand-in for `dotnet` that also lists by filter and writes .trx files. It replaces the three tests about namespaces and totals (`EveryNamespaceOfTheClientTestsIsInExactlyOnePart`, `ThePartsTogetherRunEveryTestOnce`, `APartNarrowedDroppedOrRunTwiceFailsTheStep`) and shows:
   - a class that is not in the table runs, once; an entry of a deleted class changes nothing; the same input gives the same plan;
   - a plan that drops a class, or gives it to two parts, fails before a test runs, and a method without a result fails the step and is named;
   - with `--without-integration` every part carries that filter;
   - two processes share none of the folders of task 5, and with an external server they do not overlap;
   - the thread setting reaches `Nx.Application.Tests` only, and only with integration tests;
   - `--weigh` counts set-up time, and reads a job log as well as a .trx file.
   The other existing cases stay in force; only the arguments they expect may grow. A killed process leaves no .trx file, and that must not hide its log or its name.
9. **Skills.** `deploy-and-ci`: how parts are made and when to make the table again (the longest part takes more than 1.25 times the mean). `testing`: a test class may run beside any other in another process, and a fixed file or port outside the folders the process was given breaks that.

## Constraints

- No test is skipped, quarantined, retried or moved out of its collection, and none loses an assertion. A test that fails only beside others has a wait to repair. If it lies outside the declared paths, open a `blocked` issue and lower the number of parts or threads until then.
- `ci.yml` stays as it is: `CiTestShardTests` pins how it calls the script. The time limit, the killing of children, the whole log of each process and the named failure stay. `TIMEOUT_SECONDS` is not raised.
- A database for every test case stays (prompt 121). Do not share one between tests, and do not leave databases undropped: 1,650 copies of 11 MB fill the disk.
- **The most likely fault** is a plan that looks balanced because set-up time was not counted. The second is host processes that write the same Nalix folder and fail once in ten runs.
- Pass no filter near the length limit on Windows: name the classes of the part, never "all but".
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue, not an ad-hoc change.

## Definition of done

- [ ] The PR has a table with the seconds of each process before and after, on Linux and Windows, at least three runs each after the last change, with links. It gives measured numbers and says so where one did not improve. Estimates to compare with, not targets:

  | | Before | Estimate |
  |:--|:--|:--|
  | `Nx.Application.Tests`, Linux | 216–313 | 170–230 |
  | longest part of `Nx.UI.Tests`, Linux | 166–208 | 130–160 |
  | longest part of `Nx.Host.Tests`, Windows | 63–104 | 35–55 |

- [ ] In those runs the longest part of a project takes at most 1.25 times the mean of its parts on Linux, or the PR says which class prevents it.
- [ ] `Nx.Application.Tests` on Linux is not slower because `Nx.Host.Tests` now takes more cores; otherwise `Nx.Host.Tests` runs in 2 parts, with the numbers of both.
- [ ] The job logs of `Test (server)` and `Test (satellites)` show the cluster's line for each process that used a database: clones, mean and maximum, wait at the gate, highest number of sessions. `PostgresTestClusterTests` passes unchanged.
- [ ] The list of test methods of `Nx.UI.Tests` and `Nx.Host.Tests` is the same before and after, apart from the one renamed test and what `master` changed meanwhile.
- [ ] The cases of task 8 pass, and each fails when its rule is taken out of the script.
- [ ] The three breaks of task 7 are described, each with the failure it caused.
- [ ] `CI gate` is green in three runs in a row of the final code, the ones measured above; a rerun after a failure does not count, and the failure is explained. `Build & Test (windows-latest)` ran and is green in each of the three, by hand if 727 is merged.
- [ ] `git diff --stat origin/master...` shows no change below `.github/`, `server/`, `socket/` or `ui/`.
- [ ] Every Verification command ends with 0 warnings and 0 errors.

## Verification

```bash
dotnet build tests/server/Nx.Application.Tests/Nx.Application.Tests.csproj -c Release
dotnet build tests/server/Nx.Host.Tests/Nx.Host.Tests.csproj -c Release
dotnet build tests/app/Nx.UI.Tests/Nx.UI.Tests.csproj -c Release
python3 -I scripts/test-in-parts.py --without-integration tests/server/Nx.Application.Tests/Nx.Application.Tests.csproj tests/server/Nx.Host.Tests/Nx.Host.Tests.csproj
python3 -I scripts/test-in-parts.py tests/app/Nx.UI.Tests/Nx.UI.Tests.csproj
dotnet build tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --no-build --verbosity minimal
```

If the machine has a PostgreSQL of its own, `NX_TEST_POSTGRES_ADMIN_CONNECTION` runs `PostgresTestClusterTests` and most database tests before you push. Its times say nothing about CI.

## Out of scope

- Deleting tests (728), analyzers (726), which jobs run when (727).
- Two processes for `Nx.Application.Tests`, one host for several tests of a class, one headless application for several dispatches: each saves time by giving up isolation or needs its own measurement. Name them in the PR if your numbers point there.
- The needless `MigrateAsync` calls on databases that are already migrated: 87 files for a few seconds.
- The other real waits: they are short, run beside other classes, or belong to a limit in production code (`DesktopShellHeadlessTests`, the lock tests of `SqlMigrationRunner`).
