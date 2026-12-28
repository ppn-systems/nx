# 655 — One way to check for and fetch an update

- **Type:** refactor (client, installer)
- **Scope:** `installer/`, the update services of the heads
- **Depends on:** nothing
- **Declared paths:** `installer/`, `app/Nx.Shell/Updates/`, `app/Nx.Android/Updates/`, `ui/Nx.UI.Core/Updates/`, `tests/app/Nx.UI.Tests/Updates/`, `tests/architecture/`

## Findings

- The loop that resumes a `.part` file, asks for a range, retries and checks size and SHA-256 exists in `DesktopAppUpdateService` and in the installer's `ResumableArtifactDownloader`. The check itself (newer, below the minimum, mandatory, failed) exists in the desktop and the Android service. The choice of the artifact by processor exists three times.
- `WindowsProgressWindow` and `WindowsVersionSelectorWindow` each declare the same 38 Win32 imports and structures and repeat window creation, scaling, centring and painting helpers.

## Decided

1. `ui/Nx.UI.Core/Updates` holds one verified downloader, one pure decision about a manifest and one choice of the artifact. The services keep their platform's apply step and texts.
2. The strict form wins: an artifact without a hash is refused everywhere.
3. One file holds the Win32 declarations and one small host what both windows do alike; each window keeps its layout and messages.

## Definition of done

- Tests of the shared downloader against a local handler: a fresh fetch, a resumed one, a server that ignores the range, a wrong hash, a wrong size, a failure in the middle, cancellation; a file with a wrong hash is never left under its final name.
- Tests of the decision: newer, same, older, below the minimum, another wire version, no artifact for this processor.
- The search for a second copy comes back empty, and the PR gives the lines removed.

## Constraints

- Remove code rather than add layers. No compatibility path for an earlier build. A test that only pinned what you replace goes; name it in the PR.
- The findings come from reading code, not from measuring. Check each one first; where it proves wrong or worth nothing, leave the code and say so in the PR.
- This is the path by which code reaches users: signature, hash and size checks are never weaker than today on any path, and are made before anything is started or replaced.
- The windows cannot be seen here. Move code without changing it, and say in the PR that they were not looked at on Windows.
- Release scripts, the manifest format and installer arguments stay.

## Verification

Build `Nx.Install`, `Nx.Desktop`; `Nx.UI.Tests` (`Updates`), `Nx.Architecture.Tests`. The Android head builds in CI.

## Out of scope

When the app checks for updates, signing keys, the look of the windows.
