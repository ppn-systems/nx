---
name: deploy-and-ci
description: >-
  How CI and deployment are wired in Nx: what the CI gate requires and when
  jobs are skipped, the places a new project or test project must be added,
  the files a new environment variable must appear in, compose profiles,
  Dockerfiles, the server identity volume, and deploy script tests. Use for any
  change under deploy/, .github/workflows/ or scripts/, when adding a project,
  an environment variable or a container, and when a CI job or a deployment
  guard test fails.
---

# Deploy and CI

Owner decision D18: no compose or deployment file at the repository root. D8: self-host is single-node Docker Compose.

## CI (`.github/workflows/ci.yml`)

- The required check is `CI gate`. It fails when a needed job failed, was cancelled, or was skipped although its change flag was set. Individual jobs may be skipped legitimately.
- A new push cancels the running CI of the same PR. A `CI gate` that failed only because of that is not a failure of the code; say so on the PR instead of pushing again. Pushes to `master` share one group and cancel nothing: one run goes on, the newest waits, and GitHub drops those between.
- Jobs, not steps, are what wait for a runner, and the repository has about 20 runners at once: split work inside a job and add no job.
- Change detection: a PR that touches only `docs/`, `.agents/`, `*.md` and a few repository metadata files runs no build and no test, except what a project links (files of `docs/assets`, which is client code) or declares (`docs/deploy/`, the deploy workflows). Server, satellite and contract changes run the smoke jobs, whose image builds are the Native AOT publish; client changes compile the Android head, in the emulator job when that runs and otherwise on its own. No job of `ci.yml` builds the iOS head. `CiChangeFlagTests` runs the classifying script for sample changes.
- **Which tests run is read from the project files** by `scripts/ci-select.py`, in the step `Classify changed files`. A changed file belongs to the project with the longest folder prefix and to every project that links it (an item, an import, `ApplicationIcon` or `<ReadsAtRunTime>`); selected are the test projects among everything that references such a project, and always the architecture tests. Everything runs for shared build files, `ci.yml`, `.github/actions/`, the CI scripts, a file no project owns or declares and no rule covers, a deleted project, an empty diff and any error of the script; the log names what was not selected. A job starts when it has a selected project, and `test-in-parts.py` runs the selected ones of its list (`NX_SELECTED_TESTS`). The shell tests of the `satellites` shard run only when what they read changed (the table `SHELL` in the script: a new read of a shell test goes there). `Client tests (windows-latest)` runs for a PR only for what Windows alone can break (`windows_re` in `ci.yml`: a new folder of Windows code goes there). The graph is compared with `dotnet msbuild -getItem` by `CiChangeFlagTests`.
- A push to `master` does not repeat what its PRs proved (`scripts/ci-proof.py`). Its base is the newest finished, not cancelled `push`, `schedule` or `workflow_dispatch` run on `master`, which has to be green; each commit since then has to be documentation or proven: the merged PR's head holds the commit's parent, has the commit's tree and has a green CI run. So merge `master` into the branch before merging a PR, or the push runs everything. A proven push runs only the image jobs for what changed since the base; a documentation commit runs `light`; a commit since the base that changes `deploy.yml` or `deploy-admin.yml` also runs the deploy script tests. Anything unclear runs everything, as does a change to `ci.yml`, `.github/actions/`, `scripts/ci-*.py`, `scripts/test-in-parts.py`, `Directory.Packages.props`, `nuget.config` or `global.json`. The log of `Detect changes` says for each commit what proves it or why not.
- The daily run (`schedule`, 02:41 in Vietnam) and a run started by hand run everything, the server's tests on Windows among it, which no PR or push runs. When the gate of the daily run is not green, the job `Daily report` opens or comments on the issue labelled `ci-daily`; a green daily run or run by hand closes it. Whoever coordinates the work acts on that issue before the next release: read the linked run, then fix it like any red `master`. `packages.yml` warns in its summary, and never refuses, when the newest full run (daily or by hand, on `master`) is red or does not hold the released commit (`docs/deploy/README.md`).
- **Only `.github/workflows/ios.yml` asks for a Mac**, and nothing waits for it: GitHub's Macs are often busy. It starts by hand or weekly, builds the iOS head for the simulator and runs `scripts/ios.sh simulator`, which fails when the app is gone after 30 seconds or left a crash report. No workflow calls, starts or follows it, and neither the gate, the daily report, `ci-proof.py` nor a release reads it (`IosWorkflowTests`). `scripts/ios.test.sh` runs beside `release.test.sh` in the `satellites` shard when one of the two iOS scripts changed.
- `Android APK starts (emulator)` publishes the APK as released, runs `scripts/android-emulator-check.sh` and then signs in against a real Host (`scripts/android-emulator-signin.py`), for changes to the Android head, `app/Nx.Shell/Platform/`, `socket/Nx.Socket.Sessions/`, `ui/Nx.UI.Storage/`, the scripts, `ci.yml`, `packages.yml`, `global.json`, package versions, shared build settings or composite actions; `Release: Apps` runs the same check before it signs.
- A change to the Host, its image or its part of the compose file runs `bash tests/deploy/host-smoke.sh`: it starts `postgres`, `migrate-init` and `host` from the real compose file on PostgreSQL 17, deploys a second version with `remote-deploy.sh`, which moves the database to 18, and needs Docker, so `tests/deploy/run.sh` does not include it.
- The `light` test shard runs `bash tests/deploy/aot-guard.test.sh`, which proves that a publish still fails on a method that can only throw. It needs clang, so `tests/deploy/run.sh` does not include it.
- Linux test shards run integration tests (Docker is present). A job has one change flag, so the shards are three jobs (`test`, `test-server`, `test-ui`). `Nx.UI.Tests` has a shard of its own, and the deploy script tests run in the `satellites` shard. `deploy/remote-deploy.test.sh` runs its cases at the same time, so a case shares no file with another.
- `scripts/test-in-parts.py` runs the test projects of a job, on Linux and Windows: at most as many processes as cores, each log printed whole, and a failing one named. On Windows the projects in `WHOLE_ON_WINDOWS` (the Host tests) run whole, because their parts there were slower and waits timed out; a `dotnet test` still running after `TIMEOUT_SECONDS` (below the job's timeout) is killed with its children and its log printed. The gate also fails when a flag of the `changes` job is neither `true` nor `false`. A project in its `PARTS` runs in that number of processes: the script lists the classes of the built assembly and deals them by the seconds in `scripts/test-seconds.json`, the heaviest first, each to the lightest part, the classes of serial collections (marked by `--weigh`) before the others; a class the file does not know weighs by its number of tests. It fails before a test runs unless every class is in one part, and after the run unless every listed method has a result in its own part and in no other. A project that becomes slow gets an entry in `PARTS`; no test and no step asks for a fresh table. Make the table again when the longest part of a project takes more than 1.25 times the mean of its parts: download the logs of at least three Linux runs (`gh api repos/ppn-systems/nx/actions/jobs/<id>/logs`) and run `python3 -I scripts/test-in-parts.py --weigh <log>...`; each log or `--results` folder counts as one run. Every process gets its own temporary and Nalix folders, and with `NX_TEST_POSTGRES_ADMIN_CONNECTION` set they run one at a time. `THREADS` gives `Nx.Application.Tests` more xunit threads than cores. Tests that run beside others must wait for a signal or a time, never for a number of turns.
- The two Windows jobs run every test project without the integration tests (`--without-integration`): `Client tests (windows-latest)` the contract, socket and UI tests, on `windows_client`; `Build & Test (windows-latest)` the rest, only daily and by hand (flag `windows_all`). `CI gate` needs both when their flags are true.
- The job `Windows installer` (change flag `installer`) publishes, checks and packs both Windows editions with `scripts/publish-windows.ps1` and `scripts/pack-windows.ps1`, builds the one MSI from both installers with `scripts/pack-windows-msi.ps1`, runs some tests in a 32-bit test host and installs on the runner. `packages.yml` runs the same three scripts with its signing between them, so a change to what a release does for Windows goes into a script. win-x86 is not Native AOT (`app/Nx.Desktop/Windows.x86.targets`), and a publish that succeeds, or anything run in an x64 process, proves nothing about it. The MSI is the only Windows file a release offers people: no `.exe` goes on a release (`release.sh` refuses it). It only carries the installer: after a successful install or update the installer removes the MSI product and its setup folder, so nothing may rely on either one after that. A running installer is then moved, and the x86 one is a CoreCLR single file that reads its assemblies from its own path, so it loads them all at start (`BundledAssemblies`). The oldest Windows stands in `WindowsFloor` and in `installer/msi/Package.wxs`, and another value is the owner's decision.
- `CiTestShardTests` fails when a test project is not in exactly one Linux shard and exactly one Windows job, when the gate would pass although a job failed, was cancelled or was skipped, and when a job other than `Daily report` is outside the gate or may write.
- Each Linux shard pulls its container images with retries before its tests (`tests/deploy/pull-images.sh`), because Testcontainers tries a pull once. A test that starts a new image adds it to the shard's `images` in `ci.yml`; `CiTestImageParityTests` compares the two. The reaper's tag is read from the built Testcontainers package.
- A shard fails when a project of it ends with an error or reports no test.
- A change to a satellite, its image, its part of the compose file, or anything that changes the Host image runs the one `Satellite smoke test` job: `tests/deploy/satellite-smoke.hcl` builds the Host image and every satellite image at the same time, and `bash tests/deploy/satellite-smoke.sh` requires each service to start on a database migrated by `migrate-init`, stay up and stop with exit code 0, also behind an init process.
- **The analyzers run once per run, in the `light` shard**, which builds `tests/Nx.Tests.slnx` and `scripts/check-windows-imports.cs` (the one program in no project) before it runs its own tests. The other shards, both Windows test jobs, `Windows installer` and the Host build of the emulator's sign-in step only compile (`RunAnalyzers: "false"` in `ci.yml`): the output is the same bytes and most of the time was analysis. So a code-style, trimming or reflection error shows in `Test (light)` and not in the shard that owns the code. The Android and iOS heads, `packages.yml` and `deploy-admin.yml` keep their analyzers, on every project in every run. In a PR the `light` build analyzes only the projects the change can break: it alone sets `NX_ANALYZE`, and one condition in `Directory.Build.props` turns them off for the rest, which are still compiled. The daily run, a run by hand and a change that selects everything analyze all.
- `RunAnalyzers=false` also silences the trimming and AOT analyzers. The AOT compiler still fails a publish on what the program can reach, so the image builds are a second check of D6, and `light` is the only complete one. `CiAnalyzerRunTests` fails when a project or a `.cs` file is outside that build, or when something turns its analyzers off.
- Two PRs that are each green can break `master` together (one adds an interface member, the other an implementer). Merge `origin/master` into the branch before the PR is opened and again before it is merged.

## The .NET SDK

`global.json` at the root allows any .NET 10 SDK and no other major version or preview. It is the only place that names the SDK: workflows use `global-json-file: global.json` (`.github/actions/setup-dotnet` does, and prints `dotnet --version`), never `dotnet-version`. Without the file `dotnet` takes the highest SDK on the runner image. The Dockerfiles do not copy it, because each `dotnet/sdk` image holds one SDK; `GlobalJsonTests` keeps their major version equal to it. `Directory.Build.props` sets `EnableSourceLink` to `false`, because SourceLink in the .NET 10 SDK rejects the 64-character commit ids of this repository; no build passes it on the command line, except in `deploy-admin.yml`, which can build a ref from before the property.

## Adding a project

A test project:

1. a Linux shard's `projects` list in `ci.yml`, in the job its folder sets: `tests/app/` in `ui`, `tests/server/` and `tests/satellites/` in `server` or `satellites`, any other in `light`;
2. one Windows job's `PROJECTS` list in `ci.yml`: the client's job for a test of client code, else `Build & Test (windows-latest)`; a project with integration tests goes to a job that passes `--without-integration`;
3. `tests/Nx.Tests.slnx`: besides the Windows build, it is what `light` analyzes, so a project outside it is checked by nothing.

A production project, in addition:

4. `Nx.sln`, the `.slnx` of its folder and `tests/Nx.Tests.slnx` (every project but the mobile heads);
5. a project reference in `tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj` and a row in the allowed-references tables of `LayerDependencyTests`;
6. for a deployable satellite: a Dockerfile in `deploy/docker` that copies the project files of the full project-reference closure before restore, the analyzer configuration before restore (compiler warnings take their severity from `.editorconfig`), and before publish one folder for each project of the closure and none outside it, `contracts/` whole (`DockerBuildContextStructureTests`); the publish passes `-p:RunAnalyzers=false`, a compose service behind its own profile, the list in `tests/deploy/satellite-smoke.sh` and the matrix in `tests/deploy/satellite-smoke.hcl`, and the image build in `.github/workflows/images.yml`.

Workflow files are owned by the maintainer (`.github/CODEOWNERS`). A prompt that needs one of these edits declares the path.

## Environment variables

A key added to `deploy/.env.example` must also appear in `deploy/docker-compose.yml`, `.github/workflows/deploy.yml`, `docs/deploy/secrets-and-variables.md` and `scripts/gh-bootstrap-environments.sh`; `DeploymentConfigParityTests` checks all of them. Secrets carry no value in the example file. A switch for a built Zalo feature defaults to on and turns the feature off (`omnichannel`). Scripts never echo or trace configuration. A typed Host setting is read through `HostEnvironmentReader`: absent, empty and blank give the default, any other value that cannot be read stops the start and is named, so check what `deploy/` passes before tightening one; the row for it goes into `HostOptionsEnvironmentTests`.

## Compose (`deploy/docker-compose.yml`)

- No service publishes a host port. Ingress is the tunnel profile, and the Host trusts a forwarded client address only from the proxies listed in `NX_TRUSTED_PROXIES`.
- Optional services sit behind their own profile; `deploy/resolve-features.sh` selects profiles from the environment file.
- Every service that runs the Host image sets `NALIX_BASE_PATH` to a writable path; Nalix otherwise creates its directories under `/data`, which the image user cannot do.
- **The server identity key lives in the `nx_host_identity` volume.** Losing or replacing it makes every pinned client and portal fail with a key mismatch (D2). Never regenerate it as a fix.
- A deploy runs `postgres-roles-init` and `migrate-init` of the new version while the old containers serve, and replaces containers only after that (`deploy/remote-deploy.sh`, tried against a real Compose by `tests/deploy/host-smoke.sh`).
- Migrations run once as the database owner before the Host starts; every long-running process connects as the runtime role (see `postgres-and-tenancy`).
- The stack runs PostgreSQL 18; `docker-compose.postgres17.yml` runs it on 17 for a server that has not moved yet, and `deploy/postgres/upgrade.sh` guards and performs the move (`docs/deploy/postgres-18.md`). While that path exists, every migration must stay valid on 17: a server migrates before it moves.
- Database backups are encrypted logical dumps to a separate bucket, daily and before each deploy; restore is `docs/deploy/restore.md`.
- Image tags are explicit; `latest` is rejected.
- `deploy/docker-compose.dev.yml` is for a developer's local dependencies only.

## Scripts and their tests

`deploy/*.sh` have shell tests that need neither Docker nor network, except `tests/deploy/identity-volume.test.sh`: it builds the `db-backup` image to check that it can archive the identity volume, is skipped on a machine without Docker and fails without it in CI (`NX_TEST_DOCKER_BUILD_ARGS` adds build flags):

```bash
bash deploy/remote-deploy.test.sh
bash deploy/resolve-features.test.sh
bash tests/deploy/run.sh
```

Run them and `tests/architecture/Nx.Architecture.Tests` (the deployment guard classes) after any change under `deploy/` or `.github/workflows/`.

## Admin portal

Deployed by hand through `.github/workflows/deploy-admin.yml`, never on push; see `admin-portal`.

## Operator documentation

`docs/deploy/` holds the operator's guides (first deployment, secrets and variables, host hardening, tunnel, push providers, Messenger webhook, restore, breach notification). When a change alters what an operator must do, update the guide in the same PR.
