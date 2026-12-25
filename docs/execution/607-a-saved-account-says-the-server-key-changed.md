# 607 — A saved account says that its server's key changed

> **Type:** fix (chat app, security)
> **Scope:** what a signed-in or restored account shows when the server no longer proves the pinned key
> **Depends on:** nothing. Start from `origin/master`.
> **Declared paths:**
> - `socket/Nx.Socket/Trust/`, `socket/Nx.Socket/Session/` (only to share the recognition of a key mismatch)
> - `socket/Nx.Socket.Sessions/`
> - `app/Nx.Shell/Services/Session/`, `app/Nx.Shell/Services/Connection/`
> - `ui/Nx.UI.Core/Abstractions/`, `ui/Nx.UI.Core/Models/WorkspaceConnectionState.cs`, `ui/Nx.UI.Core/Localization/`, `ui/Nx.UI.Core/Resources/`
> - `ui/Nx.UI.ViewModels/Workspace/Connection/`, `ui/Nx.UI.ViewModels/Workspace/WorkspaceViewModel.cs`
> - `ui/Nx.UI.Components/Views/WorkspaceView.axaml`
> - `ui/Nx.UI.Showcase/` (only if an interface member forces it)
> - `wasm/` (only if a shared type of `Nx.Socket.Sessions` forces it)
> - `tests/socket/`, `tests/app/Nx.UI.Tests/`, `tests/wasm/`
> - `docs/execution/607-a-saved-account-says-the-server-key-changed.md`

## Findings (by reading)

1. On the choose-server screen `ServerProbeClient` recognizes a key mismatch (`IsKeyMismatchFailure`) and the user reads `ErrorHostKeyChanged*`.
2. An account that is signed in or restored connects through `SessionLifecycle.AttemptAsync`. There every transport failure is `AttemptKind.Unreachable` (`IsUnanswered`), so a mismatch is retried for ever and the window only says "Reconnecting…". The user waits, restarts, and is never told that somebody may be answering in the server's place, or that the server was reinstalled.

## Decided

1. A key mismatch is recognized in one place, used by the probe and by the session transport, and becomes its own outcome of the transport's connect. What Nalix offers to recognize it is looked up first: a typed error if there is one, else the message check that exists today, with a test against a real `SocketSession` and a server with another key, so that a changed text in Nalix is noticed.
2. The session tells the app about it as a state of its own beside "reconnecting". The workspace shows, in place of the "Reconnecting…" banner, that the identity of the server changed, that the app does not connect to protect the account, and to contact the administrator. Vietnamese and English; use the existing texts where they fit. The cached content stays readable, as when offline.
3. D2 holds: no way to accept the new key from here, no override, and nothing is sent on that connection: neither the session token nor anything else.
4. The app keeps trying with the usual backoff, so that it recovers by itself when the right server answers again. The message goes away when a connection succeeds. A later plain network failure does not replace the message with "Reconnecting…": the last thing the server proved still holds until it proves otherwise.
5. A sign-in with a password on a server whose key changed after the probe gives the same message as the probe, not "server unreachable".
6. The stored account and the pinned key are not deleted.
7. The portal uses the same session library: its behaviour stays as it is unless it gets the right message for free; say in the PR which.

## Definition of done

- Session tests: a mismatch at restore and at reconnect gives the new state; the token is never sent; recovery after the right key answers; a network failure after a mismatch keeps the state; a plain network failure alone stays "reconnecting".
- A headless view test: the banner shows the right text in each state, through the real session wiring of `Nx.Shell`.
- The existing probe tests pass.

## Constraints

Prompts 601, 603 and 606 are open; 608 and 609 run in parallel. All add texts to the same resource files: put new entries next to related ones.

## Verification

`dotnet test` on the socket, UI, portal view model and architecture test projects; `dotnet build` of `app/Nx.Desktop`.

## Out of scope

- A way to forget a server and confirm a new key (owner question).
