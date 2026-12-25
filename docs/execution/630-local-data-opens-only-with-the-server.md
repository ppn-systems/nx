# Prompt 630: the data on a device opens only with the server's half of the key

- Type: `feat`
- Scope: `client`
- Depends on: 629 (`GetLocalDataKeyShare`, PR 810, about to merge), 622 and 623 (local store and key recovery, merged). In parallel: 625 (names, message box) and 627 (confirmation dialog); both touch `ui/Nx.UI.ViewModels/Workspace/`.
- Owner decision 2026-12-25: whoever an administrator locked must not read the data on the device any more, also without a network. The price is accepted: without a server nobody reads old messages.

**Declared paths**

```
app/Nx.Shell/, app/Nx.Desktop/, app/Nx.Android/, app/Nx.iOS/
socket/Nx.Socket.Sessions/
ui/Nx.UI.Core/, ui/Nx.UI.Storage/, ui/Nx.UI.ViewModels/, ui/Nx.UI.Components/Views/, ui/Nx.UI.Showcase/
tests/app/, tests/socket/
docs/client-secret-storage.md, AGENTS.md (one sentence in D17), .agents/skills/avalonia-client/SKILL.md
docs/execution/630-local-data-opens-only-with-the-server.md
```

## Findings

1. `FileScopeKeyStore` keeps the 32-byte data key of an account in `db.key`, wrapped by the operating system only. The database (`SqliteLocalWorkspaceStore`) and the media cache (`MediaDiskCache`) both ask `IScopeKeyStore.GetOrCreateDatabaseKeyAsync` for it.
2. `ServerConnectionGateway.RestoreAccountAsync` opens the store before `Resume`, "no network call is awaited here", and `AppShellViewModel.Restore` shows the cached rooms at once. So a locked member who stays offline reads everything.
3. Outside the store, in the clear or wrapped by the system only: `preferences.json` (last server, organization, e-mail), `known_hosts.json`, `sessions.bin`, `captures/`, the temporary folder of an opened video. Look at each and say in the PR body what personal data it holds.

## Decided

- `db.key` holds the data key sealed twice: AES-256-GCM under a key derived (HKDF-SHA256, with the scope in the info) from the server's share, and that wrapped by the operating system as today. The data key itself does not change, so the database and the media stay readable and nothing is re-encrypted.
- An existing `db.key` of the old form is rewritten in the new form at the first sign-in or resume that got the share, with the verified swap that exists; then no copy of the old form is left, neither `.bak` nor temporary files. Until then the old form opens nothing without a server either: the app never opens a store without a share.
- The share and the data key are in memory only, zeroed when the account closes, locks or signs out. Never on disk, in a log or in an exception.
- Start: the account is resumed first and its store opened after the server answered. Meanwhile the screen says that it is connecting; without an answer it says that a connection is needed to open the data, and goes on trying. The account rail may show the names of the accounts and of the organizations, no conversation, name of a person or count.
- An account that is open and has had no authenticated connection for 15 minutes (one constant) closes: drafts and queued messages are written first, then views, view models, store, media, viewer windows and the two secrets go, and the same screen is shown. It opens by itself after the next resume, on the conversation it left. The time counts through sleep and background, and is checked before anything is shown when the app comes back to the front; a wrong or changed clock must not lengthen it.
- A resume that the server refuses ends the account as today; nothing is shown before.
- A share that does not open the file (the server was set up anew, or restored from a backup older than the member's first request): as for a lost key, the files are set aside by a sign-in by hand and the data is loaded again; a restore sets nothing aside.
- Setting data aside after a lost key also takes `workspace.db.damaged` and `.new` along (`FileScopeKeyStore.MoveData` leaves them today, so a healthy new database could be rebuilt once).
- No answer, or a refusal, never deletes or sets aside anything.
- `IDeviceSessionSocketClient.GetLocalDataKeyShareAsync` answers `Refused` also for what passes (rate limit, fault): `Status` tells it apart. Only a refusal for the member's own state (`Forbidden`, `Unauthorized`) ends the waiting; everything else is tried again with the reconnect's pauses. A member who must change the password gets the value after the change.
- A tapped notification waits for the open. Notifications keep to what D17 allows.
- D17 gets: "The data on a device opens only with a value the server gives a member who is signed in, and closes after 15 minutes without a connection (amended 2026-12-25)."

## Definition of done

- [ ] Tests on the real files: old form rewritten and no old form left on disk; the new form does not open without the share, with another member's share, or with a changed byte; the media cache follows the same rule.
- [ ] Tests through the gateway and the shell: start without a network shows nothing of the store; start with a locked account; the server comes back; several accounts, one of them locked; 14:59 and 15:00; the return from sleep and from the background; a draft and a queued message survive a close and are sent after it; an open photo viewer and an open dialog close too; a push tapped while closed.
- [ ] A test that searches the memory-independent traces: no file under the data directory holds the share or the data key.
- [ ] Start with a server on the local machine: the time to the first shown list before and after, measured, in the PR body.
- [ ] The documentation page and the skill say how it works now.

## Constraints

Read `avalonia-client`, `identity-and-privacy`, `csharp-conventions` and `testing`. Signing out still deletes no local data (owner rule).

## Out of scope

A key per device, deleting data from afar, protection against someone who reads the memory of an open app, files a person saved elsewhere, a password for the workspace lock.
