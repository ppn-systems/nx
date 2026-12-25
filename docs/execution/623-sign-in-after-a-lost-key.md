# 623 — client: a member can sign in again after the device lost its key, and a damaged list of trusted servers loses no trust

- **Type:** fix
- **Scope:** client (secret storage, sign-in, trusted servers)
- **Depends on:** none
- **Declared paths:**
  - `app/Nx.Shell/Platform/FileSessionTokenVault.cs`, `app/Nx.Shell/Platform/Protection/**`
  - `app/Nx.Android/Security/AndroidKeystoreSecretProtector.cs`
  - `app/Nx.Shell/Services/Connection/ServerConnectionGateway.cs`, `app/Nx.Shell/ShellApplication.cs` (wiring only)
  - `socket/Nx.Socket.Sessions/**` (vault contract and sign-in)
  - `ui/Nx.UI.Storage/AtomicJsonFileStore.cs`, `ui/Nx.UI.Storage/Trust/JsonFileKnownHostStore.cs`
  - `ui/Nx.UI.Storage/LocalStore/FileScopeKeyStore.cs`, `ScopeKeyUnavailableException.cs`, `ui/Nx.UI.Storage/EphemeralScopeKeyStore.cs`
  - `ui/Nx.UI.Core/Abstractions/IKnownHostStore.cs`, `IServerConnectionGateway.cs`, `ui/Nx.UI.Showcase/Fakes/InMemoryKnownHostStore.cs`, `ui/Nx.UI.Showcase/ShowcaseServerConnectionGateway.cs`
  - the sign-in and choose-server view models, only to show a failure; `ui/Nx.UI.Core/Resources/Strings.resx`, `Strings.en.resx`, `ui/Nx.UI.Core/Localization/LocalizationService.Strings.cs`
  - `docs/client-secret-storage.md`, `.agents/skills/avalonia-client/SKILL.md` (the one rule on a lost wrap key)
  - `tests/app/Nx.UI.Tests/**`, `tests/socket/**`

## Findings (read on `origin/master` 085cf6be; nothing was reproduced)

1. **After the key of the operating system is lost, nobody can sign in on that device again.** The wrap key is `ThisDeviceOnly`; the files under the app's data directory move with a backup to a new iPhone or Mac. There:
   - `FileSessionTokenVault.Load` cannot decrypt `sessions.bin` and quarantines it; `sessions.bin.bak` and every `scopes/*/db.key` stay.
   - `SessionLifecycle` asks for the device id before it signs in; `Save` protects the new vault; `WrapKeySecretProtector.GetKeyForWrite` refuses to create a key because `ProtectedDataProbe` finds the old files; the `CryptographicException` ends in `ServerConnectionGateway` as `InvalidRequest`.
   - Every attempt fails the same way, with a text that blames the request. `AndroidKeystoreSecretProtector.GetOrCreateKey` has the same guard.
   - `docs/client-secret-storage.md` promises that the client then "lets the user sign in again".
2. **A database key that can never be read again leaves its account without a store for good.** `OpenLocalStoreAsync` turns a permanent `ScopeKeyUnavailableException` into an in-memory store at every start (also on Windows, when DPAPI cannot open the file any more), so drafts and unsent messages are lost at each restart.
3. **An unreadable `known_hosts.json` signs every account out and forgets every pin.** `AtomicJsonFileStore` answers a read error or damaged JSON with an empty list; `RestoreAsync` then finds no pin and deletes the stored session of each account; the next `SaveAsync` writes the empty list back. A server whose key changed is afterwards offered as a new one instead of stopping (D2). The writes are not flushed to disk before the rename.

## Decided

**A lost key**
- The rule stays that no key is made while protected data exists. What changes: when the key is **permanently** gone (the store answers that it is absent, or the platform says that it is invalidated), a sign-in that the member makes by hand with a password first sets aside what that key protected: `sessions.bin`, its `.bak`, each `db.key` of that scheme and key source, and the local database and media that such a `db.key` opened. They are renamed, never deleted. Then a new key is made and the sign-in goes on, and the member stays signed in after a restart.
- Never at start, in a restore or in the background, and never when the store is locked, unreachable or answers with any other error: that stays "try again later", writes nothing, and the sign-in screen says so in its own words instead of `InvalidRequest`.
- Setting aside comes as late as possible: after the server is connected and only when the vault cannot be saved otherwise. If it stops half way, the next attempt finishes it.
- Files that another key still opens stay where they are (the Linux fallback next to a keyring).
- A scope whose `db.key` alone is permanently unreadable, with a working key: set aside the same way at a sign-in by hand for that account, and a new key is made for it.
- One set-aside generation is kept per file, the newest. Update the document and the one rule in the skill to say this, no longer than now.

**Trusted servers**
- The list tells "absent" from "cannot be read". A read error (I/O, access) reaches the caller: a restore keeps the stored session and is tried again later, choosing a server shows a failure, and nothing is written.
- Damaged JSON: the file is set aside, and the pins are rebuilt from the stored accounts, whose vault entries hold the address and the key the member confirmed. A server without a stored account is asked for again. If the vault cannot be read either at that moment, nothing is rebuilt or overwritten yet.
- No path connects to, or trusts, a key that the member has not confirmed; a pin that differs from the vault's stays the hard stop it is.
- A write is flushed to disk before the rename, for every user of `AtomicJsonFileStore`; the other users keep their defaults on a read error.

## Definition of done

- [ ] With a wrap key gone and vault, `.bak` and two `db.key` files present: a password sign-in succeeds through the real gateway, vault and stores, the account restores after a restart, the old files still exist under other names, and a draft of the new store survives a restart.
- [ ] The same start without a sign-in changes no file. A transient failure at every step changes no file, shows its own text, and the next attempt works with the old data.
- [ ] A sign-in with a wrong password, or to a server that does not answer, sets nothing aside if the order allows it; if the device id is needed first, the pull request says so and why it is harmless.
- [ ] An interruption between any two renames is finished by the next sign-in.
- [ ] The Android protector follows the same rule; it is compiled only in CI, so what can be tested is outside the Java calls.
- [ ] A `known_hosts.json` that cannot be read, is cut off, or is empty: no stored session is deleted, the pins of the stored accounts are back, a changed server key still stops, and an unknown server is still probed and confirmed.
- [ ] Each new test fails when its production line is reverted.

## Constraints

- No token, key, address or member name in a log or an exception text.
- D2 as written; the skills `avalonia-client` and `identity-and-privacy`.

## Verification

```bash
dotnet build tests/app/Nx.UI.Tests/Nx.UI.Tests.csproj -c Release -p:EnableSourceLink=false -p:EnableSourceControlManagerQueries=false
dotnet test tests/app/Nx.UI.Tests/Nx.UI.Tests.csproj -c Release --no-build --verbosity minimal
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
dotnet build app/Nx.Desktop/Nx.Desktop.csproj -c Release -p:EnableSourceLink=false -p:EnableSourceControlManagerQueries=false
```

Also the test projects under `tests/socket/` that cover what you change.

## Out of scope

- Excluding files from a device backup; a "forget this server" button; a damaged database whose key works (prompt 622).
