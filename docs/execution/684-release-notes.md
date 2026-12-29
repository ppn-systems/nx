# 684 — A release people can read and check

- **Type:** ci(release)
- **Scope:** the drafted release, how Packages is started, and what it puts on a release
- **Depends on:** nothing
- **Declared paths:** new files under `scripts/` for the release and their test, the list in `ci.yml` that runs script tests, `.github/release-drafter.yml`, `.github/workflows/release-drafter.yml`, `.github/workflows/packages.yml` (everything except the job `windows`, which prompt 683 rewrites at the same time), `docs/deploy/packages.md`, `docs/deploy/README.md` where it names the inputs, tests under `tests/` that read `packages.yml`, a guard test under `tests/architecture/Nx.Architecture.Tests/`

## Findings

- The draft `v0.1.0` shows `$CHANGE_TITLE @$CHANGE_AUTHOR ($CHANGE_REFERENCE)` on every line. `.github/release-drafter.yml` uses the variable names of release-drafter 8; the workflow pins 7.11.0, whose source does not contain them.
- Every version so far (`v0.0.1` … `v0.0.8`) is a prerelease made by **Packages** by hand. The drafter ignores prereleases, so the draft lists everything since the beginning and never moves on.
- `channel-stable` is a published release without a version in its tag; it must never become the baseline.
- A release that Packages creates gets GitHub's raw list (`--generate-notes`): commit prefixes, `[exec/N]`, full addresses.
- The drafter also runs for every push to a pull request, where it has nothing to do.

- A run by hand marks its release `--prerelease`, yet updates `channel-stable`, because it reads the prerelease flag from an event that is empty then: the page says prerelease, the updater treats it as stable.
- When a **draft** with the tag exists, a run by hand uploads to the draft, only warns, and still points `channel-stable` at the files. Nobody can download files of a draft, so every update fails with 404.
- No file of checksums, no summary of the run, no protection against two runs of one version, and one list (`all`, `server`, `apps`, …) instead of a choice for each app.

## The model

`.github/release-drafter.yml`, `.github/workflows/release-drafter.yml` and `.github/workflows/release.yml` of `https://github.com/ppn-systems/carbon` (public, same owner), on release-drafter 8.

## Decided

1. release-drafter `a8c0645c9a394340fc4c35b945a4c5d227fd82da # v8.1.0`, pinned by commit as here. Read the documentation at that commit, not from memory.
2. Take carbon's shape: titles without `type(scope):` and `[exec/N]`, the scope in bold, first letter upper case; categories Breaking Changes, Security, Features, Bug Fixes, Performance, Refactors, Documentation, Tests, Dependencies, Internal & CI, Other Changes; the long internal ones folded; no bots among the authors; reference to the pull request. English. No emoji.
3. The baseline is the highest published version, prereleases included; `channel-stable` never counts.
4. The end of the notes: which file to download for Windows (`Nx-<version>-windows-x64.msi`), Android (`Nx-<version>-android.apk`), and the link that compares with the previous version. File names must match what `packages.yml` uploads.
5. A release that Packages creates by hand gets notes of the same form for the changes since the previous version, from the same configuration, instead of `--generate-notes`. If that release was made from a draft of the same tag, its text stays. Prefer an output or dry run of the action over a second implementation. Permissions stay as small as now.
6. No run for pull requests. One run at a time per branch, never cancelled half way.
7. The draft is updated by the first run on master after the merge; do not edit, publish or delete any release by hand, and do not start Packages.

8. **Starting Packages:** version (with or without `v`), check boxes `server`, `android`, `windows` (all on), `prerelease` (off), the brand, and a list for one single image (`none` by default; when set, only that image is built). Nothing selected is an error in `plan`. A version with `-` is always a prerelease. The guard that the images come from one list stays.
9. **One answer to "is it a prerelease"**, made in `plan` for both ways of starting, and used for the release, the image tag `latest` and `channel-stable`. A run by hand of `1.2.3` is a normal release and the newest one; `channel-stable` is never marked newest.
10. **A draft with the same tag is published** by the run by hand once every file is on it (its notes stay). A release published with the workflow token starts no second run; confirm that in GitHub's documentation. `channel-stable` is changed only after the files can be downloaded without signing in, checked by the job.
11. All selected apps must have been built before anything is put on the release: today one app may fail and the other is released alone. An Android app without a signing key stays a warning, as now.
12. `SHA256SUMS.txt` over all files of the release, from the files that are uploaded; adding files to an existing release keeps the lines of the files that stay.
13. A summary of the run: version, commit, prerelease or not, files with size and digest, images.
14. One run at a time for a version, never cancelled half way.
15. Unchanged: triggers (no push, no pull request), the `release` environment for the Android key, the emulator check, no package cache for signed files, minimal permissions per job, file names, manifest names, the staging deploy after a published release.

## Definition of done

- The shell parts of `plan` and `app-release` that decide something are a script under `scripts/` with a test that runs in CI like the other script tests (new release, existing release, existing draft, prerelease, one app failed, single image), with a stand-in for `gh`. Nothing real is called.

- Shown in the PR: the notes the new configuration makes for the real history since `v0.0.8`, produced without writing to a release (dry run or the action's own code run locally at the pinned commit), as text in the PR body. No `$` variable is left in it.
- A guard test that reads the configuration and fails when a template uses a variable that the pinned major version does not know is only worth it if it is short and does not hard-code prose; otherwise say why not.
- `docs/deploy/packages.md` describes the new inputs and says in two sentences where the notes come from.
- YAML valid (actionlint as CI runs it, if it does), architecture tests green.

## Verification

```bash
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release
```
