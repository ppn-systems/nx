# Prompt 682 — CI answers sooner

**Type**: ci
**Scope**: `.github/workflows/ci.yml`, the scripts it calls, and the guard tests that read it
**Depends on**: nothing
**Declared paths**: `.github/workflows/ci.yml`, `.github/actions/**`, `tests/deploy/**`, `deploy/remote-deploy.test.sh`, a new script under `scripts/` or `tests/deploy/` for running tests in parts, `tests/architecture/Nx.Architecture.Tests/**` (guards that read the workflow), `.agents/skills/{deploy-and-ci,testing}/SKILL.md`, and any test file that proves to depend on the speed of the machine

The owner asked for tests split over more streams so that CI finishes sooner.

## Findings (measured 2026-12-29 on 304 jobs of the last 40 runs)

- A full run is about 21 jobs, 75 to 95 machine minutes and 17 to 46 minutes on the clock. No job runs longer than 10 minutes. The rest is waiting: the median job waits 3 to 10 minutes for a runner, the worst 19.
- Never more than about 20 jobs of the repository ran at once. That is taken to be the account's limit; it was observed, not read from a setting. **So a new job makes every run slower whenever two pull requests are open. Split inside a job, and have fewer jobs.**
- Machine minutes: Linux tests 34 %, Windows 23 %, satellite smoke 16 %, AOT publish 11 %, Android 10 %, Host smoke 5 %.
- Each of the four satellite smoke jobs builds the same Host image again (159 to 199 s each) before its own work. `tests/deploy/satellite-smoke.sh` already takes several services and `NX_SMOKE_SATELLITE_IMAGE` with `{}`.
- The five `aot-publish` jobs (82 to 174 s) publish the projects that the smoke jobs publish in their Dockerfiles, for the same runtime and with the same warnings as errors.
- Every push to master gets its own concurrency group, so five merges in an hour run five full sets although only the newest state matters. No deploy workflow waits for them.
- `mobile-heads` (android) compiles the head that `android-emulator` publishes in the same run when both are due.
- Inside the test jobs the projects run one after another. `Test (ui)`: build 135 s, tests 206 s, one process; the headless tests share one UI thread, so more xUnit threads do not help and more processes do. In three processes at once on four cores all 5868 tests passed in 144 s, against 466 s of test time added up. `Test (app)`: tests 187 s. `Windows`: twelve projects in turn, 146 s; client tests 225 s.
- `deploy/remote-deploy.test.sh` takes 113 s in CI before the build of its job starts; most of it is waiting, and its cases are separate functions.
- With the machine busier, a test that waits a number of turns instead of a time fails. One did on Windows (`ConversationHistoryViewModelTests`, run 52437281130); the repair is the first commit of this branch.

## Decided

1. **One satellite smoke job.** It builds the Host image once and the satellite images, then runs the script for all satellites. Build images at the same time only as far as the runner's 4 cores and disk gain from it: measure. The Host smoke test joins it if the joined job stays under 10 minutes, otherwise it stays apart. `--list` and the matrix go if nothing uses them any more.
2. **No separate AOT publish where an image build proves the same.** First prove it: a trimming or AOT warning put into `Nx.Host` and into one satellite must fail the image build. Then each of the five projects is published once per run. A change that today runs `aot-publish` and no smoke test must still publish: make the flags agree. `tests/deploy/aot-guard.test.sh` keeps running.
3. **Master runs do not pile up.** One group for pushes to master, `cancel-in-progress: false`: one runs, the newest waits, those between are dropped by GitHub. Pull requests stay as they are.
4. **Android is compiled once.** When `android_apk` is true the emulator job covers the head; the compile-only leg runs only when it is false. The gate still fails on a job skipped for any other reason. The iOS leg on manual dispatch stays.
5. **Tests run in parts, at the same time, inside their job.** Projects of one job run together, at most as many as the runner has cores. `Nx.UI.Tests` runs in several processes, on Linux and on Windows. The parts are made from one list so that every test is in exactly one part, and **the job fails when the sum of the tests run by the parts is not the number of tests the project has**: a new namespace must never fall between two parts. The log of each part is printed whole, one after another, and a failing part is named. Watch the memory: one process of the whole UI project has been killed before.
6. `remote-deploy.test.sh` runs its cases at the same time, each in its own folder, or runs beside the build. The same cases run and a failing one is named.
7. No test is skipped, filtered out, retried or given a longer limit to hide a race. A test that fails because the machine is busy is repaired at its cause.
8. Building once and handing the output to the test jobs is out of scope, as are larger or own runners.

## Definition of done

- The guards in `CiTestShardTests` and its neighbours hold for the new form: every project in one Linux job and one Windows job, every failing process fails its step, the gate fails for each job that fails, is cancelled or is skipped though due. Each changed guard is shown to fail when the workflow is broken in the way it names.
- A test covers the "no test falls between two parts" rule and fails when a part's filter is narrowed.
- The PR shows a table: jobs per run, machine minutes and the longest job, before (above) and after, from its own CI run. Goal: at most 12 jobs for a change under `server/`, and no job over 8 minutes. Report the numbers as they are if the goal is missed.
- The PR's own run executed the same number of tests per project as the last run on master; give both numbers.
- The two skills say how to add a project or a satellite now.

## Verification

- `tests/architecture/Nx.Architecture.Tests`, whole.
- The script for the parts run here on `Nx.UI.Tests`, with the counts.
- `actionlint` on the workflow if it can be had; the PR's CI, green twice on two different heads, because a race shows only sometimes.
