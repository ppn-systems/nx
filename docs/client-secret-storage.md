# Client secret storage

The client keeps two long-lived local secrets:

- the **device-session vault** (`sessions.bin`): the device id and one resume token per account, never a password;
- the **per-scope database key** (`scopes/<scopeKey>/db.key`): 32 random bytes that encrypt the local SQLite store and the media disk cache.

The file stays the container (atomic write, `.bak` previous generation, exclusive create under `db.key.lock`). The OS secure store holds only a **wrapping secret**
(or, on Windows and Android, performs the wrapping itself). Every protected file starts with the envelope header `89 4E 58 53 | version | scheme | purpose`
(`Nx.Client.Sessions.Protection.SecretEnvelope`); the header is authenticated, so a vault blob can never be replayed as a database key.

## Per platform

| Platform | Store | What is held there | Accessibility | Backup behavior |
|:--|:--|:--|:--|:--|
| Windows | DPAPI (current user) | the file content is DPAPI-wrapped inside the envelope (scheme 1) | current Windows user | not roamed; DPAPI blobs are bound to the user profile |
| macOS | Keychain generic password, service `com.ppnsystems.nx`, account `secret-wrap.v1` | a 32-byte AES wrap key (scheme 2, key source `OsStore`) | `AfterFirstUnlockThisDeviceOnly` | the item never migrates to another device |
| iOS | same Keychain item | same | `AfterFirstUnlockThisDeviceOnly` (background push works after the first unlock) | `ThisDeviceOnly`: an iTunes/iCloud restore on another device cannot read the vault |
| Android | Android Keystore, alias `nx.secret.wrap.v1` (StrongBox first), AES-256-GCM | a non-exportable key; the file holds `iv | ciphertext+tag` (scheme 3) | no user-authentication requirement | `android:allowBackup="false"`: app data is not backed up, so a restored file cannot appear without its key |
| Linux with a Secret Service | libsecret item, schema `com.ppnsystems.nx.SecretWrap`, attribute `purpose=wrap-key` | the base64 text of the 32-byte wrap key (scheme 2, key source `OsStore`) | unlocked keyring | follows the keyring |
| Linux without a Secret Service | owner-only file `secret-wrap.key` (`0600`) beside `sessions.bin` (scheme 2, key source `File`) | the 32-byte wrap key | file permissions | **same protection as before this change** |

The blob carries its key source (`OsStore` or `File`), so a blob written with one wrap key is never decoded with the other.

## Linux: getting the real store

Install and unlock a Secret Service provider in the user session: `gnome-keyring` or KWallet (with its Secret Service API enabled), plus a running session D-Bus
(`DBUS_SESSION_BUS_ADDRESS`). The client probes `libsecret-1.so.0` and `libglib-2.0.so.0` at start-up and does one lookup; any `GError` (no bus, no keyring) means
"unavailable" and the file fallback is used (`FallbackReason = libsecret-unavailable`, diagnostics only).

**File fallback caveat.** `secret-wrap.key` sits next to the file it protects and is only guarded by file permissions, exactly like the previous plaintext `db.key`.
It exists so a headless box works; it is not equivalent to an OS store. After a keyring is installed and unlocked, the next successful vault write (and the next first use
of each database key) rewrites the data under the OS key; the old file key stays on disk and is never deleted by the client.

## If the OS secret is lost

Losing the wrap key (Keychain item deleted, keyring reset, Keystore key invalidated) makes the protected data **unreadable by design**. The client then:

- reports the vault or key file as permanently unusable ("cannot read protected data, sign in again");
- never deletes the file and never regenerates a wrap key over existing protected data (a key is created only when no protected blob exists on disk);
- lets the user sign in again; the local cache of that scope stays unreadable.

A locked or unreachable store (locked keyring, no session bus, Keychain interaction not allowed) is **transient**: "retry later", never "signed out", and nothing is written.

Signing out, removing an account and every other code path never remove `sessions.bin`, `db.key`, `secret-wrap.key`, the Keychain/libsecret item or the Keystore alias.

## Migration without a re-login

Reads accept the previous formats: plaintext JSON (vault) or 32 raw bytes (key) on every platform, and raw DPAPI blobs on Windows. They are reported as "needs upgrade".

1. **Vault:** after a successful read of the primary file, the vault is rewritten once per process in the current format. The new bytes are written to a temp file, read back through
   the protector and compared (device id, entries, tokens) **before** the swap; any failure leaves the existing file byte-identical and the upgrade is retried at the next start.
   The previous generation is kept as `.bak`; a `.bak` that is still plaintext/legacy is deleted after the verified swap, one already in an envelope is kept.
2. **Database key:** on the first `GetOrCreateDatabaseKeyAsync` per scope (or explicitly with `FileScopeKeyStore.RewrapAsync`) the file is rewrapped under the creation lock; the same 32 bytes are
   written, verified by reading back, and swapped in atomically. The key value never changes, so `workspace.db` and the media cache stay readable.
3. Order does not matter between the two; neither path runs on a file that could not be decoded.

## Manual verification checklist

Mark each row passed / failed / not run.

1. Windows 11: install the previous release, sign in, send a message; upgrade to this build; app opens signed in with history (no sign-in prompt). `sessions.bin` and `scopes/*/db.key` start with `89 4E 58 53`. Sign out; sign in again; history still present.
2. macOS (signed and unsigned dev build): same upgrade scenario; Keychain Access shows a generic password item, service `com.ppnsystems.nx`, account `secret-wrap.v1`; `sessions.bin` is no longer readable JSON (`xxd | head`); delete the Keychain item while the app is closed, start the app: it shows the "cannot read protected data, sign in again" path and does **not** recreate a new wrap key over the existing `sessions.bin`/`db.key` (item count stays 0 until the user chooses to sign in fresh on a clean profile).
3. iOS device and simulator: fresh install and upgrade-install over the previous build (same bundle id); after first unlock and with the device locked, a background push still handled without a Keychain error; Settings > sign out and back in keeps history; restoring an iTunes/iCloud backup to a different device cannot read the vault (`ThisDeviceOnly`).
4. Android 9, 13 and 15 (one with StrongBox, one without): fresh install and upgrade-install; `adb shell run-as com.nx.chat ls files` shows `sessions.bin` that is not readable JSON; `adb backup`/auto-backup does not include app data (`allowBackup=false`); clear the lock screen/biometrics: app still works (no user-authentication binding); signed out and signed back in keeps history.
5. Linux with GNOME Keyring or KWallet (Secret Service): `secret-tool search service`-style lookup via Seahorse/KWalletManager shows the `com.ppnsystems.nx.SecretWrap` item with attribute `purpose`; upgrade scenario as row 1; lock the keyring, start the app: transient "retry later" (no sign-out, no new wrap key); unlock: works.
6. Linux without Secret Service (container or minimal server with no session bus): app starts, uses the file fallback (`secret-wrap.key`, `0600`), a later start on the same machine after installing and unlocking a keyring migrates to the OS store on the next successful vault write, history intact.
7. Any OS: `grep -r` the application data directory, the crash log and stdout for a known test token string, the test account email and a known wrap-key base64: no matches.
