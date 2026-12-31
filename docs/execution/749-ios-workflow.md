# 749 — Build the iPhone app in a workflow of its own

> **Type:** ci
> **Scope:** `.github/workflows`, `scripts`, `app/ios`
> **Depends on:** none; runs beside 743 to 748, which change the client's screens
> **Declared paths:**
> - `.github/workflows/ios.yml` (new), `.github/workflows/ci.yml`
> - `scripts/ios.sh`, `scripts/ios.test.sh` (new)
> - `app/Nx.iOS/`
> - `tests/architecture/Nx.Architecture.Tests/`: `CiChangeFlagTests.cs`, `CiAnalyzerRunTests.cs`, `CiPushProofTests.cs`, `IosWorkflowTests.cs` (new), another CI guard only if it reads the removed job
> - `.agents/skills/deploy-and-ci/SKILL.md`, `.agents/skills/avalonia-client/SKILL.md`
> - `docs/deploy/ios.md` (new, Vietnamese), `docs/deploy/README.md`, `docs/deploy/packages.md`

## Context

The owner asked on 2026-12-31: "nghiên cứu thêm workflow để build app IOS riêng nha (vì hay ko có máy chạy nên cần build riêng để ko ảnh hưởng á)". GitHub's Macs are often busy. Today a manual CI run asks for one and its whole result waits. After this change exactly one workflow asks for a Mac, nothing waits for it, and it proves more than today: that the app starts.

Sending the app to real iPhones through TestFlight needs a paid Apple account the owner does not have yet. It is a later prompt.

## Findings

Read in the source at 04a0d86d and from GitHub; nothing for iOS was built here.

- Verified: `ci.yml`, job `changes`, `emit()` adds `{"name":"ios","os":"macos-26"}` to `mobile_heads` on `workflow_dispatch`; the job `mobile-heads` builds it from that matrix; `gate` needs the job. Manual runs have one concurrency group per branch and cancel nothing, so a waiting Mac also holds the next one.
- Verified: `scripts/ci-proof.py` takes the newest finished run on master as the base of the next push and refuses it when it is not green, so a failed iOS leg makes later pushes run everything.
- Verified: in run 52834253046 the iOS job waited 10 min 4 s for a Mac and worked 2 min 51 s.
- Verified: `packages.yml`, `images.yml` and `release.sh` know nothing about iOS. That stays.
- Verified: the pair that builds is workload set 10.0.401 (iOS 26.5) with Xcode 26.6 on `macos-26`. The comment above the present step says why both are pinned.
- Verified: `Info.plist` has no `UILaunchScreen`. No workflow has ever started the app.
- Verified: guards that name the leg: `CiChangeFlagTests.AndroidIsCompiledOnce` and `EveryOtherRunRunsEverything`, `CiPushProofTests` (`mobile_heads`), `CiAnalyzerRunTests` (looks for `dotnet build app/Nx.iOS/` in `ci.yml`). `TheOtherWorkflowsKeepTheirAnalyzers` and `GlobalJsonTests` read every workflow and cover a new file at once.
- Verified: GitHub shows "Run workflow" only for a file that is on the default branch.
- Suspected: whether the simulator build starts at all with the interpreter and no trimming. Find that out first; the rest depends on it.
- Not known: how long GitHub keeps a job waiting for one of its own Macs. `timeout-minutes` limits running, not waiting.

## Tasks

1. **`ios.yml`, name "iOS app".** Triggers: `workflow_dispatch` with the input `brand` (default `sto`), and one weekly `schedule` at `23 20 * * 6`, brand `sto`, so that the head cannot break unnoticed. Never `push`, `pull_request`, `release`, `workflow_call` or `workflow_run`; the file says so in its head, and says that it keeps its name because Apple's build number will be the count of its runs. `run-name` shows the brand. Concurrency group per ref; a newer run replaces an older one. `permissions: contents: read`, no secret and no environment.
2. **Two jobs.** `plan` on `ubuntu-latest`, 5 minutes: refuses an unknown brand before a Mac is asked for, and writes to the run's summary in Vietnamese: "Máy Mac có thể phải chờ lâu. Không workflow nào khác chờ bước này, bạn có thể đóng trang." Then `check` on `macos-26`, 45 minutes: the pinned Xcode and workload, the build with the same switches as today, the start in a simulator, the pictures as an artifact kept 7 days. The two pinned values stand together at the top of the file.
3. **`scripts/ios.sh`** holds the logic, so that anybody with a Mac can run the same steps: `plan` and `simulator <out>`. `simulator` picks an available iPhone from `xcrun simctl list --json`, never by a fixed name; boots, installs and starts the app; fails when the process is gone after 30 seconds or a new crash report exists, and prints the end of that report; saves a picture of the first screen in light and in dark. No sign-in. `ios.test.sh` tests what needs no Mac, with a fake `xcrun`: the choice of the phone, the refusal of a brand, a dead process. It runs in CI where `release.test.sh` runs.
4. **Take iOS out of `ci.yml`.** `mobile-heads` becomes a plain job for Android on `ubuntu-latest`, without a matrix; the output `mobile_heads` goes. The gate keeps the job. `ios.yml`, `ios.sh` and `ios.test.sh` run no side's tests: extend the rule `neither_re`, with rows in `CiChangeFlagTests`.
5. **Launch screen.** Add `UILaunchScreen` to `Info.plist`, so that new iPhones do not show the app between black bands. The picture of the first screen shows it.
6. **Guards.** Update the three classes above without weakening them; the analyzer test looks for the iOS build in `ios.yml`. New `IosWorkflowTests` over all workflows: no other workflow names a macOS runner; `ios.yml` has no trigger but the two; no workflow calls or starts it; every job in it has `timeout-minutes`.
7. **Guide `docs/deploy/ios.md`** in plain Vietnamese for the owner: how to start the workflow, what to expect while it waits and that Cancel is safe then, where the pictures are, how to run the script on a Mac of one's own, that this build runs only in a simulator, and what real iPhones need: Apple Developer Program at 99 USD a year, an App ID equal to `BrandApplicationId` with push notifications, a distribution certificate, an App Store Connect profile and API key, and an answer to Apple's encryption questions. Link it from `README.md` and `packages.md`. Update the two skills.
8. **Prove it once on a Mac.** The new file cannot be started by hand before it is merged. Add a temporary `push` trigger for your own branch, let it run, look at the pictures, then remove the trigger in a commit before you report. Name the run in the PR. If no Mac comes within two hours, remove the trigger, say so in the PR and report it as not proven; do not wait longer.

## Constraints

- If the app builds and does not start, find the cause from the crash report. A repair inside `app/Nx.iOS/` belongs here; anything else is a blocker issue with the report's text. Never make the start check softer to get green.
- The plausible wrong result is a workflow that is separate in its file but still waited for: by the gate, by the daily report, by `ci-proof.py` or by a release. None of them may read it.
- No self-hosted runner: the repository is public, and a stranger's pull request could run on that machine.
- No `.ipa` and no unsigned file for download: no iPhone would accept it. Nothing about iOS goes on the release page.
- No third-party action beyond those already used.
- Stay strictly inside `Declared paths`; an edit outside them is a blocker issue.

## Definition of done

- [ ] No workflow but `ios.yml` contains a macOS runner; `IosWorkflowTests` proves it and fails when the leg is put back into `ci.yml`.
- [ ] A manual run of `ci.yml` needs no Mac: the flag test for `workflow_dispatch` shows it.
- [ ] `ios.yml` ran on a Mac and the app was still running after 30 seconds, with the run and both pictures named in the PR, or the PR says plainly that no Mac came.
- [ ] The temporary trigger is gone.
- [ ] `bash scripts/ios.test.sh` passes, and fails when the check for a dead process is removed.
- [ ] Every Verification command ends with 0 warnings and 0 errors.

## Verification

```bash
bash scripts/ios.test.sh
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
```

## Out of scope

- Signing, TestFlight, the privacy file and the push entitlement: a later prompt, when the Apple account exists.
- Xcode 27, iPad.
