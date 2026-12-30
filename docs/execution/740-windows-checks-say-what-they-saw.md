# 740 — Two Windows checks that fail by chance

> **Type:** fix
> **Scope:** Windows scripts of the installer job, `installer/Nx.Install` only if a real fault is found
> **Depends on:** nothing. In parallel: 729 and 733; neither touches these files. 727 (CI rules) comes after this.
> **Declared paths:**
> - `scripts/windows-common.ps1`, `scripts/publish-windows.ps1`, `scripts/test-windows-installer.ps1`, `scripts/test-windows-loading.ps1`
> - `installer/Nx.Install/Infrastructure/Storage/`, `tests/installer/` (only for task 2, when the installer itself is at fault)
> - `docs/deploy/packages.md`, only if it says something this makes wrong

## Context

The job `Windows installer` turned `master` red twice, each time on another check and without any change that explains it. Prompt 727 will let a failing daily run open an issue, so a check that fails by chance would open false ones. The same checks guard real things: that the 32-bit app starts, and that an uninstall leaves nothing.

## Findings

- **Start.** [Job 163415988536](https://github.com/ppn-systems/nx/actions/runs/52794404967/job/163415988536) (`8f011aa1`): `FAILED: …\x86\app\Nx.exe  shows a window after 15 seconds`. It was the **first** start of the x86 app right after it was published; the x64 app passed five times before it. `Test-AppStart` (`scripts/windows-common.ps1`) looks once, after exactly 15 seconds, so nothing says whether the window came at 16 seconds or never. x86 is CoreCLR, trimmed and ReadyToRun (`app/Nx.Desktop/Windows.x86.targets`), x64 is Native AOT, so a slower first start is expected; how slow is not known. **Not known** either: whether the app hung.
- **Uninstall.** Issue 967: `the x86 edition is gone` failed once. The check joins the folder and the registry entry and names neither. `DirectorySwapper.Delete` gives up after about 1.2 seconds and hands what is held to the next restart, so probably something still held a file of the update applied just before. Not proved.
- In `Test-AppStart` with `-PictureOptional`, a failure while taking the picture becomes a warning even when the app has ended by itself.

## Decided

1. `Test-AppStart` looks every half second for up to 60 seconds and prints when the window came. More than 15 seconds is a warning in the log, not a failure. No window after 60 seconds, or an app that ends by itself, fails.
2. When it fails, it prints what is known: whether the process answers, its processor time, its threads and modules count, the titles of windows on the screen, the last lines of the app's `faults.log` of the runner, and a picture of the whole screen among the pictures of the job. The runner's data is invented, so this shows nobody's data.
3. An app that has ended is never only a warning.
4. The uninstall check says which half failed, what is left, which process holds it where Windows tells it, and whether it is listed for deletion at the restart (`PendingFileRenameOperations`). A leftover that is listed for the restart passes with a warning; anything else fails. **The same rule for every "is gone" check of the script after an uninstall.** The registry entry must be gone in any case.
5. Nothing else is made softer, and no check is run again to get green.

## Tasks

1. The two checks above. Close issue 967.
2. If the evidence shows that the installer itself leaves its own process or handle open, repair that instead of accepting the leftover, and say how it was found.
3. Prove each new branch of the scripts: a program that opens no window, one that ends by itself, one that shows its window late, a file held open during an uninstall and one that stays without being listed. Small stand-in programs or script steps in the job are enough; say what ran where.
4. State in the PR the measured time to the first window for x64 and x86, first and second start, from three runs of the job. If x86 needs more than 10 seconds at the second start, open an issue with the numbers: a real 32-bit computer would be slower still.

## Constraints

- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue, not an ad-hoc change.
- The job must not become longer by more than a minute when all is well.
- No real server address, no data of a person in a log or picture.

## Definition of done

- [ ] The job is green in three attempts on the final head; running it again for this measurement is approved.
- [ ] Each failing case of task 3 fails with a message that names the cause.
- [ ] The PR closes 967 and states the start times.

## Verification

The scripts run only on Windows: the job `Windows installer` of the pull request is the verification. Locally check that each script parses, if PowerShell is there, and run:

```bash
dotnet build tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --no-build --verbosity minimal
```

## Out of scope

- How the app draws (731), the edition of 32 bits itself, CI rules (727).
