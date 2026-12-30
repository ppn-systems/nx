# 721 — A 32-bit Windows edition that starts, installs and updates itself

> **Type:** feat
> **Scope:** `app/desktop`, `installer`, `updates`, release scripts, CI
> **Depends on:** none. **722 waits for this prompt.** 720, in parallel, also edits `ci.yml` and the `deploy-and-ci` skill.
> **Declared paths:**
> - `app/Nx.Desktop/`, `app/Nx.Shell/Updates/`, `ui/Nx.UI.Core/Updates/`
> - `installer/Nx.Install/`
> - `scripts/release.sh`, `scripts/release.test.sh`, `scripts/test-windows-installer.ps1`, new files `scripts/*windows*`
> - `.github/workflows/ci.yml` (change flag and the job `windows-installer`), `.github/workflows/packages.yml` (job `windows`), `.github/release-drafter.yml` (section Downloads)
> - `tests/app/Nx.UI.Tests/Updates/`, `tests/architecture/Nx.Architecture.Tests/`
> - `docs/deploy/packages.md`, `brands/README.md`, `.agents/skills/deploy-and-ci/SKILL.md`

## Context

Some machines cannot run the Windows app; the owner suspects an old or 32-bit Windows, but nobody has seen the error. Everything released is x64, so no 32-bit Windows can run it. This prompt adds a 32-bit (`win-x86`) edition; 722 adds the one download that picks the edition, and the message for a Windows that is too old. D6 requires Native AOT of server and satellites only; its ban on reflection serializers still applies.

**The floor for both editions is Windows 10 1607 (build 14393)**, the oldest client .NET 10 lists.

The proof is the job `windows-installer` on the PR. `packages.yml` never runs on a PR (owner), so what it does for Windows must be a script that `ci.yml` runs too.

## Findings

Verified on `master` at dc4c975b, in the released v0.1.1 files, or by an experiment on Linux:

- `packages.yml` publishes with `-r win-x64` only; CI never publishes `Nx.Desktop`. `release.sh` names the Windows files in `app_files` and in the `TARGETS` of `publish_manifests`.
- **A 32-bit Windows would be given the x64 file:** `ReleaseDecision.SelectWindowsArtifact` and `GitHubReleasesApiCatalog.ParseAvailableReleases` treat everything but Arm64 as x64. Callers, also `DesktopAppUpdateService` and `ManifestReleaseCatalog`, pass `RuntimeInformation.OSArchitecture`.
- **Native AOT for x86 is unsafe today:** dotnet/runtime#138481 (a crash during GC in interface dispatch) is fixed only in `main` (PR #138485, 2026-12-13), not in v10.0.16 or `release/10.0`. CoreCLR on x86 does not use that code.
- A sample with our client packages published as in Decided 1: 61 MB, one warning, IL2104 from `Nalix.Codec`, which stops a publish here. A sample installer as **one file**: 18 MB.
- The installer must stay one file: it copies itself (`Relocate`, `KeepOwnImage`). Its `LinkerArg` `/DEPENDENTLOADFLAG` works only for Native AOT.
- **CoreCLR loads libraries named in the environment before `Main` runs.** In a trimmed one-file sample `CORECLR_PROFILER_PATH` (with `CORECLR_ENABLE_PROFILING=1` and `CORECLR_PROFILER`) and `DOTNET_GCPath` both did it.
- `WindowsUninstallRegistry` uses one key name for every edition, and an update runs the same `MachineInstaller.RunAsync` as an install. A 32-bit process on 64-bit Windows sees its own registry view and `Program Files (x86)`.
- The signing step of `packages.yml` lies between publish and pack, because zip and MSI hold the signed files.

Documented: .NET 10 supports x86 on Windows 11 and on Windows 10 Enterprise/IoT 1607, 1809, 21H2 (`supported-os.md`, 2026-09-28); consumer 22H2 is not named. Avalonia gives x86 its lowest tier (docs.avaloniaui.net, 2026-10-01); one user of a 32-bit tablet saw no text (Avalonia #14864). On a 32-bit Windows a request for the 64-bit registry view returns the 32-bit one (`RegistryView`, read 2026-12-30).

Suspected, for CI to decide: no further trim warnings; Nalix encryption and the local database work in a 32-bit process.

## Decided

1. **`win-x86` is CoreCLR**: self-contained, trimmed, ReadyToRun; the installer also as one file. `win-x64` stays Native AOT with unchanged output. The projects decide this from the runtime identifier; a comment names the runtime issue.
2. **One selection rule, in `ui/Nx.UI.Core/Updates`, used by app and installer:** a 32-bit process takes `win-x86` and nothing else; every other process keeps today's rule. Without `win-x86` nothing is offered (app) or "no package" is said (installer).
3. **Files:** `<App>-<version>-windows-x86.zip` and `<App>-<version>-windows-x86-Install.exe`, keys `win-x86` and `win-x86-install`. Existing names and keys stay: installed apps read them. No x86 MSI: 722.
4. **Never two editions on one machine.** An installer refuses when the other registry view holds the entry and its own view does not. **The check runs only on a 64-bit Windows**: a 32-bit one has a single view, where the entry found is the installer's own, and every update would be refused. The rule is a pure function that takes `is64BitOperatingSystem`. The refusal is a message instead of the window, after which the process ends (silent: stderr and the failure code): uninstall the other edition, then open the downloaded setup file again. Uninstall is never refused.
5. **A trim warning is understood before it is silenced**: keep what we use of `Nalix.Codec`, and suppress only that warning of that assembly, in the x86 publish, with the reason.
6. **Two script phases, signing between them:** *publish and check*, then *pack*. `packages.yml` signs the app and the installer after the first; *pack* copies those files into zip and MSI and never builds; the MSI is signed last.

**Open for the owner, not for you:** another program of the user could set the variables above, and its library would probably run as administrator once the user approves our prompt. Measure the loading (task 5) and open a `blocked` issue with the choice: accept this for the 32-bit edition, or hold it until something native clears the variables first. Finish everything else; the PR is not merged before the answer. Never claim the protection of the x64 installer for it.

## Tasks

1. The x86 publish of both projects, and the two phases, called by `packages.yml` and `windows-installer`.
2. The selection rule and the refusal, with unit tests.
3. `release.sh` and its test: x86 files on the release and in the manifest, also when the apps are built in two runs.
4. **An import check** (`scripts/check-windows-imports.*`) over every `.exe` and `.dll` of the finished folders, both architectures: the file has the architecture of its folder, and its imports, delayed imports and P/Invokes (x86, before the installer is bundled) exist in build 14393. Source: the `SupportedOSPlatform` data of the NuGet package `Microsoft.Windows.SDK.Win32Metadata`, pinned by version and digest. In a sample hundreds of names were not in it, so:
   - skipped: `QCall`, and modules in the folder or linked into the runtime;
   - accepted as a set: `api-ms-win-crt-*` and `ucrtbase`, part of Windows 10;
   - printed only: a function the metadata knows without a platform;
   - **failing, unless an exceptions list gives the reason:** newer than the floor, a Windows function the metadata lacks (some of `ntdll`), and any other module. Expected: `SetProcessDpiAwarenessContext` (15063) in Avalonia;
   - self-proof: with the floor at 6.1 it reports `WaitOnAddress` and `SetDefaultDllDirectories`.
5. In `windows-installer`, on the PR:
   - **The real x86 app runs as a 32-bit process** (`IsWow64Process`): the first screen has a window after 15 s, and with `--showcase` the picture is a drawn interface, not a nearly one-coloured area. Keep the pictures; log private bytes. The x64 app starts the same way.
   - **Tests in a 32-bit test host**, proved by `IsWow64Process` on it: `WireHelloWebSocketIntegrationTests` of `Nx.Host.Tests` (key exchange, encryption, a request with its reply; `Nx.Socket.Tests` completes no handshake) and the `LocalStore` tests of `Nx.UI.Tests` (SQLite). A `scripts/*windows*` script runs them and fails when none ran: `CiTestShardTests` forbids `--filter` in `ci.yml`, and its comment that this job runs no test project changes. The job must fetch an x86 .NET; the setup action brings x64 only.
   - `test-windows-installer.ps1` also installs, updates from a staged zip and uninstalls the x86 edition silently, from a channel that offers both, and opens its window once for a picture. With no `win-x86` in the channel it fails and installs nothing.
   - The installer in the zip and the one the MSI places are byte-identical to the file handed to *pack*.
   - With `bcrypt.dll`, `version.dll` and `iphlpapi.dll` stand-ins beside it, the x86 installer loads no module from its own folder.
   - With the variables of the CoreCLR finding pointing at a stand-in library, log for each installer whether it is loaded. x64 must not load it; x86 is recorded.
   - **An installed copy keeps updating:** the released `STO-0.1.1-Install.exe` (v0.1.1 has the brand `sto` only; pinned digest, fetched before the script redirects github.com) reads an `sto` manifest with the new keys and installs the x64 zip.
6. The change flag `installer` also covers `app/Nx.Desktop/`, `app/Nx.Shell/Platform/`, `ui/Nx.UI.Core/Platform/`, `global.json`, `packages.yml` and the new scripts. Add no CI job; a higher time limit for this one is allowed.
7. `docs/deploy/packages.md` (Vietnamese) and the release text: which file is for a 32-bit Windows, the floor, that a failed 32-bit build holds back the whole release, and "Not shown by any test". Correct the skill.

## Constraints

- A publish that succeeds is not evidence; neither is anything run in an x64 process.
- Do not switch off trimming, analyzers or `TreatWarningsAsErrors` for a project to pass.
- If the x86 app does not start, a 32-bit test fails, or a stand-in beside the installer is loaded: `blocked`, with the log. Do not turn to AOT or skip the test.
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue, not an ad-hoc change.

## Definition of done

- [ ] `ReleaseDecisionTests` and `InstallerRulesTests`: an x86 process gets `win-x86`; without it `null` or no package, never `win-x64`; the x64 and Arm64 cases pass unchanged.
- [ ] `InstallerRulesTests`: each edition refuses beside the other. **A 32-bit Windows whose one entry is seen in both views is not refused**; neither is uninstall.
- [ ] `scripts/release.test.sh` passes, with `win-x86` and `win-x86-install` in the manifest of both brands.
- [ ] `CiChangeFlagTests` has rows for the new paths.
- [ ] `windows-installer` on the PR is green; its log shows every item of tasks 4 and 5. The PR body links the run and names sizes, private bytes and the owner's issue.
- [ ] The installer script asserts 32-bit files under `Program Files (x86)`, x64 files under `Program Files`.
- [ ] Only signing and the upload exist solely in `packages.yml`.
- [ ] Every Verification command ends with 0 warnings and 0 errors.

## Verification

```bash
dotnet build tests/app/Nx.UI.Tests/Nx.UI.Tests.csproj -c Release
dotnet test tests/app/Nx.UI.Tests/Nx.UI.Tests.csproj -c Release --no-build --verbosity minimal
dotnet publish app/Nx.Desktop/Nx.Desktop.csproj -c Release -r win-x86
dotnet publish installer/Nx.Install/Nx.Install.csproj -c Release -r win-x86
bash scripts/release.test.sh
dotnet build tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --no-build --verbosity minimal
```

The x86 publish works on Linux; the x64 one does not.

## Not shown by any test

State in the PR and the document:

- The runner is a 64-bit Windows Server without an administrator prompt: drivers, the 2 GB address space, fonts and the single registry view of a 32-bit Windows are not tested, nor what an approved prompt passes on.
- The import check does not show that the app works on 1607, nor what Skia or ANGLE look up at run time.
- So before the edition is announced, a person tries it on a real 32-bit Windows 10: text is visible, sign-in works, an image opens, a restart keeps the member signed in, **and an update installs**.

## Out of scope

- The MSI and the message for an old Windows (722); signing certificates; `win-arm64` (Windows 11 on ARM runs x64).
- Release v0.1.1 has no `sto-latest.json`, so installed apps are offered nothing. Only the owner repairs that, by running **Apps** with `prerelease` unticked.
