# 722 — One Windows download that picks the edition, and a clear message for a Windows that is too old

> **Type:** feat
> **Scope:** `installer`, release scripts, CI
> **Depends on:** 721, merged as 9739554f (the 32-bit edition, its two script phases, the floor of build 14393). Follows: 723, which changes the same installer. In parallel: portal and app prompts that touch none of your paths but `tests/architecture/`.
> **Declared paths:**
> - `installer/`
> - `app/Nx.Shell/Updates/`, `ui/Nx.UI.Core/Updates/`
> - `scripts/build-windows-msi.ps1`, `scripts/test-windows-installer.ps1`, `scripts/release.sh`, `scripts/release.test.sh`, `scripts/*windows*`
> - `.github/workflows/packages.yml` (job `windows`), `.github/workflows/ci.yml` (job `windows-installer`), `.github/release-drafter.yml` (section Downloads)
> - `tests/app/Nx.UI.Tests/Updates/`, `tests/architecture/Nx.Architecture.Tests/`
> - `docs/deploy/packages.md`, `.agents/skills/deploy-and-ci/SKILL.md`

## Context

After 721 there are two Windows editions, and an ordinary user does not know which one the machine needs. This prompt makes one MSI that takes the right one, and says in Vietnamese why a machine cannot be supported. Today such a machine shows a Windows error in system words, or our setup window fails after the MSI has reported success.

The cut: 721 makes the 32-bit edition exist and update itself; 722 changes only how people get it.

## Findings

Verified on `master` at dc4c975b and in the released files:

- `scripts/build-windows-msi.ps1` builds with `-arch x64`; `Package.wxs` places one file, `<Brand>-Install.exe`, in `<Brand> Setup` under Program Files, writes its `ProductCode` below `HKLM\Software\PPNSystems\<slug>\Setup`, and opens the installer from Finish. The only launch condition is the downgrade check.
- The released MSI is marked `x64`; Windows Installer refuses it on a 32-bit Windows before any text of ours.
- `SetupWindow` calls `GetDpiForSystem`, `AdjustWindowRectExForDpi` and `GetDpiForWindow` without a fallback; they exist from Windows 10 1607. Without them the released installer shows (under Wine) "Unable to find an entry point named GetDpiForSystem".
- Both x64 programs need the Universal C Runtime, part of Windows from Windows 10. On Windows 7 or 8.1 without that update none of our code runs, so **only the MSI can speak there**.
- `MachineInstaller.EarlierMsiProducts` uninstalls every product of the UpgradeCode except the one `WindowsMsiProducts.GetSetupProductCode` returns. That method reads one registry view.
- `InstallLocations.SetupDirectory`, `StartupRoute`, `Program.RunWindow` and `DesktopAppUpdateService.FindInstalledSetup` expect `<Brand> Setup` in the Program Files of their own process.
- `MachineInstaller.Uninstall` removes **every** product of the UpgradeCode and the setup folder. For the 32-bit edition that folder is `Program Files (x86)\<Brand> Setup`, where the MSI of this prompt puts its installer.
- `release.sh publish` replaces only files of the same name on an existing release and leaves its text as it is.
- No client reads the manifest key `win-x64-msi`.

What 721 left you, read at 9739554f:

- `pack-windows.ps1` runs once for each architecture. For x64 it writes `-Install.exe` and calls `build-windows-msi.ps1`; for x86 it writes `<OutDir>\for-msi\<Name>-<version>-windows-x86-setup.exe`. Nothing yet puts that file into a package.
- `ElevationTarget.Choose` decides which installer gets administrator rights. A 32-bit one elevates only a file inside `InstallDirectory` or `SetupDirectory`, else ends with `InstallFailure.NeedsMsi`. The x64 copy in the temporary folder falls back to `SetupInstallerPath`, **one** place: with your MSI the file lies in the other Program Files.
- `ReleaseDecision.SelectWindowsArtifact(…, installer: true)` already gives a 32-bit program nothing.
- `release.sh` refuses a file `*-windows-x86-Install.exe` before any upload, and takes `*-Install.exe` of x64.
- `EditionRule.Refuses` is the refusal of the other edition. `test-windows-installer.ps1` has `Test-AdministratorsOnly`, `Test-Refused` and `Invoke-UnzippedUpdate`; it takes the x64 `-Install.exe` from the release folder, which ends with this prompt.

Documented (Microsoft, Windows Installer reference, read 2026-12-30): one package cannot be both 32-bit and 64-bit, and a 32-bit package installs on both. `VersionNT64` is set only on 64-bit Windows, and **for an x86 package it stays undefined on Windows 10 on ARM**, which cannot run x64 programs, and is set from build 21277, which can. So one condition chooses correctly on all of them, and an ARM machine upgraded to Windows 11 changes sides.

Suspected; print the values in the CI log and use what they show:

- `VersionNT` and `WindowsBuild` stop at 603 and 9600 on Windows 10 and later, and so cannot tell 8.1 from 10. `CurrentBuildNumber` below `HKLM\SOFTWARE\Microsoft\Windows NT\CurrentVersion` can.
- A new x86 MSI replaces an installed x64 MSI with the same UpgradeCode.
- Vietnamese text in a launch condition needs code page 65001; 1258 has no single character for letters such as "ộ".

## Decided

1. **One MSI per brand, `<App>-<version>-windows.msi`, built as x86, holding both installers.** `VersionNT64` places the x64 one, its absence the x86 one, under the same file name. It replaces `-windows-x64.msi`; its manifest key is `win-msi`. The UpgradeCode stays.
2. **The floor is build 14393, for install only.** Below it the MSI ends before it changes anything, with this text, both languages:

   > Máy này dùng Windows quá cũ nên không cài được [ProductName]. Cần Windows 10 phiên bản 1607 trở lên. Hãy cập nhật Windows hoặc dùng máy khác.
   >
   > This computer's Windows is too old for [ProductName]. Windows 10 version 1607 or later is needed. Update Windows or use another computer.

   Repair and uninstall of an installed product are never refused.
3. **The installer says the same**, in one language, its window's, before it opens a window or downloads. A silent install writes it to stderr and ends with the failure code. An update from the app shows it and then starts the installed app again, because the app has already closed itself (as in `WindowStartup.SecondAsync`). Uninstall always works.
4. **Floor and wording are fixed:** the build number stands once in the installer code and once in the MSI, and a test compares them. Another floor is the owner's decision.
5. **The x64 installer knows both places:** the setup folder in either Program Files, and the product code in either registry view. The search order in the app is unchanged: the installer beside the app first. `ElevationTarget` looks in both places too. For the 32-bit edition nothing widens: only its own two folders count as protected.
6. **Changing editions takes three steps, and the refusal of 721 names them:** uninstall the installed edition, which also removes the new MSI and its installer; open the downloaded MSI again; install. So the refusing installer ends after its message: were it still open, its file would be deleted at the next restart, after the MSI had put it back. Uninstalling stays complete; do not teach it to spare the MSI.
7. **One MSI also when a version is built again:** after the upload `publish` deletes `<App>-<version>-windows-x64.msi` and `<App>-<version>-Install.exe` of that version from the release, leaves them out of `SHA256SUMS.txt`, and warns when the release's text still names one. It touches no other version.
8. **The MSI is the only Windows file a person downloads (owner, 2026-12-30).** No `-Install.exe`, of either edition, goes on a release, and the manifest has no `win-x64-install` or `win-x86-install`. For the 32-bit edition this is also a matter of safety (issue #948): .NET loads `kernel32.dll` from the installer's folder before our code runs, so it may only stand where administrators alone can write.
   - Installed apps keep updating: `DesktopAppUpdateService`, also in v0.1.1, takes the installer beside the app (the zip brings it), then the one in the setup folder, and downloads one only when both are missing. That download goes away with its code (`TryDownloadSetupExecutableAsync`, the `installer: true` case of `SelectWindowsArtifact`); instead the member reads, in the app's language, that the setup file is missing and to install again from the MSI. If that needs a string outside the declared paths, open a `blocked` issue.
   - The zips stay: installer and app download them. The release text says they are not for people.
   - Silent installation for IT staff: `msiexec /i <file> /qn`, then the placed `<Brand>-Install.exe --install --silent`; the document shows both lines.

Rejected: a starter program in another language (a second toolchain); a WiX bundle (its own entry, cache and uninstall beside ours); 32-bit for everybody (it would move every existing installation).

## Tasks

1. The MSI. Two components for the same target path need different fixed GUIDs, or Windows Installer takes them for one, derived from the brand like the UpgradeCode.
2. The floor in `Nx.Install`, as a pure rule over a version, tested without Windows.
3. Both setup places and registry views in installer and app, tested with the existing doubles.
4. Release script, workflow, release text. The MSI is built once, after both architectures are packed, from the two signed installers; it is signed after that. `win-x64-install` leaves the table of `release.sh`, and a file ending in `-Install.exe` is refused before any upload, whatever its architecture. The text names **one** Windows file, the floor, and that 32-bit and 64-bit both use it.
5. In `windows-installer` on the PR:
   - The MSI places the **x64** installer in `Program Files (x86)\Nx Setup`; that installer installs the app under `Program Files`, **and the MSI product is still there afterwards**; a later MSI replaces it; the silent uninstall removes folder, product and entry.
   - **From the released MSI:** `STO-0.1.1-windows-x64.msi` (the only brand of v0.1.1; pinned digest) and an app installed with it, then the new MSI built for `sto`: one product, the old setup folder and the old 64-bit registry value gone, the app and the member's data untouched, and an update still works.
   - **The 32-bit branch:** a copy of the MSI, changed only so that `VersionNT64` in its conditions reads a property nobody sets, places the 32-bit installer, which starts, and installs the 32-bit edition.
   - **The refusal:** with `CurrentBuildNumber` in the registry view the MSI reads set to 9600, then 10586, and put back in `finally`: the quiet install fails, no file or product appears, and the message window holds exactly the text of Decided 2, both languages, read from the window and kept as a picture. With 14393 the install succeeds.
   - Uninstall works while the value is 9600.
   - **Changing editions:** with the 32-bit edition installed, the new MSI places the x64 installer, which refuses and ends. After the uninstall of the 32-bit edition the same MSI again and its installer give the x64 edition, one product, and nothing scheduled for deletion at the next restart in the setup folder.
   - The setup folder the MSI makes, and every parent below Program Files, gives a non-administrator no right to create or change files; read the access rules with the check 721 added.
   - Both installers inside the MSI are byte-identical to the files handed to *pack*.
6. `docs/deploy/packages.md` in Vietnamese, with a short table for support staff: what the user sees, what it means, what to do. It holds the refusal text, "Windows protected your PC" and Smart App Control (the files are not signed), the setup's network error, and an empty window (start the app with `--drawing=software`). It also says what to ask for: a photo of the error, the `winver` window, the line *System type*. The section of 721 on the 32-bit edition, with the risk the owner accepted on issue #949, stays; correct only what your MSI makes untrue ("the MSI of 722", which file to send to whom).

## Constraints

- **The most likely fault:** the x64 installer takes the new MSI for an earlier product and uninstalls it, because the code is in the other registry view.
- Do not add fallbacks for the DPI calls to reach Windows 8.1: .NET 10 and Avalonia 12 do not support it. It gets the message.
- Do not add a hidden switch to the released MSI or installer for the tests; the tests change a copy or the throwaway machine.
- The rules of 721 stand: a 32-bit process never takes x64.
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue, not an ad-hoc change.

## Definition of done

- [ ] A release of a version holds exactly one `.msi` per brand; `scripts/release.test.sh` pins the manifest keys, with `win-msi` and without `win-x64-msi`, `win-x64-install` and `win-x86-install`, and has the case of an existing release that holds the old MSI and `-Install.exe`: they and their digests are gone, and the warning appears. No release file ends in `.exe`.
- [ ] `MachineInstallerTests`: with the product code only in the 32-bit view, `Uninstall` is not called for that product during an install. The test fails when only one view is read.
- [ ] A test covers builds 9600, 10240, 10586, 14392 (refused) and 14393, 17763, 22631 (accepted); another shows that uninstall is not refused, and that a refused update starts the app again.
- [ ] A test fails when the build number in `Package.wxs` differs from the one in the installer.
- [ ] `DesktopAppUpdateServiceTests`: the setup in the other Program Files is found when none lies beside the app; with none anywhere the update fails with the new message and downloads no program.
- [ ] `windows-installer` on the PR is green, its log shows every item of task 5, and the picture of the refusal is in the artifact. The PR body links the run.
- [ ] Every Verification command ends with 0 warnings and 0 errors.

## Verification

```bash
dotnet build tests/app/Nx.UI.Tests/Nx.UI.Tests.csproj -c Release
dotnet test tests/app/Nx.UI.Tests/Nx.UI.Tests.csproj -c Release --no-build --verbosity minimal
bash scripts/release.test.sh
dotnet build tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --no-build --verbosity minimal
```

## Not shown by any test

State this in the PR and the document:

- The choice on a real 32-bit Windows and on Windows 10 on ARM rests on Microsoft's description of `VersionNT64`; the runner is 64-bit.
- The refusal is shown on a new Windows with a changed number, not on Windows 7 or 8.1. Windows Installer 5.0 is part of Windows 7; older systems show words of their own.
- Someone who starts an earlier `Install.exe` or the zip on Windows 7 or 8.1, or an x64 file on a 32-bit Windows, still sees an error of Windows, because no code of ours runs. The release text therefore names the MSI only.
- Windows 10 on ARM is not promised: .NET does not list it.

## Out of scope

- Lowering the floor, signing certificates, an MSI that holds the whole app for machines without internet.
- The entry `sto-latest.json` missing on v0.1.1 (see 721).
