# 684 — Release notes that can be read

- **Type:** ci(release)
- **Scope:** the drafted release and the notes of a release that Packages creates
- **Depends on:** nothing
- **Declared paths:** `.github/release-drafter.yml`, `.github/workflows/release-drafter.yml`, `.github/workflows/packages.yml` (job `app-release` only), `docs/deploy/packages.md`, a guard test under `tests/architecture/Nx.Architecture.Tests/`

## Findings

- The draft `v0.1.0` shows `$CHANGE_TITLE @$CHANGE_AUTHOR ($CHANGE_REFERENCE)` on every line. `.github/release-drafter.yml` uses the variable names of release-drafter 8; the workflow pins 7.11.0, whose source does not contain them.
- Every version so far (`v0.0.1` … `v0.0.8`) is a prerelease made by **Packages** by hand. The drafter ignores prereleases, so the draft lists everything since the beginning and never moves on.
- `channel-stable` is a published release without a version in its tag; it must never become the baseline.
- A release that Packages creates gets GitHub's raw list (`--generate-notes`): commit prefixes, `[exec/N]`, full addresses.
- The drafter also runs for every push to a pull request, where it has nothing to do.

## The model

`.github/release-drafter.yml` and `.github/workflows/release-drafter.yml` of `https://github.com/ppn-systems/carbon` (public, same owner), on release-drafter 8.

## Decided

1. release-drafter `a8c0645c9a394340fc4c35b945a4c5d227fd82da # v8.1.0`, pinned by commit as here. Read the documentation at that commit, not from memory.
2. Take carbon's shape: titles without `type(scope):` and `[exec/N]`, the scope in bold, first letter upper case; categories Breaking Changes, Security, Features, Bug Fixes, Performance, Refactors, Documentation, Tests, Dependencies, Internal & CI, Other Changes; the long internal ones folded; no bots among the authors; reference to the pull request. English. No emoji.
3. The baseline is the highest published version, prereleases included; `channel-stable` never counts.
4. The end of the notes: which file to download for Windows (`Nx-<version>-windows-x64.msi`), Android (`Nx-<version>-android.apk`), and the link that compares with the previous version. File names must match what `packages.yml` uploads.
5. A release that Packages creates by hand gets notes of the same form for the changes since the previous version, from the same configuration, instead of `--generate-notes`. If that release was made from a draft of the same tag, its text stays. Prefer an output or dry run of the action over a second implementation. Permissions stay as small as now.
6. No run for pull requests. One run at a time per branch, never cancelled half way.
7. The draft is updated by the first run on master after the merge; do not edit, publish or delete any release by hand, and do not start Packages.

## Definition of done

- Shown in the PR: the notes the new configuration makes for the real history since `v0.0.8`, produced without writing to a release (dry run or the action's own code run locally at the pinned commit), as text in the PR body. No `$` variable is left in it.
- A guard test that reads the configuration and fails when a template uses a variable that the pinned major version does not know is only worth it if it is short and does not hard-code prose; otherwise say why not.
- `docs/deploy/packages.md` says in two sentences where the notes come from.
- YAML valid (actionlint as CI runs it, if it does), architecture tests green.

## Verification

```bash
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release
```
