# 662 — Loose ends of the update path

- **Type:** fix (client, installer)
- **Scope:** what the review of PR #859 (prompt 655) noted
- **Depends on:** 655, merged
- **Declared paths:** `ui/Nx.UI.Core/Updates/`, `installer/Nx.Install/`, `app/Nx.Shell/`, `app/Nx.Android/`, `tests/app/Nx.UI.Tests/`

## Findings

- `ManifestUpdateService` reads the current snapshot under its lock and publishes it after the lock, so a stale snapshot can replace `Downloading` or `ReadyToInstall`.
- `InstallFromChannelUseCase.SelectRelease` installs the newest release when the version somebody asked for by name is not in the list, without a word.
- No test notices when these are broken: no range is asked for a complete `.part` (a crash before the rename; a real server answers 416 and the download would stay stuck); the guard against a second download at the same time; `ReadyToInstall` in the branch for another wire version; the two `OperationCanceledException` rethrows; `installer: true` in the recovery of the setup file.

## Decided

1. The state is set inside the lock, `SnapshotChanged` is raised outside it, and listeners get the snapshots in order.
2. A version asked for by name that is not offered ends the installer with a short text that names it. Without a version the newest is taken as today.

## Definition of done

- Each finding has a test that fails without its line.
- The new installer text exists in both languages, short and without parentheses.

## Verification

`Nx.UI.Tests` filtered to `Updates` and the installer tests, `Nx.Architecture.Tests`, builds of `Nx.Desktop` and `Nx.Install`.

## Out of scope

Any change to signature, size or hash checks.
