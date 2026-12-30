# 726 — Check the code style once per run, and check files out with LF everywhere

> **Type:** ci
> **Scope:** `.github/workflows/ci.yml`, `deploy/docker`, line endings
> **Depends on:** 722, merged as `d2e810e2`. In parallel with 723: in `ci.yml` it changes at most the time limits of the job `windows-installer`, you only its environment; whichever merges second merges `origin/master` (the skill too). 727 changes which jobs run and comes after this one. In parallel with 728 and 729: they edit no file you do, except the skill (729).
> **Declared paths:**
> - `.gitattributes` (new)
> - `server/Nx.Abstractions/Storage/IStorageUsageService.cs`, `tests/app/Nx.UI.Tests/Composer/ComposerRoomAttachmentTests.cs`, `tests/app/Nx.UI.Tests/Rooms/RoomMembersViewModelTests.cs` (line endings only)
> - `.github/workflows/ci.yml`
> - `deploy/docker/{host,sidecar,fcm,connector-zalo,connector-messenger}.Dockerfile`
> - `tests/architecture/Nx.Architecture.Tests/`: `CiTestShardTests.cs`, `DockerBuildContextStructureTests.cs`, and new files for the two guards
> - `tests/**/*.cs`, only for a test that fails on Windows because its literals now hold LF
> - `.agents/skills/deploy-and-ci/SKILL.md`, `CONTRIBUTING.md`

## Context

One CI run compiles most of the tree up to five times, plus five image publishes, and each time runs every analyzer on it. The answer is the same each time. After this prompt the shard `light` runs the analyzers once over everything, and the other builds only compile. D6 stays as strict as it is: this prompt moves the check and removes none of it.

Today the Windows jobs are also the only place that sees errors caused by CRLF checkouts. They lose their analyzers here, so CRLF checkouts have to end in the same PR.

## Findings

Verified on the branch of 722 at a1967434 (later commits there do not touch the workflows), SDK 10.0.405, 4 cores shared with other work:

**Analyzers**

- `dotnet build tests/Nx.Tests.slnx -c Release`, restored, from empty artifacts: 198 s; with the environment variable `RunAnalyzers=false`: 67 s. All 434 `Nx*.dll` in the output were **byte-identical**. Source generators still run and compiler warnings are still errors.
- `RunAnalyzers=false` **also silences the trimming and AOT analyzers.** A reflection `JsonSerializer.Serialize` fails a normal build with IL2026 and IL3050; without analyzers the same build succeeds.
- The AOT compiler refuses such a call only when the program can **reach** it. In `Nx.FCM`, published without analyzers: called from `Main`, IL3050 and IL2026 are errors and the publish fails; the same method never called, the publish succeeds. So `light` is the only complete check of D6, and the image builds are the second one.
- A build of `tests/Nx.Tests.slnx` with analyzers reported IL2026 and IL3050 for a probe in each of the seven projects with `PublishAot`: `Nx.Host`, `Nx.Sidecar`, `Nx.FCM`, both connectors, `Nx.Desktop`, `Nx.Install`.
- That solution holds every `.csproj` of the repository but `Nx.Android` and `Nx.iOS`. The five projects `light` builds today do not reach `Nx.Sidecar` or the other test projects.
- No `.cs` file has an `#if`, so a Linux build analyzes the code Windows compiles.
- **One program is in no project:** `scripts/check-windows-imports.cs`, which `publish-windows.ps1` starts with `dotnet run`. `Directory.Build.props` and `.editorconfig` apply to it: `dotnet build scripts/check-windows-imports.cs -c Release` works on Linux (8 s) and fails with IDE0005 on an unused `using`; with `RunAnalyzers=false` it passes. In CI only the job `windows-installer` compiles it, so without a build in `light` its first analysis would be a release.
- **The PR of this prompt does not run `windows-installer`:** its flag follows neither `ci.yml` nor `.gitattributes`. The push after the merge would be the first run of the changed job.
- `scripts/android-emulator-signin.py` builds `Nx.Host` once more, inside the emulator job.
- The four shards are one matrix job, so what differs between them has to come from the matrix; `jobs.<id>.env` can read it. `CiTestShardTests.EveryTestStepRunsAndReportsItsFailure` pins the text of the shards' one build loop, and `ShardEntry` reads `shard`, `images`, `projects` in that order: put a new key after `projects`. `DeployHardeningTests` needs a step whose name starts with `Build` after the deploy steps.
- `AndroidReleaseBuildTests` refuses the text `if:` anywhere in the emulator's sign-in step, comments included.

**Line endings**

- The repository has no `.gitattributes`; `.editorconfig` asks for LF. In the index every text file is LF, except the three declared files, each with **one** CRLF line, none inside a string. There is no `.bat`.
- A clone with `core.autocrlf=true` writes CRLF to all of them. With comments inside a multi-line expression, a CRLF file fails the build with IDE0055 where the LF file has no error (built both). Prompts 610 and 631 warn authors about exactly this.
- With `* text=auto eol=lf`, `git add --renormalize .` changes those three files and nothing else, and the same clone has LF. Git recognises all 69 binaries (`png`, `ico`, `woff2`).
- **Migrations:** `SqlMigrationRunner.LoadEmbeddedScripts` hashes the embedded text as it is, line endings included, and refuses a database whose stored checksum differs. The scripts are LF in the index and the images are built from LF, so production checksums do not change. A Host built from a CRLF checkout has other checksums: a development database it migrated will be refused once ("checksum mismatch").

**Images**

- Each of the five Dockerfiles copies all of `contracts/`, `server/` and `satellites/` before its publish. A change to `satellites/` therefore publishes the Host again, and one to `Nx.Handlers` publishes every satellite again.
- I copied only what each restore layer names (its project closure) into an empty folder, with `.editorconfig` and the props files, and ran the Dockerfile's restore and AOT publish there without analyzers: all five ended with 0.
- Publish seconds with → without analyzers: `Nx.Sidecar` 124 → 101, `Nx.Connector.Zalo` 141 → 92. The AOT compiler is most of what is left.
- `DockerBuildContextStructureTests` checks the restore layer and requires `.editorconfig` before the publish. `CiChangeFlagTests` reads the project from `dotnet publish <project>.csproj`.

**CI before**, seconds, from recent PR runs (52739912873, 52736029713, 52741936985; images from about 20 successful runs):

| Job | Build step | Whole job |
|:--|--:|--:|
| Test (light) | 153–214 | 221–281 |
| Test (server) | 149–203 | 344–539 |
| Test (satellites) | 121–133 | 269–285 |
| Test (ui) | 144–180 | 357–417 |
| Build & Test (windows-latest) | 330–357 | 470–531 |
| Client tests (windows-latest) | 116–186 | 330–476 |
| Satellite smoke test, images not cached | 496–793 | 569–874 |
| Host smoke test, image not cached | 139–259 | 307–443 |

Suspected:

- The Windows runner checks out CRLF today (the default of Git for Windows). The new guard shows on the PR that it no longer does.
- A Windows test may compare a multi-line literal, now LF, with text made with `Environment.NewLine`. I found none by searching; the Windows jobs decide. Correct such a test in the test, never by an exception in `.gitattributes`.

## Decided

1. `.gitattributes`: `* text=auto eol=lf`; `png`, `ico`, `woff2` and the other binary types of `NamingTests` as `binary`; `*.sln text eol=crlf`, which is what Visual Studio writes and a Windows checkout has today (`dotnet sln` on Linux reads it). `.sh`, `.ps1`, `.slnx` and `.sql` are LF everywhere.
2. `light` builds `tests/Nx.Tests.slnx` and `scripts/check-windows-imports.cs` with analyzers, then runs its five projects. No new job.
3. `RunAnalyzers: "false"` in: the shards `server`, `satellites` and `ui`; both Windows test jobs; the job `windows-installer`; the emulator job's step that signs in. As environment in `ci.yml`, so that the scripts `packages.yml` shares stay as they are.
4. Analyzers stay on for the Android and iOS heads, including the emulator job's publish, and in `packages.yml` and `deploy-admin.yml`.
5. The five Dockerfiles publish with `-p:RunAnalyzers=false`, for CI and for releases, which use the same files. The AOT and trimming errors of the compiler itself stay errors.

## Tasks

1. The line endings (decision 1), with the three files normalised.
2. A guard in `Nx.Architecture.Tests`: no text file of the repository holds a carriage return, except `*.sln`. The message names the file and says how to refresh a checkout. It must run on Windows too, where it proves the checkout.
3. The workflow (decisions 2 to 4). The build of `light` and the loop of the other shards both stop at the first error.
4. A guard that ties the two sides together, reading the workflow as the existing CI tests do:
   - every `.csproj` in the repository is in `tests/Nx.Tests.slnx`, except the two mobile heads;
   - every `.cs` file git would commit lies in the folder of a project, or the same shard builds it by name;
   - exactly one shard builds that solution, and neither the workflow's `env`, its job, its matrix entry, its steps nor its command turns analyzers off;
   - the steps of `ci.yml` that build or publish the heads keep them;
   - no `.csproj`, `.props` or `.targets` turns them off (`RunAnalyzers`, `RunAnalyzersDuringBuild`, `EnableNETAnalyzers`, `EnableTrimAnalyzer`, `EnableAotAnalyzer`).
   Adapt `EveryTestStepRunsAndReportsItsFailure` to the second form of the build; it must still require that every shard builds what it tests and that a failed build fails the step.
5. The Dockerfiles (decision 5): the sources copied before the publish are the project's closure, one folder for each project; `contracts/` may stay whole, because all five need all of it. Keep `.editorconfig`: compiler warnings take their severity from it.
6. `DockerBuildContextStructureTests`: each project folder of the closure is copied before the publish, and no folder of a project outside the closure is. Test the rule on small invented Dockerfiles, as the file does now: one with a missing folder, one with `COPY server/ server/`.
7. The skill: where analyzers run and why only there, that a style error now shows in `light` and not in the shard that owns the code, that a new project needs `Nx.Tests.slnx` for this reason too, and what a Dockerfile copies. It says that the analyzer configuration comes before *restore*; the test requires it before *publish*. `CONTRIBUTING.md`: how to refresh an existing Windows checkout (commit or stash first), and that a development database migrated by a CRLF build has to be recreated.

## Constraints

- **The plausible wrong result:** `RunAnalyzers=false` at the top of `ci.yml` or for the whole `test` job. Everything is green and quick, and nothing checks style, trimming or unreachable reflection any more.
- `RunAnalyzers` is a build switch only. Do not lower a severity, remove `TreatWarningsAsErrors` or add a suppression.
- No byte of a file under `server/Nx.Infrastructure/Migrations/Scripts/` or of a golden file changes. Do not make `SqlMigrationRunner` normalise line endings and do not touch stored checksums.
- No test is removed, skipped or filtered, and no change flag is altered (that is 727).
- Do not build once and hand the output to the other jobs: the test output is over 1 GB, and each waiting job would queue for a runner again.
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue, not an ad-hoc change.

## Definition of done

- [ ] `git add --renormalize .` on the finished branch stages nothing. With `origin/master` merged in, `git diff origin/master --ignore-space-at-eol` of the three normalised files is empty, and so is `git diff --stat origin/master -- '*.sql' '*.txt'`.
- [ ] `git -c core.autocrlf=true clone` of the branch into a temporary folder: `git ls-files --eol` shows `w/crlf` for `Nx.sln` only.
- [ ] The line-ending guard fails when one of the three files gets its CRLF back, and passes in `Build & Test (windows-latest)` on the PR.
- [ ] The analyzer guard fails for each of these, tried and reported: `RunAnalyzers: "false"` reaching `light`; a project taken out of `Nx.Tests.slnx`; `scripts/check-windows-imports.cs` taken out of the build of `light`; the property set in `Directory.Build.props`.
- [ ] A reflection serializer call that nothing calls, put into `satellites/Nx.Sidecar` for the trial, fails the command `light` runs with IL2026 and IL3050; the same command with `RunAnalyzers=false` succeeds. Both results are in the PR; the probe is not in the diff.
- [ ] Each of the five projects restores and publishes with the Dockerfile's commands in an empty folder that holds only what the Dockerfile copies (`clang` is in the cloud image). The two smoke jobs on the PR build the real images and pass.
- [ ] `CI gate` is green on the PR, with every job that ran before still running.
- [ ] `Windows installer (windows-latest)` has passed once on this branch with the final `ci.yml`: a temporary commit that changes one comment in `scripts/windows-common.ps1` starts it. Let that run end before you push the commit that takes it out again (a push cancels it), and link the run in the PR.
- [ ] The PR body has the table above with a third column: the seconds of this PR's last full run, job and build step, with its run number. Expected, not promised: `server`, `satellites`, `ui` and Windows client 50 to 120 s shorter, the other Windows job about 200 s, `light` about 60 s longer, uncached satellite images 100 to 200 s shorter. Give what was measured, also where it is worse, and the seconds of the installer job beside its newest earlier run.
- [ ] The PR says what it cannot show: the gain of the smaller copies appears only after `master` has written the new cache, on a later PR that changes only `satellites/` or only `Nx.Handlers`.
- [ ] Every Verification command ends with 0 warnings and 0 errors.

## Verification

```bash
dotnet build tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --no-build --verbosity minimal
bash tests/deploy/aot-guard.test.sh
bash tests/deploy/run.sh
```

Here `dotnet build tests/Nx.Tests.slnx -c Release` is allowed as well: it is the command of `light` and holds no mobile head. Run it, and `dotnet build scripts/check-windows-imports.cs -c Release`, once with analyzers at the end.

## Out of scope

- Which jobs run for which change, a daily run, the Windows jobs' lists (727); deleting tests (728); fixtures and parts (729).
- `packages.yml`, `images.yml`, `deploy-admin.yml`, the scripts for Windows, cache settings of the image builds.
- Analyzer rules, their severities, and new code style.
