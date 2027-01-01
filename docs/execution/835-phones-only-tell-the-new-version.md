# 835 — Phones only tell that a new version is out

> **Type:** feat
> **Scope:** `ui`, `app`
> **Depends on:** 830 merged (same files). Runs beside 828, 831 and 833.
> **Declared paths:**
> - `ui/Nx.UI.Core/Updates/**`
> - `ui/Nx.UI.ViewModels/Settings/AppUpdateViewModel.cs`, `ui/Nx.UI.ViewModels/Shell/AppShellViewModel*.cs`
> - `ui/Nx.UI.Core/Resources/Strings*.resx`, `ui/Nx.UI.Core/**/LocalizationService*.cs`
> - `ui/Nx.UI.Components/Views/Settings/GeneralSettingsView.axaml`, `ui/Nx.UI.Components/Views/Settings/GeneralSettingsView.axaml.cs`, `ui/Nx.UI.Components/Views/Shell/AppShellView.axaml`
> - `app/Nx.Shell/Updates/**`, `app/Nx.Android/Updates/**`, `app/Nx.Android/AndroidApplication.cs`, `app/Nx.iOS/AppDelegate.cs`
> - `tests/app/Nx.UI.Tests/**`, `tests/architecture/Nx.Architecture.Tests/DeadCode/DeadMemberAllowList.cs`
> - `docs/deploy/packages.md`, `.agents/skills/avalonia-client/SKILL.md`

**Skills:** `avalonia-client`, `testing`, `csharp-conventions`.

## Context

Owner decision: on Android and iOS the app says which new version is out, and nothing else: no link, no download, no button that leads anywhere. Members update by themselves. Windows keeps its own update.

## Findings

- Verified: on Android the banner and Settings have a button that opens the APK's address in the browser (`AndroidAppUpdateService`, `IsOpenDownloadVisible`). iOS has no service, so `ShellApplication` takes `NullAppUpdateService`, and an iPhone is never told.
- Verified: `ReleaseDecision.Evaluate` offers a release only when the manifest has an artifact for the device. The manifest has none for iOS.
- Verified: the button "release notes" in Settings opens a page on the web for an offered release.
- Verified: the same manifest and version number serve every platform.

## Tasks

1. One service for both phones over `ManifestUpdateService`, in `Nx.UI.Core/Updates` or `Nx.Shell/Updates`, takes the place of `AndroidAppUpdateService`; both heads set `AppUpdateHost.Service`. A release is announced when its version is higher than the app's; no artifact is needed. It has nothing to download and nothing to apply.
2. On a phone the banner shows the version, for example "Đã có phiên bản 0.1.6" / "Version 0.1.6 is available", and can be dismissed as today; a dismissed version does not come back, a newer one does. Settings shows the installed version, the new one and "check for updates". No button to download, open or restart, and no release-notes button.
3. When the server refuses the app's wire version or the app is below the minimum, the notice stays and cannot be dismissed, as today, and it names the version where one is known.
4. Remove what nothing uses afterwards: the button for opening the download, its text in both languages, its property.
5. Tests: a phone with a newer, an equal and an older version in the manifest; a manifest without any phone artifact still announces; no button is visible in any state on a phone (headless, both views); dismissing; the mandatory notice; Windows unchanged.

## Constraints

- Wrong: a link in the text, a tap on the banner that opens something, or an address shown to copy.
- Wrong: an empty gap or an inactive button where the button stood.
- The manifest, `release.sh` and the files of a release stay as they are.
- D11: both languages. D17: the question carries no account data.
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue, not an ad-hoc change.

## Definition of done

- [ ] `git grep -n "AndroidAppUpdateService\|ActionView" -- app/Nx.Android/Updates ui app/Nx.Android/AndroidApplication.cs` finds nothing
- [ ] The tests of task 5 pass, and the whole `Updates` folder
- [ ] `ci.yml` and `ios.yml`, started by hand on the branch, compile both heads
- [ ] Pictures of the banner and of Settings at phone width, light and dark, in the pull request

## Verification

```bash
dotnet build app/Nx.Desktop/Nx.Desktop.csproj -c Release
dotnet test tests/app/Nx.UI.Tests/Nx.UI.Tests.csproj -c Release --verbosity minimal --filter "FullyQualifiedName~Updates|FullyQualifiedName~Settings|FullyQualifiedName~Shell"
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
```

## Out of scope

- Stores, AAB files and links; the update of Windows.
