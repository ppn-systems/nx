# 790 — A pull request runs the tests its change can break

> **Type:** ci
> **Scope:** CI
> **Depends on:** 777 (merged: it changes `ci.yml` and `scripts/test-in-parts.py`)
> **Declared paths:**
> - `scripts/ci-select.py` (new), `scripts/test-in-parts.py`
> - `.github/workflows/ci.yml`, `.github/workflows/packages.yml` (the warning of task 5 only)
> - `Directory.Build.props` (one line, task 4)
> - `tests/**/*.csproj` (declared run-time reads), the nine finders of the repository root under `tests/`, one shared helper
> - `tests/architecture/Nx.Architecture.Tests/**` (CI guards)
> - `docs/deploy/README.md`, `.agents/skills/deploy-and-ci/**`, `.agents/skills/testing/SKILL.md`

Read the `deploy-and-ci`, `testing`, `agent-instructions` and `csharp-conventions` skills first.

Owner request 2026-12-31: "run only the tests that touch the changed part". A full run stays once a day.

## Findings (read at `d49a80e6`)

- `ci.yml` sorts files by hand-kept patterns into "client", "server" or both. A change of one connector runs all server and satellite tests; a change of one Android script beside UI code runs the server's.
- In `Test (light)` the tests take about 35 s and the build with analyzers 200 to 315 s.
- The Windows client job repeats the whole Linux run of the UI tests.
- Choosing classes inside `Nx.UI.Tests`, `Nx.Application.Tests` or `Nx.Host.Tests` was measured and rejected: once dependency injection is followed, 88 to 96 % of the time is still selected, and XAML, resources, SQL and constants are not seen at all.
- A pull request that changes only `deploy.yml`, `deploy-admin.yml` or `docs/deploy/secrets-and-variables.md` runs no test, although tests read these files.
- What tests read outside their references: `Nx.UI.Tests` reads `app/Nx.Android`, `brands/`, `tests/contracts/Nx.Contracts.Tests/c2s-bounds.v1.txt`; `Nx.Application.Tests` reads `deploy/postgres/runtime-role.sql`, `deploy/docker/db-backup.Dockerfile`, `deploy/backup/`; `Nx.Web.Tests` reads `brands/`; `Nx.Architecture.Tests` reads everything. Check this list yourself.

## Tasks

1. **`scripts/ci-select.py`**, standard library only, replaces `both_re`, `client_re`, `server_re` and `neither_re`. It reads references and linked items from every project file. A changed file belongs to the project with the longest folder prefix and to every project that links it. Selected are the test projects among everything that references such a project, and always `Nx.Architecture.Tests`. Everything runs for shared build files, `ci.yml`, `.github/actions/`, the CI scripts, a file nobody owns or declares, a deleted project, an empty diff and any error of the script. The log names what was not selected.
2. **Declared reads.** `<ReadsAtRunTime Include="…" />` in the test project; the script reads it. The nine finders become one helper that throws when a path is neither in the project's references nor declared, so that a new undeclared read fails at once.
3. **Jobs.** The jobs, their shards and the gate stay. A job runs when it has a selected project; `test-in-parts.py` gets the selection. The shell tests of the satellites job run only when what they read changed. `deploy.yml`, `deploy-admin.yml` and `docs/deploy/` select the architecture tests, and the shell tests where they read them.
   The Windows client job runs for a pull request only when it changes something Windows can break: `installer/`, `brands/`, `app/Nx.Desktop/`, `app/Nx.Shell/{Platform,Updates,Faults,Services/Storage,Services/Connection}`, `ui/Nx.UI.Storage`, `ui/Nx.UI.Core/{Platform,Storage,Updates}`, `socket/`, their tests, or "everything". Check this list against the files that ask for Windows. The daily run has all of it.
   The step `Deploy script tests` took 118 s in 4 of the 14 newest runs, against a limit of 2 minutes, and failed #1037 for nothing: give it 5 minutes, and make the script end faster if a fixed wait is the cause.
4. **Analyzers** run in a pull request on the affected projects only, by one condition in `Directory.Build.props` on a variable that only `ci.yml` sets, never for the daily run, a run by hand or "everything". Every production project except the mobile heads is still compiled.
5. **Before a release.** `packages.yml` writes a clear warning into its summary when the newest full run of `ci.yml` (daily or by hand) is red or does not contain the released commit. It never refuses. The README says how to start a full run.
6. **Guards.** The script's graph equals what `dotnet msbuild -getItem` answers for every project; every tracked file has an owner, a declaration, a documentation rule or selects everything; the cases of `CiChangeFlagTests` stay as cases of the real script, and its own graph walk goes; a selected project can neither be skipped nor lose a class; the analyzer condition stands in that one place only.

## Constraints

- `CI gate` stays the one required check and stays red when a job that should have run was skipped.
- No third-party action, no secret, no new permission beyond read.
- `scripts/ci-proof.py` keeps its rule: a push still needs a green pull request with the same tree.
- Short guard tests: the test code of the CI guards does not grow in sum.

## Definition of done

- [ ] For the last 30 merges on master, a table of what the old rules and the new script select; every difference is explained in one line, and none of them lost a test that the change could break
- [ ] Runs of real branches or of `workflow_dispatch` show: a portal-only change, one connector, server only, client only, contracts
- [ ] Minutes before and after for these five
- [ ] Breaking the script (an exception, an unknown folder) selects everything
- [ ] Every command below exits `0`

## Verification

The script on the 30 merges; `tests/architecture/Nx.Architecture.Tests`; each test project whose finder changed; `actionlint` on the workflows if it is at hand.

## Out of scope

- Choosing test classes, splitting test projects, new runners.
