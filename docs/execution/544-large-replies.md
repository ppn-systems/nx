# 544 — A large list no longer cuts the client's connection

> **Type:** fix
> **Scope:** client connection
> **Depends on:** none; start from a `master` that holds 543 (PR #711)
> **Declared paths:** `socket/Nx.Socket/**`, `tests/socket/**`, `tests/server/Nx.Host.Tests/**`, `tests/server/Nx.Server.TestDoubles/**`, `docs/execution/544-large-replies.md`

## Findings

1. `SocketSession` builds `WebSocketTransportOptions` with a path and TLS only, so `MaxMessageSize` keeps Nalix's default of 1,048,576 bytes. When one server message is larger, Nalix's `WsFrameReader` throws and the connection ends. The client signs in again, asks for the same list and is cut again: the account cannot be used, and nothing on the screen says why.
2. The room list has no limit on the number of rooms. PR #606 measured `SyncRoomsReply` for 500 rooms: 386 KB with both previews at their maximum, 566 KB with long names as well, 1.32 MB with the longest topics too. Direct chats count as rooms and are never archived, so the list of one member only grows.
3. The administrative member list answers with up to 5,000 members (`MemberAdminService.MaxListedMembers`). At about 210 bytes a member it reaches the limit: long names, long addresses and more than one role are enough. That would lock the owner of a large organization out of the members page. This is an estimate from the wire fields; task 1 measures it.
4. The limit protects a client from the server it is connected to. After the key is pinned (D2) that server is trusted. Before that, the probe of an unknown server (`AllowTofuProbe`) is not, and it needs only a few small packets.
5. The server's own limit for what a client sends is a different setting and protects the server. It is right as it is.

## Tasks

1. Measure, by serializing the real reply types, every S2C reply and push that holds a list without a small fixed bound: at least the room list, the administrative member list, the member directory, the members of a room, the conversation list, the audit list and the figures per member. For each give the bytes per row for an ordinary row (Vietnamese name of 20 characters, 30-character address, one role) and for the largest row the rules allow, the bound on the number of rows and where it is enforced, and the number of rows that reaches 1 MiB. Put the table in the PR text.
2. Give a session with a pinned key an inbound limit of its own, a named constant in `Nx.Socket` with a comment that says what it was derived from. Start from 8 MiB and correct it if the table asks for another value. It stays below Nalix's bounds for a decompressed message and for a serialized one; name those bounds in the PR text.
3. A session that only probes an unknown server keeps the default limit or a lower one.
4. If one of the lists in task 1 can still pass the new limit with a number of rows an organization can really reach, do not raise the limit further: say so in the PR text, with the numbers, for a prompt of its own.

## Definition of done

- [ ] A host integration test over a real WebSocket: a member whose reply is larger than 1 MiB on the wire receives it whole, and the same connection answers a further request afterwards. The test checks the size that crossed the wire, so that compression cannot make it pass for the wrong reason. It fails with the default limit.
- [ ] A test that a probing session does not get the raised limit
- [ ] The table of task 1 in the PR text

## Constraints

- No wire change, no server limit changed, no paging added, no list cut short.
- No new environment variable and no user setting.
- The memory of a session that receives only small messages does not grow: Nalix starts with a small buffer and grows it. Confirm this by reading the package's code or by a measurement, and say which.

## Verification

- `tests/server/Nx.Host.Tests`, `tests/socket/Nx.Socket.Tests`, `tests/wasm/Nx.Web.Tests` (the portal uses the same session), `tests/architecture/Nx.Architecture.Tests`

## Out of scope

- Paging of the room list or of the member list
- The size of a stored room list on the device
- Nalix itself
