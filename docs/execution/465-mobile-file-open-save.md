# 465 — Received files open and save on phones

> **Type:** feat
> **Scope:** app, ui
> **Depends on:** PR #613 (on `master`)
> **Declared paths:**
> - `app/Nx.Android/**`, `app/Nx.iOS/**`
> - `app/Nx.Shell/Platform/**`, `app/Nx.Shell/ShellApplication.cs`, `app/Nx.Shell/Services/Storage/VideoPlaybackService.cs`
> - `ui/Nx.UI.Core/Abstractions/IFilePickerService.cs`, `ui/Nx.UI.Core/Abstractions/IVideoPlaybackService.cs`, `ui/Nx.UI.Core/Localization/**`, `ui/Nx.UI.Core/Resources/**`
> - `ui/Nx.UI.ViewModels/Workspace/Timeline/**`, `ui/Nx.UI.ViewModels/Workspace/SharedMedia/**`, `ui/Nx.UI.Components/Views/**` only to hide or name an action by platform
> - `ui/Nx.UI.Showcase/**`, `tests/app/**`

## Findings

Read in the code, not run on a device. Confirm each one in the Avalonia 12.1.6 packages (decompile) before you build on it, and correct this list in the PR where it is wrong.

- `ShellApplication` creates `DesktopFilePickerService` on every platform.
- Open: `OpenInDefaultAppAsync` starts a process (`xdg-open` where the platform is neither Windows nor macOS). A phone has none, so opening a received PDF or document always fails.
- "Save to device" and "show in folder": `SaveToDownloadsAsync` looks for `Downloads` under the user profile and falls back to `Path.GetTempPath()`. On a phone that is inside the app's private storage: the member cannot find the file, and the plain copy stays there with nobody removing it, also after sign-out.
- Video: `VideoPlaybackService` uses `Launcher.LaunchFileAsync` with a file made from a path in the app's private folder. On Android another app cannot read a private path without a content URI and a read grant.
- Save dialog: `SaveFilePickerAsync` may not exist on iOS.

## Tasks

1. Give the phone heads their own implementation, installed the way `SecretProtectorHost` and `ContentProtectionHost` are, so that `Nx.Shell` stays free of platform packages.
2. Android open (files and videos): a content URI from a `FileProvider` of the app that covers one dedicated folder only, a view intent with the right MIME type and a read grant for that URI only. No app for the type: the existing notice.
3. Android "save to device": the member finds the file afterwards in Downloads (MediaStore from API 29; below that the system save dialog). No new storage permission.
4. iOS: open with the system preview or document interaction, save through the share sheet or the document export picker. Files stay out of iCloud and device backups.
5. "Show in folder" has no meaning on a phone: do not offer it there.
6. The plain copies made for another app live in one folder per account, are removed at sign-out and at the next start, and are never in a backup. Reuse the sweep of `VideoPlaybackService` instead of a second one.
7. An `.apk` or another executable is never opened, as on the desktop; it can only be saved.

## Constraints

- Rooms that block sharing stay blocked for all of these actions, before and after the download.
- No file name, path, URI or object id in logs.
- The provider is not exported and grants nothing permanently.
- Desktop behaviour does not change.
- Trimming and AOT stay clean; no new NuGet package unless AndroidX Core is not already there through Avalonia (say so in the PR).

## Definition of done

- [ ] Tests with fakes for the shared part: which action each platform offers, the folder per account and its sweep, executables, sharing block, notices for "no app" and "cancelled".
- [ ] A guard test that the Android manifest exports no provider and that its paths file names only the dedicated folder.
- [ ] The PR lists steps to try on a real Android phone and a real iPhone, and says plainly that nobody has run them.
- [ ] Every `Verification` command exits `0`; the Android head builds in CI.

## Verification

```bash
dotnet build app/Nx.Desktop/Nx.Desktop.csproj -c Release
dotnet test tests/app/Nx.UI.Tests/Nx.UI.Tests.csproj -c Release --verbosity minimal
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
```

The phone heads need workloads that a cloud session does not have. CI builds Android; the iOS build is the manual job of the workflow.

## Out of scope

- Picking and sending files, avatars, a built-in viewer for PDF or video.
- The photo viewer's own actions (prompt 466).
