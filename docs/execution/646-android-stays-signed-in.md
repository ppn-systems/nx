# 646 — An Android member stays signed in after the app was closed

- **Type:** fix (android)
- **Scope:** `app/Nx.Android/Security/`, the emulator check in CI
- **Depends on:** 644 (PR 837, about to merge; start from it: the emulator job and `scripts/android-emulator-check.sh`)
- **Declared paths:** `app/Nx.Android/Security/`, other files of `app/Nx.Android/` only for the same kind of cast, `app/Nx.Shell/Platform/Protection/` and `app/Nx.Shell/Platform/FileSessionTokenVault.cs` (only if the run shows a second fault there), `scripts/android-emulator-check.sh` and one new script beside it, `.github/workflows/ci.yml` (the `android-emulator` job and its path pattern), `tests/architecture/Nx.Architecture.Tests/AndroidReleaseBuildTests.cs`, `tests/app/Nx.UI.Tests/Protection/`, `docs/deploy/packages.md`, `.agents/skills/avalonia-client/SKILL.md` and `.agents/skills/deploy-and-ci/SKILL.md` (one line each)

## Findings

- Seen in CI run on commit `5eaf3996` (PR 837, temporary steps) against a real Host, with the trimmed APK **and** with one built as released today (no trimming, no AOT): sign in, reach the workspace, force-stop, start again: both show the server screen with the server name filled in. No crash, no recorded fault. So the fault is in the released app and not from trimming.
- The files on that device right after the first sign-in of a fresh install, in both cases: `sessions.bin` (725 bytes), `sessions.bin.lost-key` (99 bytes) and no `db.key`, no `workspace.db`. The app took its own key for lost within its first sign-in, and the local store was never made. After the restart nothing had changed.
- `AndroidKeystoreSecretProtector.FindKey` (line 138) reads the key with `store.GetKey(KeyAlias, null) as ISecretKey`. The binding declares `IKey`. For a Java class without a binding of its own (`AndroidKeyStoreSecretKey`) the .NET object is a wrapper of the declared interface, and a C# cast does not ask Java whether the object is a `SecretKey` too; `JavaCast<ISecretKey>()` does. So the cast can give null for a key that is there. Read in the code; the `.lost-key` file of a fresh install fits it, but this line itself is not proven yet.
- What null means there: `Unprotect` throws `SecretKeyLostException`, so the session vault reads as lost. `GetOrCreateKey` makes a new key under the same alias while nothing is protected, or throws while something is. The database key (`db.key`) takes the same path, so the local store has probably never worked on Android (messages are read from the server each time, nothing is kept for a start without a connection), and a sign-in by hand (`LostKeyRecovery`) renames the old files to `.lost-key` every time.
- Nothing runs this class: the tests of `Protection/` cover the mapper and doubles, and the emulator check knows no server.

- The sign-in script of that run is `scripts/tmp-signin.py` at commit `5eaf3996`. Its last part typed the message into the member search of the group dialog, because the group name field never got the focus.
- What starts to work on Android with this fix has never run there: the encrypted database, the media cache, the server's share of the key (prompt 630), the closing after 15 minutes without a connection, several accounts.

## Decided

1. Prove the cause before the fix: a run that shows the key is in the Keystore (alias present) while `FindKey` gives null, or whatever else it is. If it is something else, fix that and say so.
2. The key is read in a way that works for the real object. An entry under the alias that is not a secret key is not "absent": it must not lead to a new key over it.
3. Search `app/Nx.Android` for the same kind of cast on an object that comes from Java and fix what is wrong in the same way.
4. After the fix a phone that has files from before must work: files that the present key opens are used; those it cannot open take the path of a lost or damaged key that exists already (sign in again once), never a crash or an endless sign-in. Try it: install the old APK, sign in twice with restarts, install the fixed one over it.
5. The trimmed and compiled APK, as released, is what is checked.
6. **The sign-in run becomes permanent in `ci.yml`** (not in `packages.yml`): in the `android-emulator` job, after the present check, against `Nx.Host` with PostgreSQL on the runner. It confirms the server key, signs in, accepts the privacy notice, makes a group, opens it, sends a message, force-stops, starts again, and requires: still signed in, the group and the message on the screen. It also requires `db.key` and the vault to be there and no `.lost-key` file. A step that cannot find its place on the screen fails with a screenshot and the list of texts. Its passwords are made in the run and never printed.
7. The job also runs for changes under `app/Nx.Shell/Platform/` and `socket/Nx.Socket.Sessions/`. The whole job stays under 25 minutes.

## Definition of done

- The PR shows the run before the fix (session lost) and after it (kept), with the listing of the app's files each time.
- The permanent check is red with the fix reverted. It passes five times in a row.
- The upgrade of point 4, with its result.
- A screenshot of the message box above the open keyboard in a real conversation is in the job's artifact.
- The guard tests cover the new step like the present one (no swallowed result, no `continue-on-error`).

## Constraints

- D17: no key, token, password or message text in a log. Do not weaken the rule that a lost key is never replaced over protected data.
- The Host for the check runs from source with a throwaway database; no image is published and no secret is used.
- Places given by coordinates only where the accessibility tree has no node, with a comment that says so.

## Verification

`Nx.UI.Tests`, `Nx.Architecture.Tests`, and the CI run. The emulator is far too slow without `/dev/kvm`, so do not try it in the cloud container: use the CI job.

## Out of scope

iOS. Missing accessibility nodes in the top row of the list (report what you see). Deleting old `.lost-key` files.
