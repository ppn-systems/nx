# 830 — The update button takes the newest release, not the one offered hours ago

> **Type:** fix
> **Scope:** `ui/core`, `app`
> **Depends on:** none. Runs beside 828 (`ui/Nx.UI.Storage`, `app/Nx.Shell` composition), 831 (`wasm/`) and 833 (server, socket), whose files it does not touch.
> **Declared paths:**
> - `ui/Nx.UI.Core/Updates/**`
> - `app/Nx.Shell/Updates/DesktopAppUpdateService.cs`
> - `app/Nx.Android/Updates/AndroidAppUpdateService.cs`
> - `tests/app/Nx.UI.Tests/Updates/**`

**Skills:** `avalonia-client`, `testing`, `csharp-conventions`.

## Context

The owner updated an app at 0.1.3: it offered 0.1.4, installed it, and after the restart offered 0.1.5 at once. Both releases existed when the button was pressed. Members should update once.

## Findings

- Verified: the app asks the channel when it starts and every 4 hours (`AppUpdateViewModel.PeriodicCheckInterval`). The offer on screen can be that old.
- Verified: `DesktopAppUpdateService.DownloadUpdateAsync` downloads the artifact remembered by the last check (`_latestManifest`, `_selectedArtifact`) and asks nobody again. `AndroidAppUpdateService.DownloadUpdateAsync` opens the remembered address in the same way.
- Verified: the channel holds only the newest release (`<slug>-latest.json`), and an app may go from any version straight to it; no step between is needed.
- Verified: `BackgroundCheckWithAStagedRelease_StillOffersANewerOne` covers a newer release found by a check after the download.

## Tasks

1. When the member presses the button, the service asks the channel once more before it downloads (desktop) or opens the address (Android), and takes the release it finds if that is newer than the offered one. The manifest is verified exactly as in a check. The version the app shows from then on is the one it downloads.
2. This question waits at most 5 seconds. If it fails, times out, does not verify, names no artifact for this device, or names a release that is not newer than the offer, the offered release is taken as today, without an error on screen.
3. Put the question into `ManifestUpdateService` once, for both platforms. A second press while it runs starts nothing, and a check that ends meanwhile does not undo it. The caller's cancellation ends it like a cancelled download today.
4. Tests, at least: offer 0.1.4, channel moves to 0.1.5, one press leaves 0.1.5 ready to install and never asks for the archive of 0.1.4; the channel fails, and the offered release is downloaded; the channel does not answer, and the offered release is downloaded after the limit (with a fake clock, no real waiting); a manifest with a wrong signature changes nothing; two presses start one download; the mandatory mark survives.

## Constraints

- Wrong: a shorter `PeriodicCheckInterval`. It makes the gap smaller and asks the channel more, and the gap stays.
- Wrong: taking an older release than the offered one because the channel answers from an old cache.
- A release that is already downloaded is installed as it is when the member presses restart; nothing is asked there.
- No new text, no new setting.
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue, not an ad-hoc change.

## Definition of done

- [ ] The first test of task 4 fails on `master` and passes here
- [ ] All tests in `tests/app/Nx.UI.Tests/Updates` pass
- [ ] `git grep -n "FetchVerifiedManifestAsync" -- ui app` shows the call only in `ManifestUpdateService`, besides its definition
- [ ] The Android head compiles in CI

## Verification

```bash
dotnet build app/Nx.Desktop/Nx.Desktop.csproj -c Release
dotnet test tests/app/Nx.UI.Tests/Nx.UI.Tests.csproj -c Release --verbosity minimal --filter "FullyQualifiedName~Updates"
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
```

## Out of scope

- The installer, the release workflow and the texts of the banner.
