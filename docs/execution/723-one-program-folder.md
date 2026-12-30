# 723 — Only the app's own folder stays in Program Files

> **Type:** feat
> **Scope:** `installer`, CI
> **Depends on:** 722, merged as `d2e810e2`. In parallel: 726, which changes other parts of `ci.yml` and the same skill; whichever merges second merges `origin/master`.
> **Declared paths:**
> - `installer/`
> - `app/Nx.Shell/Updates/`
> - `scripts/test-windows-installer.ps1`, `scripts/*windows*`
> - `.github/workflows/ci.yml` (only the time limits of the job `windows-installer`, and only when the longer check needs it)
> - `tests/app/Nx.UI.Tests/Updates/`, `tests/architecture/Nx.Architecture.Tests/`
> - `docs/deploy/packages.md`, `.agents/skills/deploy-and-ci/SKILL.md`

## Context

The owner sees three folders in Program Files of a computer with one app: `STO`, `STO.work` and `STO Setup`, and asks for fewer (2026-12-30). After this prompt a finished install or update leaves `STO` alone, without waiting for a restart.

## Findings

Read on `master` at 2ac0370f, and against 722 at `d2e810e2`:

- `STO` is the app, with `<Brand>-Install.exe` beside it (`InstallLocations.InstallerPath`). That copy does updates and the uninstall.
- **`STO Setup`** is where the MSI places the installer. It stays for good: `MachineInstaller.EarlierMsiProducts` spares the product that placed it. Once the app is installed nothing needs it: `DesktopAppUpdateService.FindInstalledSetup` looks beside the app first.
- **`STO.work`** should be gone after every run (`ClearWork`). In an update from the app the running program is the installer beside the app; the swap moves it to `work\old`, a running program cannot be deleted, and so the folder is only marked for deletion at the next restart. `StepOut` does the same in an uninstall. The folder in the owner's picture has the time of the app's folder, which fits; it was not examined.
- `scripts/test-windows-installer.ps1` asserts `no work folder is left` after some runs, not after an update started from the installed copy.
- Since 722 the MSI is a 32-bit package: on 64-bit Windows its folder is in `Program Files (x86)` (`InstallLocations.OtherSetupDirectory`), and an earlier 64-bit MSI left one in `Program Files`. `EarlierMsiProducts` spares the product code of either registry view; `FindInstalledSetup` and `ElevationTarget` look in both folders.
- An installer of v0.1.1 reads one registry view only and may remove the new MSI (said in `docs/deploy/packages.md`). Once the carrier removes itself, that case ends with the first successful run.
- Two notes of the review of 722 (PR #955) were left for this prompt: `scripts/pack-windows-msi.ps1` does not check the exit code of the build it calls, and no test covers a successful apply (setup started, app asked to shut down, `true`) since `AppUpdateViewModelTests` lost its Windows-only block.
- `STO.backup`, `STO.backup.needed` and `STO.lock` exist only during a run, or after one that was interrupted.

Suspected, for CI to show: `msiexec /x /qn` removes product and folder at once when the running installer was moved out before; with the file still there Windows Installer may close our own window or ask for a restart.

## Decided

1. **After a successful install or update the installer removes the MSI product and its setup folder**, in both Program Files folders 722 knows. The MSI is only the carrier. The app's own entry in *Installed apps* stays the one entry, as today.
   - It comes last: after the app is placed, has started where that is tried, and is registered. A failure of this step never fails or undoes the installation; the next successful run does it again.
   - An install that fails or is cancelled leaves the setup folder, so that the member can try again.
   - Before it, the installer beside the app must exist. If it does not, nothing is removed.
2. **A program that still runs is parked outside Program Files**: moved into a new folder with a random name below the Windows folder's `Temp` (known folder, never an environment variable), and that folder marked for deletion at the next restart. Nothing starts a parked file again. When the move is impossible, for example on another volume, today's behaviour remains: the work folder, until the restart. The running image is parked; every other file is deleted at once.
3. **The window outlives its file.** After success the window may still offer actions. Whatever it starts elevated from then on is the installer beside the app, not its own earlier path.
4. The folders of a running installation (`.work`, `.backup`, `.lock`) stay beside the app: the swap needs the same volume and a place only administrators write to. They exist for the length of a run.
5. The app's folder does not move, and no member data is touched.

Rejected: placing the MSI's file inside the app's folder (the swap and Windows Installer would both own one folder); moving everything below one company folder (shortcuts, entries and every installed copy point at today's path).

## Tasks

1. Removal of the carrier, with the existing `IMsiProducts` double.
2. Parking, for the update and the uninstall.
3. The window's elevated starts after success.
4. `windows-installer`, for x64 and once for x86:
   - MSI, then its installer: afterwards Program Files (both) hold no other entry whose name starts with the brand than the app's folder; no product of the UpgradeCode is left; the app's entry is there; the app starts.
   - An update started from the **installed** copy, the way the app starts it: the same check, right after the installer ends, without a restart.
   - A computer in today's state, with `<Brand> Setup` and a leftover `<Brand>.work`: the next update leaves one folder.
   - The same MSI opened again on a computer with the app: it places the installer, the installer opens on the installed app, and the next successful run removes it again.
   - An install that fails keeps the setup folder. The uninstall leaves nothing of the brand in Program Files.
5. The two notes of 722: a failed MSI build makes `pack-windows-msi.ps1` fail by itself; a test that runs on Windows shows a successful apply with an installer beside the app.
6. `docs/deploy/packages.md` (Vietnamese): which folders a member sees and when; that the MSI removes itself after the installation, so software distribution must detect the app by its own entry and not by the MSI's product code.

## Constraints

- The most likely fault: the installation succeeds but the carrier's removal takes the only installer with it, and no update or uninstall works after that. The order in Decided 1 prevents it; a test shows it.
- Nothing that runs elevated starts a program from a folder others can write to. The rule of issue #948 for the 32-bit installer stands.
- Deleting never follows a junction or a symbolic link (`DeleteEntryByEntry`).
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue, not an ad-hoc change.

## Definition of done

- [ ] `MachineInstallerTests`: after a successful install and update every product of the UpgradeCode is uninstalled, after registration; after a failed or cancelled one none is; without an installer beside the app none is; an exception from that step leaves the result a success. Each fails when its rule is reverted.
- [ ] A test shows that a running image is parked and the work folder is gone, and that a failing move falls back to deletion at the restart.
- [ ] A test shows which file the window elevates before and after a success.
- [ ] Both notes of 722 are done, and the apply test ran on Windows (`Client tests`), not skipped.
- [ ] `windows-installer` on the PR is green and its log shows every item of task 4. The PR body links the run.
- [ ] Every Verification command ends with 0 warnings and 0 errors.

## Verification

```bash
dotnet build tests/app/Nx.UI.Tests/Nx.UI.Tests.csproj -c Release
dotnet test tests/app/Nx.UI.Tests/Nx.UI.Tests.csproj -c Release --no-build --verbosity minimal
dotnet build tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --no-build --verbosity minimal
```

## Out of scope

- An MSI that holds the whole app; the per-user data folder; signing.
