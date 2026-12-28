# 648 — A passing fault of the Android Keystore never reads as a lost or damaged key

- **Type:** fix (android)
- **Scope:** how the key is looked up and how its failures are sorted
- **Depends on:** 646 (PR 841, merged)
- **Declared paths:** `app/Nx.Android/Security/`, `app/Nx.Shell/Platform/Protection/`, `app/Nx.Shell/Platform/FileSessionTokenVault.cs` (only if a case below ends wrongly there), `tests/app/Nx.UI.Tests/Protection/`, the tests of the session vault in `tests/app/Nx.UI.Tests/`, `tests/architecture/Nx.Architecture.Tests/AndroidReleaseBuildTests.cs`

## Findings

- `AndroidKeystoreSecretProtector.FindKey` asks `store.ContainsAlias` first and takes `false` for "absent". The review of PR 841 read AOSP's `AndroidKeyStoreSpi` (android14-release): `engineContainsAlias` answers false on **any** error of the Keystore service. `Unprotect` then throws `SecretKeyLostException`: that start shows signed out, and a sign-in while the fault lasts renames the files (`LostKeyRecovery`, `FileSessionTokenVault.SetAsideLost`). No new key is made while protected data exists, so the key survives and the data is set aside for nothing.
- By the same source `GetKey` gives null only for "not found" or an entry that is a certificate only, and throws `UnrecoverableKeyException` for every other error.
- `Classify` sorts `UnrecoverableKeyException` as `Permanent`. In the vault that ends, after its decrypt retries, in the previous generation or in `Quarantine()` (`sessions.bin.corrupt-*`). A key that is invalidated for good can arrive as the same type, so sorting all of them as transient would leave a member who can never sign in: the open point of prompt 804's report, "Android `UnrecoverableKeyException` still cannot sign in".
- All of this was read, not seen on a device.

## Decided

1. Read the source again for the oldest Android the app supports, one version around 12 (the change to keystore2) and the newest, and put what each call answers for "not found", "invalidated for good" and "service fault" into the PR as a small table with links.
2. "Absent" needs a positive answer: `GetKey` is asked first, and only a null leads to the question what is under the alias. An answer that can also mean a fault is not "absent".
3. An `UnrecoverableKeyException` is sorted by what it carries (its cause, and from API 33 the error code or `IsTransientFailure` of `android.security.KeyStoreException`): invalidated for good is `KeyLost`, a fault that can pass is `Transient`. Where the platform does not say which, the member must still get in: a bounded number of tries as `Transient`, and only a sign-in by hand may set files aside, never a start by itself.
4. The sorting becomes a pure function over plain values, in `Protection/`, so that every row of the table is a test without a device. The Android class only turns the Java objects into those values.
5. Files are renamed, never deleted, as today. No new key goes over an entry that exists.
6. No log line or message holds more than the type name and the error code.

## Definition of done

- [ ] The table of point 1, and one test per row for the sorting.
- [ ] Vault tests for: a fault that passes on the second start (nothing renamed, still signed in), a key that is gone (one sign-in, files set aside), an unclear error that stays (the member can sign in).
- [ ] No path leads from a fault at start to a renamed file without a sign-in by hand; name the paths that were checked.
- [ ] The CI job `Android APK starts (emulator)` passes on the final head.

## Constraints

- What a phone with a working Keystore does stays the same.

## Verification

`Nx.UI.Tests` (Protection and vault classes; the whole project is left to CI), `Nx.Architecture.Tests`, and the Android head through CI. Say what no device has shown.

## Out of scope

Cleaning up old `.lost-key` files. Other platforms' stores.
