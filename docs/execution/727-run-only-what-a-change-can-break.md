# 727 — CI runs what a change can break, and everything once a day

> **Type:** ci
> **Scope:** `.github/workflows/ci.yml`, CI guard tests
> **Depends on:** 723, 726, 728, 729 (parts dealt by class), 730 and 731, all merged. Never at the same time as 720: it edits the `satellites` steps of `ci.yml`, the same skill and `docs/deploy/`. In parallel: 740 (the Windows scripts `scripts/*.ps1`) and 733 (portal: `wasm/`, `tests/wasm/`, `BrandCatalogStructureTests.cs`), neither of which touches your files. Merge `origin/master` before you open the PR.
> **Declared paths:**
> - `.github/workflows/ci.yml`, `.github/labels.yml`
> - `scripts/ci-*.py` (new)
> - `tests/architecture/Nx.Architecture.Tests/`: `CiChangeFlagTests.cs`, `CiTestShardTests.cs`, `AndroidReleaseBuildTests.cs` (only where it reads `ci.yml`), `CiPushProofTests.cs` and `CiDailyReportTests.cs` (new)
> - `.agents/skills/deploy-and-ci/SKILL.md`
> - `AGENTS.md` (only the sentence on what a documentation PR runs)
> - `docs/deploy/README.md` (section "Khi nào build")

## Context

Waiting for a runner is most of the time of a CI run, so the gain is in fewer jobs. Today every code change runs every test on Linux and Windows, and the push after the merge runs it all again on the same files. After this prompt a PR runs what it can break, a push does not repeat what the PR proved, and a daily run covers the rest. No test is weakened, skipped or quarantined: each still runs, at a stated time.

## Findings

Verified at `f1bf9364` and on the branch of 729, which is now merged as `921649f9`: there the UI tests run in 4 parts, the Host tests in 2 on Linux and whole on Windows.

**Today**

- One flag, `code`, starts the four Linux shards (one matrix job, `test`) and both Windows jobs. The gate sees one result for a matrix and cannot tell a skipped shard.
- The detect script runs everything for every event but `pull_request`. For a PR it compares `HEAD^1` with the merge commit.
- The three finished pushes to `master` since 726 (`dcc169c2`, `e2e53cb3`, `f1bf9364`): 12 jobs each, 3289 to 4230 runner-seconds, 18 to 27 minutes until the run ended. `Build & Test (windows-latest)` took 275 to 299 s of it, and 212 to 280 s in the runs of 729.
- One push was red on a tree its PR had proven: run 52741321694 (`ebde0f2c`), a race that `CustomerListViewModelTests` hit in `Client tests (windows-latest)`; 730 repaired it. A push that repeats nothing finds no such race; the PRs and the daily run have to.
- The push of `dcc169c2` was red too, in the step `Install, update and uninstall` of `Windows installer`; the next push passed it without a repair (prompt 740 repairs it and one more such check). Such a red run is no base, so the next push runs everything.
- The analyzers run once per run, in the shard `light`, which builds `tests/Nx.Tests.slnx`; the other test jobs only compile. `light` runs on `code`, so every code PR is still analyzed whole.
- **No deploy or release workflow relies on the push run.** `images.yml`, `packages.yml`, `deploy.yml` and `deploy-admin.yml` start by hand or from a published release, and none reads a CI result; `release-drafter.yml` only writes notes. What does rely on it: changes that `ignore` names run nothing on their PR, although `NamingTests` reads every text file, `DeployHardeningTests` reads `deploy.yml`, and the shell tests of the `satellites` shard read `deploy.yml` (`deploy/remote-deploy.test.sh`) and `deploy-admin.yml` (`tests/deploy/admin-*.test.sh`). The push is the first run that tests them. Keep that.
- Only a push writes the image caches `host-smoke` and `satellite-smoke-*`. `setup-dotnet` saves the NuGet cache under a key made from `Directory.Packages.props` and `nuget.config`; a cache saved by a PR is not readable elsewhere.

**Project references of the test projects**

| Job | Reaches |
|:--|:--|
| UI and socket tests | `contracts/`, `server/Nx.Domain`, `socket/`, `ui/`, `app/Nx.Shell`, `app/Nx.Desktop`, `installer/Nx.Install` |
| shards `server`, `satellites` | `contracts/`, `server/`, `satellites/`, `socket/Nx.Socket`, both `TestDoubles` projects |
| `Nx.Web.Tests` (`light`) | `contracts/`, `server/Nx.Domain`, `socket/Nx.Socket`, `wasm/` |

Used without a project reference:

- Client: `brands/`; `docs/assets/facebook.png`, `zalo.png`, `logo.png` and `logo.ico`, embedded by `Nx.UI.Components.csproj` (the logos through `$(BrandDesktopLogo…)` of `brands/Brand.props`) although `ignore` drops `docs/`; `StalledServer.cs` of `Nx.Socket.Tests`; `c2s-bounds.v1.txt` of `Nx.Contracts.Tests`; the sources of `app/Nx.Android`.
- Server: `deploy/postgres/runtime-role.sql`, `deploy/docker/db-backup.Dockerfile`, `deploy/backup/`. The `satellites` shard also runs the shell tests of `deploy/`, `tests/deploy/` and `scripts/release.sh`; `tests/deploy/admin-storage.test.sh` runs steps of `deploy-admin.yml` on `wasm/Nx.Web/deploy/` and `wasm/Nx.Web/wwwroot/`, and reads the top files of `wwwroot/` and its legal pages.

With the rules of Decided 1, the last 60 commits of `master` split into 37 for both flags, 10 client only, 6 server only, 6 neither, 1 documentation.

**What a PR proves**

- For 15 of the 20 commits up to `ebde0f2c` the PR's head contained the commit's parent, its tree was the tree on `master`, and its CI was green. The others (#947, #941, #939, #932, #928) were merged with the head behind. Of the seven commits after it, the four newest (#959, #960, #963, #964) were too. So "master is always merged in first" is the rule but not always the fact, and the script has to check it.
- `ppn-systems/carbon` has its gate upload an artifact `verified-tree-<tree>`. Do not copy that: an artifact's name and content come from the run itself, so an edited `ci.yml`, or a fork, can upload a name for any tree. GitHub's own record of the PR and its run says the same without an artifact.
- The CI of a PR that changes only documentation is green without a single test. Such a PR proves nothing.
- `pull_requests` of a workflow run is empty once the PR is merged (seen in the 20), so a run names its PR only through `head_sha`, `head_branch` and `head_repository`.

Suspected: how soon GitHub links a new commit to its PR (retry for at most a minute; then run everything), and that `pull-requests: read` is enough for the events of a PR.

## Decided

1. **Two flags, `client` and `server`, beside `code`.** First match wins; `ignore` stays as it is, except that a file of `docs/` linked by a `.csproj`, also through a property of `brands/Brand.props`, counts as code and `client`.

   | Path | Flags |
   |:--|:--|
   | `*.csproj`, `*.props`, `*.targets`, `*.sln`, `*.slnx`, `.editorconfig`, anywhere | both |
   | `app/`, `ui/`, `installer/`, `brands/`, `socket/Nx.Socket.Sessions/`, `tests/app/`, `tests/socket/` | `client` |
   | `server/` without `Nx.Domain`, `satellites/`, `deploy/`, `tests/server/`, `tests/satellites/`, `tests/deploy/`; `wasm/Nx.Web/deploy/`, and of `wasm/Nx.Web/wwwroot/` the files directly in it and every `index.html` | `server` |
   | the rest of `wasm/`, `tests/wasm/`, `tests/architecture/` | neither |
   | **anything else**, so also `contracts/`, `server/Nx.Domain/`, `socket/Nx.Socket/`, `scripts/`, `.github/` | both |

2. **Jobs.** `light` runs on `code`; `server` and `satellites` on `server`; `ui` and `Client tests (windows-latest)` on `client`. A job has one flag, so the matrix is split; the names `Test (…)` stay and no runner is added. The other flags (`mobile`, `android_apk`, `smoke`, `satellite_smoke`, `installer`) keep their rules.
3. **Windows.** `Nx.Contracts.Tests` moves to the client's job. `Build & Test (windows-latest)` gets the flag `windows_all`: true for `schedule` and `workflow_dispatch`, false for every PR and push, also when a script "runs everything".
4. **Daily run:** `schedule`, `41 19 * * *` UTC (02:41 in Vietnam), every flag, no iOS.
5. **A push to `master`** looks for its base: the head of the newest finished, not cancelled run of `ci.yml` on `master` with event `push`, `schedule` or `workflow_dispatch`. That run must be green and its head a first-parent ancestor of the pushed commit. Every commit after the base must be **proven** or **documentation** (only `ignore` files). Documentation is asked first, because the PR of such a commit is green too. Then:
   - the pushed commit is documentation: `light` runs, and with a change since the base to `deploy.yml` or `deploy-admin.yml` also `server`; nothing else does;
   - the pushed commit is proven: all test, mobile, emulator and installer flags are false, except `server` when a documentation commit since the base changed one of those two files;
   - either way `smoke` and `satellite_smoke` follow the paths changed since the base, so that the caches are written, also for a push GitHub dropped from the queue.
6. **Proven**, from GitHub's API and git only:
   - exactly one merged PR has this commit as `merge_commit_sha`; its base is `master`, its head repository is this one, and its base was never changed (no `base_ref_changed` or `automatic_base_change_succeeded` among its events: such a PR may have been classified against another branch);
   - the PR's head contains the commit's first parent, and its tree is the commit's tree;
   - the newest `pull_request` run of `.github/workflows/ci.yml` for exactly that head SHA, from this repository, is `success`, and its `head_branch` is the PR's;
   - no other PR from that branch (`pulls?state=all&head=…`) has the same head SHA: its run could have been classified against another base.
7. **These always run everything:** any API or git error, an answer that cannot be read, no base within the fetched history (a push has to fetch more than today's 2 commits, a PR does not), and a change since the base to `ci.yml`, `.github/actions/`, `scripts/ci-*.py`, `scripts/test-in-parts.py`, `Directory.Packages.props`, `nuget.config` or `global.json`. For a push, "everything" is what it runs today without `windows_all`.
8. **The daily result is an issue.** A job after the gate (with `always()`, or a red gate would skip it), on `schedule` and on `workflow_dispatch` on `master`, is the only one with `issues: write`, and has no other permission and no checkout; so its script stands in `ci.yml` and names the repository to `gh`. When the gate of a daily run is not green, it comments on the open issue labelled `ci-daily` that `github-actions[bot]` opened, or opens one: commit and link to the run, no log text. A green run of either event comments and closes it. A red run by hand reports nothing. The label goes into `.github/labels.yml`, and the first report works before the label exists.

## Tasks

1. Workflow and scripts as decided. The path rules exist once, for PRs and pushes. The proof is a script with only the standard library that calls `gh api`; `changes` gets `contents: read`, `actions: read` and `pull-requests: read` (a job's own list replaces the workflow's) and no write permission. Use `gh` and the actions already in the repository, no new one. Titles, branch names and other text of a PR never reach a shell or the log.
2. **Closure guard** in `CiChangeFlagTests`: compute from the `.csproj` files the project references and linked files (`Compile`, `Content`, `None`, `EmbeddedResource`, `AvaloniaResource`, `Import`) of each test project, take the jobs that run it from `ci.yml`, leave out the job of `windows_all`, and require that the detect script, for a PR, sets their flag for a file in every folder reached. `$(Brand…)` in a path stands for `brands/` and for the values `brands/Brand.props` gives it for `nx`, two of which are in `docs/assets/`. Resolve paths written with `..`; a `ProjectReference` the test cannot resolve fails it. Show that it reports a reference no rule covers. Add cases for each file "used without a project reference" above, an unknown folder at the root, and a new folder below `tests/`.
3. **Proof tests** run the real script in a temporary repository with a stub `gh` on the `PATH`: one accepted case, then each condition of Decided 5 to 7 broken alone, each giving everything. Include: head one commit behind; other tree; fork; base changed; newest run of the head failed after an earlier green one; a PR run from a branch named `master` among the runs; newest `master` run red; `ci.yml` changed; `gh` fails, prints nothing, prints HTML; two dropped pushes, both proven; one of two unproven; documentation on top of a proven commit; a commit of a documentation PR whose CI is green, which must still run `light`; `deploy.yml` changed; a second PR with the same branch and head SHA. `CiChangeFlagTests` runs the step's script in an empty repository: a script file it calls has to be put there.
4. Gate: the new flags in its environment, its loop and `check`. `CiTestShardTests` expects the new flags of the two Windows jobs instead of `code`, finds shards in every job that has them, still requires each project once on Linux and once on Windows, and still runs the gate script. `AndroidReleaseBuildTests` wants `android-emulator` last in the gate's `needs`. The report job is the one job outside the gate's `needs`: name it there and assert that no other job is, and that no other job has a write permission. Run the report's script with a stub `gh`: red without and with an open issue, green with and without one, and an open `ci-daily` issue by someone else, which stays untouched.
5. Skills: what runs when, the proof, the daily run and who acts on its issue, where a new test project goes. Correct "A push to `master` runs everything" and "`CI gate` needs both". The sentence in `AGENTS.md` changes only by the exception for a `docs/` file that a project embeds. In `docs/deploy/README.md`, in Vietnamese: before a release, no `ci-daily` issue is open; the server tests on Windows run only daily or by hand.

## Constraints

- **The most likely fault is a skip that nobody notices.** A green gate with a flag that is wrongly false looks like success. Each push logs, for every commit since the base, the PR and run that prove it, or the condition that failed.
- Do not take `github.event.before` as the base: GitHub drops waiting pushes, and the run before may have been red.
- Do not accept a run because its commit "looks the same": the head must contain the parent. A run on a head that is behind tested a merge whose base you cannot know.
- `continue-on-error` stays forbidden in the workflow. A failed lookup is handled in the script.
- Do not let "no base" or "no PR" end in `false` flags.
- `light` stays a matrix entry of the job `test`, without `analyzers`: `CiAnalyzerRunTests` reads it there and passes unchanged. The other test jobs keep `RunAnalyzers: "false"` and, for `CiTestPartsTests`, `timeout-minutes: 20`.
- `satellites` stays a matrix entry, and the deploy steps stay before `Build` with `if: matrix.shard == 'satellites'`. Keep `EachDeployTestRunsInOneShardThatExists` and its three rows, also where the shard moves to another job; 728 deleted other tests because of them.
- If the path rules leave `ci.yml`, the cases of `AndroidReleaseBuildTests` for `apk_re` and `ignore` read them at the new place; none goes.
- Do not move a project out of its Linux shard, and do not touch what the tests assert, except the guard tests named here.
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue, not an ad-hoc change.

## Definition of done

- [ ] `CiChangeFlagTests` shows: `server/Nx.Host/A.cs` gives `server` without `client`; `ui/Nx.UI.Components/A.axaml` the reverse; `wasm/Nx.Web/A.razor` and `wasm/Nx.Web/wwwroot/css/a.css` neither; `wasm/Nx.Web/wwwroot/_headers` `server` alone; `contracts/…`, `server/Nx.Domain/A.cs` and `new-folder/a.txt` both; all with `code`. `docs/assets/zalo.png` and `docs/assets/logo.png` give `code` and `client`; `docs/a.md` nothing.
- [ ] `schedule` sets every flag except `mobile`, which the emulator job replaces as today, and no iOS head; `workflow_dispatch` also `mobile` with iOS; `push` without a proof what `schedule` sets, without `windows_all`; `pull_request` never `windows_all`.
- [ ] The closure guard fails when `ui/` is removed from the client rule and when `socket/Nx.Socket/` is given to `client` alone. Say in the PR that you tried both.
- [ ] Every proof case of task 3 passes, and each negative one fails when its condition is taken out of the script.
- [ ] The gate test fails for each new job that failed, was cancelled, or was skipped with its flag true, and for an empty `client`, `server` or `windows_all`.
- [ ] A dry run of the proof against GitHub, read-only, for the 20 commits up to `ebde0f2c`, one line each, is in the PR body: `4105fca0` is proven; `9739554f` is not, because its head lacked the parent; the 15 and 5 of the findings, or an explanation of the difference.
- [ ] The same dry run has worked once in the job `changes` with the job's own token: a temporary commit on this PR, removed again, with the run linked. Without it a missing right would only show as pushes that always run everything.
- [ ] `CI gate` is green on this PR, which sets every flag but `windows_all`, `installer` and `mobile` because it changes `ci.yml`.
- [ ] The PR body has a table of measured seconds: jobs, runner-seconds and time to the gate of two runs before 727 and of this PR's run, and which jobs would have run for one real server-only, client-only and portal-only PR.
- [ ] Every Verification command ends with 0 warnings and 0 errors.

Expected, to be measured and not promised: a PR loses the Windows job of 210 to 300 s; a bit more than a quarter of PRs also lose the two server shards and about a fifth the two client jobs; a proven push runs 2 to 4 jobs instead of 12.

## Verification

```bash
python3 -c "import yaml; yaml.safe_load(open('.github/workflows/ci.yml')); yaml.safe_load(open('.github/labels.yml'))"
dotnet build tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --no-build --verbosity minimal
```

## Not shown by any test

Say this in the PR, for the coordinator to check after the merge:

- The push of this prompt's own merge runs everything. The next code PR merged up to date must give a push with only `changes`, image jobs whose paths changed, and the gate. Compare its seconds with the findings.
- One `workflow_dispatch` on `master` after the merge shows the Windows run; the first night shows the schedule. That the issue is really opened is seen at the first red night; the tests show it against a stub only.
- **What remains of forging.** A fork cannot prove a tree, and an edited `ci.yml` runs everything at its push. But "everything" is then what the edited `ci.yml` says, and a merged change that empties a test or `test-in-parts.py` is green here as it is today. Against that stand write access, review and `CODEOWNERS`, not this script.
- An intermittent fault gets one look less for each merge, like the one of run 52741321694.
- A Windows-only fault in server, satellite, architecture or portal code is seen up to a day later. A test that starts to read a file outside its references is noticed by no rule; the daily run catches what it breaks.

## Out of scope

- Analyzers, Dockerfiles, fixtures, `scripts/test-in-parts.py` and its table `scripts/test-seconds.json`. The table only balances the parts, and the script fails unless every listed test ran, so Decided 7 does not name it.
- Sharing one build between jobs, narrower rules for the image jobs, the emulator or the installer.
- The triggers and permissions of every other workflow; branch protection.
