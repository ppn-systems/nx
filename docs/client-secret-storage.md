# Client secret storage

The client keeps two long-lived local secrets:

- the **device-session vault** (`sessions.bin`): the device id and one resume token per account, never a password;
- the **per-scope database key** (`scopes/<scopeKey>/db.key`): 32 random bytes that encrypt the local SQLite store and the media disk cache.

The file stays the container (atomic write, `.bak` previous generation, exclusive create under `db.key.lock`). The OS secure store holds only a **wrapping secret**
(or, on Windows and Android, performs the wrapping itself). Every protected file starts with the envelope header `89 4E 58 53 | version | scheme | purpose`
(`Nx.Socket.Sessions.Protection.SecretEnvelope`); the header is authenticated, so a vault blob can never be replayed as a database key.

## Per platform

| Platform | Store | What is held there | Accessibility | Backup behavior |
|:--|:--|:--|:--|:--|
| Windows | DPAPI (current user) | the file content is DPAPI-wrapped inside the envelope (scheme 1) | current Windows user | not roamed; DPAPI blobs are bound to the user profile |
| macOS | Keychain generic password, service `com.ppnsystems.nx`, account `secret-wrap.v1` | a 32-byte AES wrap key (scheme 2, key source `OsStore`) | `AfterFirstUnlockThisDeviceOnly` | the item never migrates to another device |
| iOS | same Keychain item | same | `AfterFirstUnlockThisDeviceOnly` (background push works after the first unlock) | `ThisDeviceOnly`: an iTunes/iCloud restore on another device cannot read the vault |
| Android | Android Keystore, alias `nx.secret.wrap.v1` (StrongBox first), AES-256-GCM | a non-exportable key; the file holds `iv | ciphertext+tag` (scheme 3) | no user-authentication requirement | `android:allowBackup="false"`: app data is not backed up, so a restored file cannot appear without its key |
| Linux with a Secret Service | libsecret item, schema `com.ppnsystems.nx.SecretWrap`, attribute `purpose=wrap-key` | the base64 text of the 32-byte wrap key (scheme 2, key source `OsStore`) | unlocked keyring | follows the keyring |
| Linux without a Secret Service | owner-only file `secret-wrap.key` (`0600`) beside `sessions.bin` (scheme 2, key source `File`) | the 32-byte wrap key | file permissions | file-permission protection only (see caveat below) |

The blob carries its key source (`OsStore` or `File`), so a blob written with one wrap key is never decoded with the other.

## Linux: getting the real store

Install and unlock a Secret Service provider in the user session: `gnome-keyring` or KWallet (with its Secret Service API enabled), plus a running session D-Bus
(`DBUS_SESSION_BUS_ADDRESS`). The client probes `libsecret-1.so.0` and `libglib-2.0.so.0` at start-up and does one lookup; any `GError` (no bus, no keyring) means
"unavailable" and the file fallback is used (`FallbackReason = libsecret-unavailable`, diagnostics only).

**File fallback caveat.** `secret-wrap.key` sits next to the file it protects and is only guarded by file permissions, exactly like the previous plaintext `db.key`.
It exists so a headless box works; it is not equivalent to an OS store. After a keyring is installed and unlocked, the next successful vault write (and the next first use
of each database key) rewrites the data under the OS key; the old file key stays on disk and is never deleted by the client.

## If the OS secret is lost

Losing the wrap key (Keychain item deleted, keyring reset, backup restored on another device, Keystore key invalidated) makes the protected data **unreadable**.
"Lost" means that the store answers that it holds no key, or that the platform says the key is invalidated. The client then:

- at start, in a restore and in the background changes no file, and never regenerates a wrap key over existing protected data;
- at a sign-in the member makes by hand with a password, once the server has accepted it, **sets aside** what the lost key protected (`sessions.bin`, its `.bak`, each
  `db.key` with its database and media) by renaming it to `<name>.lost-key`, then makes a new key. Nothing is deleted except an older set-aside copy of the same
  file: one generation is kept. Files that another key still opens stay. A damaged or cut-off file of a key scheme, which no key opens, is set aside with the lost ones.

A run that fails for any reason, cancellation included, renames everything back and ends the server session that sign-in made. It fails in this way, among others, when a
file cannot be read now or was written by a newer app: the member then gets the storage message, and no file of a newer app is ever set aside. A file that cannot be
renamed back stays under its `.lost-key` name while the others go back; the next sign-in finishes, and a database left without its key follows it. An interrupted run is
finished by the next sign-in too. While an account of the app is signed in, its database is open: the run is refused with the storage message before anything moves, and
works after the app is restarted.

A single `db.key` that alone can never be read is set aside the same way at a sign-in by hand for its account. A key written by a newer app is left alone.

A locked or unreachable store (locked keyring, no session bus, Keychain interaction not allowed) is **transient**: "try again later", never "signed out", and nothing is written.

With libsecret, a lookup returns nothing and no error when the member closes the unlock prompt. The client therefore also searches for the item without unlocking it
and without loading its secret: only a search that succeeds and finds nothing means "no key". An item that is there, a failed search or a search that cannot run is
transient, and `CreateKey` makes the same check before its store, so an existing item is never replaced. Checked against gnome-keyring with libsecret 0.21.4; KWallet
has not been tried.

Signing out, removing an account and every other code path never remove or rename `sessions.bin`, `db.key`, `secret-wrap.key`, the Keychain/libsecret item or the
Keystore alias. The one exception for the alias: an invalidated Keystore key with nothing left under it is replaced.

## Migration without a re-login

Reads accept the previous formats: plaintext JSON (vault) or 32 raw bytes (key) on every platform, and raw DPAPI blobs on Windows. They are reported as "needs upgrade".

1. **Vault:** after a successful read of the primary file, the vault is rewritten once per process in the current format. The new bytes are written to a temp file, read back through
   the protector and compared (device id, entries, tokens) **before** the swap; any failure leaves the existing file byte-identical and the upgrade is retried at the next start.
   The previous generation is kept as `.bak`; a `.bak` that is still plaintext/legacy is deleted after the verified swap, one already in an envelope is kept.
2. **Database key:** on the first `GetOrCreateDatabaseKeyAsync` per scope (or explicitly with `FileScopeKeyStore.RewrapAsync`) the file is rewrapped under the creation lock; the same 32 bytes are
   written, verified by reading back, and swapped in atomically. The key value never changes, so `workspace.db` and the media cache stay readable.
3. Order does not matter between the two; neither path runs on a file that could not be decoded.
