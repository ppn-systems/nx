# Client secret storage

The client keeps two long-lived local secrets:

- the **device-session vault** (`sessions.bin`): the device id and one resume token per account, never a password;
- the **per-scope database key** (`scopes/<scopeKey>/db.key`): 32 random bytes that encrypt the local store and the media disk cache.
  It is sealed with a value only the server keeps, so it is of no use without the server (see below).

The file stays the container (atomic write, `.bak` previous generation, exclusive create under `db.key.lock`). The OS secure store holds only a **wrapping secret**
(or, on Windows and Android, performs the wrapping itself). Every protected file starts with the envelope header `89 4E 58 53 | version | scheme | purpose`
(`Nx.Socket.Sessions.Protection.SecretEnvelope`); the header is authenticated, so a vault blob can never be replayed as a database key.

## The data opens only with the server's value

The server keeps a 32-byte value per member and gives it to a member who is signed in (`IDeviceSessionSocketClient.GetLocalDataKeyShareAsync`).
`db.key` holds the data key sealed twice: AES-256-GCM under a key derived from that value (HKDF-SHA256, the scope in `info` and in the authenticated data:
`"NXK2" | nonce | ciphertext | tag`), then wrapped by the OS as described below. The data key never changes, so nothing is re-encrypted.

- The value and the data key are held in memory only (`FileScopeKeyStore.Unlock` returns a lease; the value is zeroed with the last lease). Neither is written
  to disk, to a log or into an exception. The store engine takes the 32 bytes as its master key and works with keys it derives from them.
- A key file in the older form is rewritten at the first sign-in or resume that got the value: written beside, read back, opened with the value, swapped in
  atomically, and every other copy (`db.key.bak`, `db.key.*.tmp`) removed. A crash before the swap leaves the old file, a crash after it leaves the new one;
  what is left beside is removed at the next open. Until that rewrite the old file opens nothing: the app opens no store without the value.
- A value that does not open the file (the server was set up anew, or restored from an older backup) is handled like a lost key: a sign-in by hand sets the files
  aside and the data is loaded again. A restore sets nothing aside. No answer and a refusal never move or delete anything.

### When an account is open

| State | What exists | Leaves it |
|:--|:--|:--|
| Closed | the vault entry only | a restore makes a session |
| Waiting for the server | a session, no store | the server gives the value; a refused resume, `Forbidden` or `Unauthorized` ends the account; anything else is asked again with the reconnect's pauses |
| Open | store, key, views | the connection is lost |
| Open without a connection | the same, and a 15-minute limit (`AppShellViewModel.OfflineCloseAfter`) | the connection returns, or the limit passes |
| Closing | drafts and kept messages are written first, then views, view models, store, media, viewer windows and both secrets go | to "waiting for the server" |

The 15 minutes are measured by three clocks and the longest counts: the process clock, the date, and the time since the device started (sleep included,
`SuspendAwareClock`), so a date set back does not lengthen it. It is checked every second and before anything is shown when the app comes back to the front.
The screen of a closed account says that it connects, or that a connection is needed; the account rail shows names of accounts and organizations only.

A restore that fails for a passing reason (a session file that cannot be read, a socket that cannot be made) keeps the account closed and is tried again; only
stored sign-ins that were read and hold none for it, or the server's refusal, end it. Signing out on that screen removes the stored token also when there is no
session yet, and while the file cannot be read it is tried again as long as the app runs.

### What stays outside the sealed store

| File | Personal data it holds | Protection |
|:--|:--|:--|
| `preferences.json` | the last server address, organization name in the address form and e-mail; settings | file permissions |
| `known_hosts.json` | server addresses and public keys; no personal data | file permissions |
| `sessions.bin` | per account: server, organization, member id, name, e-mail, resume token; the device id | OS wrap, not the server's value |
| `captures/` | screenshots the member made with the app; they can show names and messages | file permissions; kept until the member removes them |
| temporary copy of an opened video or, on a phone, file | the file's content | removed when the account closes, signs out, or at the next start |
| `faults.log` | types and stack traces of faults | file permissions |

Files the member saved elsewhere (downloads, exports) are theirs and stay.

## The local store

Each account folder (`scopes/<scopeKey>/`) holds the store folder `store-1`: a Nalix.Database engine folder (key vault, log segments and one image), encrypted
with the data key (ChaCha20-Poly1305 for the vault, Salsa20-Poly1305 for pages and log). The number in the name is the format: a later format gets a new folder.

**When deleted text leaves the disk.** A removal is written to the log at once and the rows are gone from the app, but the bytes stay in earlier log records and in
the last image until the next checkpoint writes a new image and drops them. A checkpoint runs only while the store is idle: at most 15 minutes after a removal
(recalled, hidden, expired, cleared, or a room removed), at once after an erasure, after a large write, and when the app leaves the front, signs out or ends. One
that a kill or a full disk prevented is made up at a later run. The operating system or the disk may still keep old blocks; the encryption is what protects them.

**Damage.** A damaged store is renamed beside (`store-1.damaged`), drafts, kept messages and saved file paths are copied out of the renamed copy, and the app loads
the rest again from the server. A copy that could not be read whole stays as `store-1.unreadable`, one generation. A busy file, no access, a full disk, a store of a
newer format or a missing key moves and deletes nothing.

**Earlier formats.** At each start the app deletes the files of earlier formats (`workspace.db*` and folders with a smaller number) in every account folder. This is
the one exception to "local data is never deleted": nothing reads them again. `db.key` is not touched.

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
"Lost" means that the store answers that it holds no key, or that the platform says the key is invalidated (on Android also corrupted). On Android a failure that
the platform does not explain counts as lost after a few tries (see below). The client then:

- at start, in a restore and in the background changes no file, and never regenerates a wrap key over existing protected data;
- at a sign-in the member makes by hand with a password, once the server has accepted it, **sets aside** what the lost key protected (`sessions.bin`, its `.bak`, each
  `db.key` with its store folder and media) by renaming it to `<name>.lost-key`, then makes a new key. Nothing is deleted except an older set-aside copy of the same
  file: one generation is kept. Files that another key still opens stay. A damaged or cut-off file of a key scheme, which no key opens, is set aside with the lost ones.

A run that fails for any reason, cancellation included, renames everything back and ends the server session that sign-in made. It fails in this way, among others, when a
file cannot be read now or was written by a newer app: the member then gets the storage message, and no file of a newer app is ever set aside. A file that cannot be
renamed back stays under its `.lost-key` name while the others go back; the next sign-in finishes, and a store left without its key follows it. An interrupted run is
finished by the next sign-in too. While an account of the app is signed in, its store is open: the run is refused with the storage message before anything moves, and
works after the app is restarted.

A single `db.key` that alone can never be read is set aside the same way at a sign-in by hand for its account. A key written by a newer app is left alone.

A locked or unreachable store (locked keyring, no session bus, Keychain interaction not allowed) is **transient**: "try again later", never "signed out", and nothing is written.

**Android Keystore failures** (`KeystoreFailureClassifier`). A failure that the platform calls transient, and a provider or key problem at `Cipher.Init`, are transient. A wrong
authentication tag means damaged data. A key or a cipher operation that fails without the platform saying whether it passes is **unclear**: transient for three calls in
a running app (one load of the vault can spend all three), then treated as lost, so the account reads as signed out. A start changes no file, the Keystore entry stays
and no new key is made over it.

While the Keystore cannot encrypt with that key either, a sign-in with a password also renames nothing and is kept in memory only, so the member signs in again at
each start while the failure lasts; the stored files are as they were, and a later start with a working Keystore reads them again. Where only decryption fails and
encryption works, a sign-in with a password sets the unreadable files aside and saves with the same key. A second such round overwrites the earlier `.lost-key` files,
so what the first one set aside is gone.

Before Android 12 a Keystore that does not answer looks like one without the key: with protected data present, "no key" is asked for three
times before it counts as absent. There the sign-in by hand does set aside and makes a new key, as long as the Keystore makes one.

With libsecret, a lookup returns nothing and no error when the member closes the unlock prompt. The client therefore also searches for the item without unlocking it
and without loading its secret: only a search that succeeds and finds nothing means "no key". An item that is there, a failed search or a search that cannot run is
transient, and `CreateKey` makes the same check before its store, so an existing item is never replaced. Checked against gnome-keyring with libsecret 0.21.4; KWallet
has not been tried.

Signing out, removing an account and every other code path never remove or rename `sessions.bin`, `db.key`, `secret-wrap.key`, the Keychain/libsecret item or the
Keystore alias. The one exception for the alias: an invalidated or corrupted Keystore key with nothing left under it is replaced.

## Migration without a re-login

Reads accept the previous formats: plaintext JSON (vault) or 32 raw bytes (key) on every platform, and raw DPAPI blobs on Windows. They are reported as "needs upgrade".

1. **Vault:** after a successful read of the primary file, the vault is rewritten once per process in the current format. The new bytes are written to a temp file, read back through
   the protector and compared (device id, entries, tokens) **before** the swap; any failure leaves the existing file byte-identical and the upgrade is retried at the next start.
   The previous generation is kept as `.bak`; a `.bak` that is still plaintext/legacy is deleted after the verified swap, one already in an envelope is kept.
2. **Database key:** (an older form is sealed with the server's value on the same occasion, see above) on the first `GetOrCreateDatabaseKeyAsync` per scope (or explicitly with `FileScopeKeyStore.RewrapAsync`) the file is rewrapped under the creation lock; the same 32 bytes are
   written, verified by reading back, and swapped in atomically. The key value never changes, so the local store and the media cache stay readable.
3. Order does not matter between the two; neither path runs on a file that could not be decoded.
