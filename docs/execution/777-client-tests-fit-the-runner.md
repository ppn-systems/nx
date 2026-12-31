# 777 — The client's tests fit the memory of a CI runner

> **Type:** ci
> **Scope:** tests, CI
> **Depends on:** none. 751, 762, 764, 765, 772 and 774 are in flight and add client tests: keep your edits in shared test files small
> **Declared paths:**
> - `scripts/test-in-parts.py`, `scripts/test-seconds.json`, `tests/scripts/**` (tests of the script, where they are)
> - `.github/workflows/ci.yml` (the job `test-ui` only)
> - `tests/app/Nx.UI.Tests/**` (fixtures and disposal; no assertion)
> - `tests/architecture/Nx.Architecture.Tests/**` (guards of the files above)

Read the `testing` and `deploy-and-ci` skills first.

## Findings (read at `d49a80e6`)

- `Test (ui)` was killed in about every third run on 2026-12-31, always two to three minutes after `test-in-parts.py` began, with "The runner has received a shutdown signal" and exit code 143, and no test result: jobs 163884088103, 163889890424, 163890322327, 163890934948, 163893357983, 163894288043; 163882641349 stood still until it was cancelled after 25 minutes. The same commits pass on a second run. Other jobs of the same runs live.
- The job runs `Nx.UI.Tests` as four processes at once on a runner with 4 cores and 16 GB. One process with all tests is known to be killed for memory on a machine with 15 GB.
- So the likely cause is memory. It is not proven: nothing in the log measures it.

## Tasks

1. Measure first. Run the four parts as CI does and record each second the resident memory of every test host and the free memory of the machine. State in the PR the peak of each part and of all together, and which classes run at the peak. If memory is not the cause, open a `blocked` issue with what you found before you change anything.
2. Find what keeps memory: headless windows, view models, pictures, stores and timers of finished tests that stay reachable. Take a heap snapshot of a part near its end (`dotnet-gcdump` or the runtime's own events) and name the first roots. Fix the causes that a shared fixture or a missing dispose explains. A leak in production code is not repaired here: open an issue with the root path.
3. Then bound the job: the total peak stays below 11 GB on a runner of 16 GB. Prefer what costs no time (garbage collection settings of the test host, the heaviest classes dealt to different parts) to fewer parts at once. State the time of the job before and after.
4. Make the next case readable: the job writes the free memory now and then, or prints it when it is killed, so that the log says what happened. A few lines, no new dependency.

## Constraints

- No test is skipped, deleted or loosened, and none runs only locally. Each listed test still has a result in exactly one part.
- The Windows job and the server's jobs do not become slower.
- Finish a measurement in a few minutes; run the parts at the same time as CI does, never two test runs beside each other.

## Definition of done

- [ ] The PR shows memory before and after for each part and for all together
- [ ] The total peak is below 11 GB, and the job takes at most 10 % longer than now
- [ ] `ci.yml`, started by hand three times on the final head, has `Test (ui)` green each time
- [ ] Every command below exits `0`

## Verification

`python3 -I scripts/test-in-parts.py tests/app/Nx.UI.Tests/Nx.UI.Tests.csproj` after a Release build of the project, the tests of the script, and `tests/architecture/Nx.Architecture.Tests`.

## Out of scope

- Which jobs a pull request runs, and moving tests to other projects.
