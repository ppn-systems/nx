# 873 — A read that was under way when the connection broke is sent once more on the next one

> **Type:** fix
> **Scope:** `client`
> **Depends on:** 867 merged (it marks the reads that write nothing and holds the list in one test).
> **Declared paths:**
> - `socket/**`, `tests/socket/**`
> - `tests/server/Nx.Host.Tests/Protocol/**`
> - `tests/app/Nx.UI.Tests/**`: only tests of what an offline screen shows
> - `tests/architecture/Nx.Architecture.Tests/**`
> - `.agents/skills/wire-and-handlers/**`

**Skills:** `wire-and-handlers`, `identity-and-privacy`, `avalonia-client`, `testing`, `csharp-conventions`.

## Context

On a phone the connection breaks often. Prompt 867 found that a request with the idempotent mode is sent again after a timeout or a rate limit only, and always on the same connection. When the connection breaks, the request ends at once with a `NetworkException`, the person sees an error or an empty list, and has to open the screen again although the app is connected again a moment later. The evidence is in https://github.com/ppn-systems/nx/issues/1164.

## Work

1. Give `RequestRetryMode` a value of its own for a pure read. Move to it the reads that 867 found to write nothing. The repeated writes (`SendMessage`, `CreatePoll`, `MarkRoomRead`, `MarkConversationRead`, `ImportCustomers` and any other request that is idempotent only by its key) keep the present mode and are never sent on a second connection.
2. In `SocketSession`, a pure read that ends because the connection was lost waits for the next connection of the same session object and is sent once more, once only, inside the deadline the request already has.
3. It is sent only when the next connection is signed in as the same member of the same organization on the same pinned server key as the first. In every other case, and after a sign-out, a lock of the app or a dispose, it ends with the error of today.
4. A read that starts while there is no connection fails at once as today, so that an offline screen shows its stored content without waiting.
5. A cancelled caller ends the wait at once. No lease of a packet is returned to the pool while it may still be sent.

Look first at what reloads by itself after a reconnect (`Reconnected` in the view models). Where a screen already loads again, the repeat must not make it load twice in a row; name these places and what you did.

6. The list test (`SocketRequestRetryTests`) leaves out `SocketSession.cs` and `ISocketRequestChannel.cs` by name. Scan them too, so that a request written there has to take a side.

## Constraints

- Nothing that writes, an audit row included, is ever sent twice. In doubt a request keeps its present mode.
- The repeat never goes to a connection whose server key has not been proved (D2) or whose hello has not been answered (D5).
- No answer of one member reaches a screen of another.
- No packet, opcode or text a person reads changes.
- No test is deleted or weakened. `SocketSession_ARequestBeingRetriedWhileTheReconnectStalls_NeverReachesTheUnprovedConnection` stays as it is.
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue, not an ad-hoc change.

## Definition of done

- [ ] A test against the in-process host closes the connection while a list of members is on its way, lets the reconnect succeed, and the caller gets the list; the server saw the request twice
- [ ] The same test for an audited read and for a sent message: one request, and the error of today
- [ ] Tests: another member signed in meanwhile; signed out meanwhile; no connection comes back in time; the caller cancels while it waits; the connection breaks a second time
- [ ] A test shows that a read without a connection fails at once
- [ ] The list test of 867 tells the three groups apart: pure read, repeated only on the same connection, never repeated
- [ ] The test projects of every changed project and the architecture tests pass on the final code; the pull request names what only CI can run

## Verification

Build each changed project and run its test project with `-c Release`, one command at a time, then `tests/architecture/Nx.Architecture.Tests`. Without Docker add `--filter "Category!=Integration"` and say so.

## Out of scope

- Keeping writes for later while offline. The reconnect itself and its waiting times. Everything under `wasm/`; the portal uses the same session, so its tests are run.
