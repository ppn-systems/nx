# 683 — The Windows installer, rewritten

- **Type:** feat(installer)
- **Scope:** the MSI, `<Brand>-Install.exe`, how the desktop app starts an update, the packaging job, a Windows check in CI
- **Depends on:** nothing to start. PR #905 (prompt 682) changes `ci.yml`: leave `ci.yml` for last and merge `origin/master` after the coordinator says 682 is in.
- **Declared paths:** `installer/**`, `scripts/build-windows-msi.ps1`, a new `scripts/test-windows-installer.ps1`, `.github/workflows/packages.yml` (job `windows` only), `.github/workflows/ci.yml`, `app/Nx.Shell/Updates/**`, `ui/Nx.UI.Core/Branding/**` and `ui/Nx.UI.Core` release catalogue files if the check below needs them, `brands/Brand.targets`, `tests/app/Nx.UI.Tests/Updates/**`, `tests/architecture/Nx.Architecture.Tests/**` (lists that name the installer), `docs/deploy/packages.md`, `.agents/skills/deploy-and-ci/**` (only if a sentence becomes wrong)

## Request of the owner

"Research and rewrite the MSI installer; the terms in English only are enough. The install app must be able to do what the one in carbon does. Install into Program Files, no AppData. The version can be chosen, and so on."

## The model: carbon

`https://github.com/ppn-systems/carbon` (public, same owner; its code may be taken over). Clone it outside this repository. Read `docs/adr/ADR-207-windows-bootstrapper-installer-and-eula.md`, `tools/installer/README.md`, `tools/installer/msi/`, `tools/installer/Carbon.Installer/` and `tests/tools/Carbon.Installer.Tests/`.

What it does well, and Nx does not yet:

- A small MSI shows welcome, licence, ready, progress, finish; Finish opens the setup window. The app's files are not in the MSI, so the MSI and the self-updater never fight over the same files, and the version is chosen in the window.
- One setup window with steps (language, version and options, installing, finish) that paints itself: sharp at every scale, light and dark, keyboard usable. Cancel while installing asks first and rolls back.
- An uninstaller with its own window that runs from `%TEMP%`, so the folder really disappears.

Where Nx differs from carbon on purpose: **carbon installs per user into `%LocalAppData%`; Nx installs into Program Files.** That changes the process model, see below.

## Findings in Nx (master d9515941)

- `installer/msi/Package.wxs` packs the whole app. The self-updater then replaces files that Windows Installer owns.
- `scripts/build-windows-msi.ps1:132` joins the Vietnamese and the English terms.
- `InstallLayoutPolicy.GetDefaultInstallDirectory` is `%LocalAppData%\Programs\<AssemblyName>`; the version window also offers a folder and a scope.
- Elevation restarts the whole program with `runas`, and the elevated process then starts the app, writes `HKCU` and the user's shortcuts. The app therefore starts as administrator, and on a computer where somebody else's administrator account is typed in, all of it lands in the wrong user's profile.
- `ApplyStagedUpdateUseCase` extracts `--staged-zip` from a folder the user can write to, without checking it again. Once the target is Program Files, any program of the user could swap the file between the download and the administrator prompt.
- `DesktopAppUpdateService` downloads into `%LocalAppData%\Programs\<AssemblyName>\.staging`.

## Decided

1. **One place.** `%ProgramFiles%\<AssemblyName>`, always. No folder and no scope to choose, and no `--install-dir` or `--machine-scope` on the command line; tests get the folder through the constructor. The member's data stays in `%LocalAppData%\<Company>\<Product>` and is not an install location.
2. **Two processes.** The window always runs as the signed-in user (`asInvoker`). For the work in Program Files it starts the same executable elevated as a worker without a window. The worker reports progress to the window (for example a named pipe whose name the window makes up), takes a cancel from it, and its exit code is the result. The window's process does what belongs to the user: starting the app afterwards, the start-with-Windows entry, removing an earlier per-user install. If the window itself was started elevated, the app is still started unelevated (through the shell). A refused administrator prompt returns to the options step with one short sentence.
3. **The worker trusts nothing a user can write.** It takes a version, not a file it must believe. The archive is copied to, or downloaded into, a folder only administrators can write to, and only that copy is checked against the digest of the release catalogue (and its signature where a key is set) and extracted. This holds for an install and for `--apply-staged`; a staged archive that does not match is refused, with a test. Load system libraries from System32 only.
4. **The MSI is small** (`Scope="perMachine"`): licence, then `<Brand>-Install.exe`, then Finish opens the setup window. It keeps the UpgradeCode, so it replaces the earlier full MSI. It has no entry of its own in Installed apps. Its copy of the installer lies in a folder that the swap of the app's folder never touches, and an upgrade to the same or a newer version never ends without the file (Windows Installer decides what to copy before it removes the old product). Uninstalling the app removes the MSI product too.
5. **An earlier install goes away.** After a successful install: the per-user folder `%LocalAppData%\Programs\<AssemblyName>`, its `HKCU` uninstall entry and its shortcuts are removed, and a start-with-Windows entry points to the new place. An earlier full MSI of the same UpgradeCode is uninstalled by the worker before the files are placed, after the download was checked. The member's data and sign-in stay. An update started by an app in the per-user folder ends in Program Files.
6. **The window.** Take carbon's steps and painting, in the layers Nx has (Domain, Application, Infrastructure, Presentation). Colours come from the brand (`ThemeColorHex`) and Windows light or dark; name and icon from the brand. Vietnamese and English; the language of Windows is preselected.
   - Version step: every published Windows version, newest stable one preselected, prereleases marked `Thử nghiệm`, the installed one marked `Đang dùng`, a reload button, one line with the fixed folder, two check boxes for the shortcuts. For a version older than the newest one line: `Bản cũ có thể không kết nối được máy chủ.` / `An older version may not connect to the server.`
   - One line under the options links to the terms: opening the window without the MSI must not skip them. The English text is embedded and opened in a window or a text file; no web address is invented.
   - Installing: stage, percentage, size and speed, retry, cancel with rollback.
   - Finish: check box that opens the app.
   - Texts are short and hold no parentheses.
7. **Uninstall window**: confirms, says that the data on this computer stays, and offers a check box, off by default, that deletes the signed-in user's data as well (done by the window's process, for that user only). Runs from `%TEMP%`, removes the folder, shortcuts, entries and the MSI product.
8. **Terms: English only.** Delete `terms-and-privacy.vi.txt` and the code for it. Correct the paths in the English text. Write the licence as readable rich text: headings, paragraphs that wrap by themselves, no lines of `====`.
9. **Silent use** stays for administrators: `<Brand>-Install.exe --install --silent [--version x]` and `--uninstall --silent`, from an elevated prompt. A quiet run of the MSI alone only places the installer; `docs/deploy/packages.md` says so.
10. **The app's update** keeps its flow. It stages under the member's data folder, not under `Programs`, and cleans up. File names on the release and artifact names in the manifest stay as they are.
11. Brands `nx` and every folder in `brands/` work the same.

No compatibility with old command lines beyond point 5: an installed older version starts `<old installer> --apply-staged --install-dir … --staged-zip … --wait-pid … --version …` with its **own** old executable, so nothing of the new one has to read them.

## Checked on a real Windows

Add `scripts/test-windows-installer.ps1` and a CI job on `windows-latest`, running only when `installer/`, that script, the MSI script, `app/Nx.Shell/Updates/` or the brand files change, and required by the gate then. It builds the installer (Native AOT) and the MSI, then:

- installs the MSI quietly, checks the installer file; installs the MSI again and with a higher version: the file is still there;
- installs the app silently from a local release catalogue served by the script (small stand-in archive, no network; the product must not gain a back door for it — a build-time property like the brand's release address is fine);
- checks files, `HKLM` entry, shortcuts; applies a staged update; refuses a staged archive that was changed; removes a prepared per-user install; uninstalls: folder, entries, shortcuts and MSI product gone, a file in the data folder still there;
- opens the window and walks its steps by keyboard, light and dark, and keeps a picture of every step as an artifact.

Runners are administrators without a prompt, so the prompt itself is **not** covered. Say so in the PR.

## Definition of done

- Everything under Decided, with unit tests for the rules that do not need Windows and the script for the rest. Tests of the old window, scope and folder choice are deleted, not adapted.
- The packaging job builds the new MSI and uses no step that the MSI no longer needs. It is not triggered by you.
- PR comment with pictures of every step (light, dark, both languages for one step, the MSI's licence page if it can be taken, uninstall window), commit-pinned raw addresses, one per line.
- `docs/deploy/packages.md` describes the new behaviour in Vietnamese, short.
- Architecture tests, `Updates` tests of `Nx.UI.Tests`, and the new CI job are green.

## Verification

```bash
dotnet build installer/Nx.Install/Nx.Install.csproj -c Release
dotnet test tests/app/Nx.UI.Tests/Nx.UI.Tests.csproj -c Release --filter "FullyQualifiedName~Updates"
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release
```
