---
name: wire-and-handlers
description: >-
  How to add or change a Nalix packet, opcode, nested wire DTO, contract enum,
  packet handler, middleware or socket client in Nx: the files that must
  change together, the three golden files and how each is updated, C2S bounds,
  frozen packets, handler attributes and replies. Use for any change under
  contracts/, server/Nx.Handlers, server/Nx.Host dispatch or socket/Nx.Socket,
  and when a wire, parity or contract-usage test fails. Not for SQL or stores.
---

# Wire contracts and handlers

Owner decisions that apply: D1 (Nalix packets only), D5 (version equality), D13 (one packet per verb).

## Development-phase rule (owner decision)

Until the first public release, packets, fields, opcodes and names may change freely. `WireProtocol.Version` stays `1` and is not bumped per change. In exchange, one PR changes everything together: contract, handler, socket client, readers, tests and golden files. The codec is positional and strict, so server and clients never run with different shapes.

Frozen forever: `WireHello`, `WireHelloReply`, `MutationResult`. A change to them, to the handshake or to cryptography is a breaking change that needs the owner first.

A retired opcode value stays as a comment in its `*OpCode` class and is not reused.

## Files that change together

Adding or changing a packet touches, in this order:

1. The packet in `contracts/Nx.Contracts.<Module>/<Area>/C2S/` or `S2C/`. The namespace equals the folder and ends in `C2S` or `S2C`. S2C names end in `Reply` or `Event`; C2S names do not. That is why the writes of quick replies carry `Template` (`UpsertQuickReplyTemplate`, `DeleteQuickReplyTemplate`): a C2S name may not end in `Reply`.
2. A constant in the module's `*OpCode` class, inside the module's band (stated in the class comment; `0x0000–0x00FF` belongs to Nalix). Convention for new opcodes: request even, its reply at request + 1, unsolicited events in the upper half of the band. A mutation without payload has no reply opcode; it answers with the shared `MutationResult`.
3. The handler method in `server/Nx.Handlers/<Area>/`, and for a new handler class one line `builder.MapHandlers(() => new XHandlers(...))` in the `MapHandlers` of its area, `server/Nx.Host/Composition/<Area>Composition.cs` (`Identity`, `Chat`, `Storage`, `Omnichannel`). The parity test searches for the literal text `new XHandlers(`. A new service is a member of `HostServices` that the `Compose` of the same file builds from the stores; `PostgresHostServicesTests` (no Docker) composes the services of the PostgreSQL host and names one that is left null. A test builds its host with `TestHost.Build`.
4. The sender in `socket/Nx.Socket` (one `I<Feature>SocketClient` in `<Area>/Abstractions`, one implementation) and a reader for every new field on the receiving side. `ContractUsageStructureTests` fails when a packet is not used by production code on both sides, or an S2C field is never read by a client, or a C2S field never by the server.
5. The golden files (below) and a filler in `PacketRoundTripTests` for every new packet or nested DTO.
6. If the client UI consumes it: the Shell service, the `I*WorkspaceSession` interface and `FakeWorkspaceSession` (see `avalonia-client`).

Run after any wire change: `tests/contracts/Nx.Contracts.Tests`, `tests/server/Nx.Host.Tests` (`WireHandlerParityTests` needs no Docker), `tests/socket/Nx.Socket.Tests`, `tests/architecture/Nx.Architecture.Tests`.

## Golden files in `tests/contracts/Nx.Contracts.Tests`

| File | Covers | Update |
|:--|:--|:--|
| `wire-manifest.v1.txt` | every packet, one line each, sorted by opcode | by hand; the failing assertion prints expected and actual |
| `wire-dto-manifest.v1.txt` | nested DTOs and every public enum of a contracts assembly | by hand; adding an enum value changes it |
| `c2s-bounds.v1.txt` | the bound of every C2S string and array | run the bounds test with `NX_WRITE_C2S_BOUNDS_GOLDEN=1` |

Review the golden diff like code: it is the wire change.

## Packet rules

- Every wire member carries `[SerializeOrder(n)]`; orders are unique and contiguous from 0, so removing a field renumbers the rest. Treat a property without the attribute as serialized too: a packet holds wire members only.
- Types: ids are `Guid`, timestamps are `long` Unix milliseconds (`...AtUnixMs`), enums have an explicit underlying type and explicit values. Absent means `Guid.Empty`, `0` or `string.Empty`; never `DateTime`, never nullable.
- Every C2S `string`, `T[]` and `string[]` has a `public const int Max<Property>` and the packet implements `IPacketValidatable` with `WireBounds`. Null fails. The dispatcher validates before middleware runs, so handlers do not validate again. Other collection shapes are not supported until the bounds test is extended.
- No packet carries an organization id as authority (D9). The organization comes from the authenticated connection.
- Binary media never travels in packets; it goes through presigned URLs (D7).
- `OpStatus` is the shared result vocabulary. Map a new failure onto an existing value or put a field in a typed reply; a new value changes every client.

## Handler rules

- Shape: `[PacketHandler("Nx.<Module>.<Area>")] public sealed class XHandlers` with an `internal` constructor and one public method per opcode taking `IPacketContext<TPacket>`.
- Each method carries `[PacketOpcode]`, `[PacketPermission]`, `[PacketEncryption(true)]`, `[PacketRateLimit]` and `[PacketTimeout]`. `WireHandlerParityTests` enforces all five.
- Fine-grained permission: `[RequirePermission(Permissions.<Node>)]`. When the service checks instead and refuses in a typed reply, `[PermissionCheckedByService(Permissions.<Node>, ...)]`, which enforces nothing and no test compares with the service, so change it with the service. Anything else needs an entry with a reason in `s_handlersWithoutRbacNode` of `WireHandlerParityTests`. A denial is a `FAIL` directive for every reply shape; the socket session returns it as the status of a mutation and throws `RequestRejectedException` for a typed request.
- Reply through `PacketReplies` (`ExecuteAuthenticatedMutationAsync`, `ExecuteAuthenticatedReplyAsync`). Copy what you need out of `context.Packet` first and pass `static` lambdas: packet and context return to the pool when the handler returns. One request, exactly one reply. An expected failure is an `OpStatus`, not an exception.
- A handler method and a middleware's `InvokeAsync` allocate nothing themselves (`NALIX037`): a copy of a packet or result array, or a wire object, is made in a wire mapper (`server/Nx.Handlers/Mapping`) or a private static helper. Do not rent or cache it: it outlives the pooled packet.
- Unsolicited pushes go through the notifier classes in `server/Nx.Handlers/Realtime/Notifiers` to a named group. Group names come only from `RealtimeGroupNames` and always contain the organization id. Never broadcast to every connection.
- Negotiation and sign-in state live in `ConnectionRegistry`, keyed by connection id. A client signs in again on every connection, resumed or not.
- Middleware order is fixed in `server/Nx.Host/Composition/DispatchPipeline.cs`. The policy attributes do nothing without their middleware, and no middleware compares organizations: isolation is the `RequestContext` you pass on to services and SQL.

## Socket client rules

- Nx owns reconnect (`socket/Nx.Socket.Sessions`); the SDK's own reconnect stays off. That project references neither Nalix nor UI.
- Only a request that is safe to repeat is repeated: a read that writes nothing, a write that ends in the same state when applied twice, or a send the server deduplicates by its client id (`SendMessage`, `CreatePoll`). Other requests are sent once. A read that writes anything is never repeated: an audit row, a counter that can lock somebody out, a default row.
- `Idempotent` sends again after a timeout or a retryable rejection, on the same connection only. `PureRead` does that too and, when its connection is lost, sends once more on the next connection of the same `SocketSession` that is signed in as the same member, within the same deadline. A write is never `PureRead`. A sign-in by password, a sign-out, a refused resume and dispose end the wait; a lock of the app does not reach the socket.
- A read that a screen sends again by itself after a reconnect, and would then load twice, stays `Idempotent`: the workspace's lists, the open conversation, the inbox page, the care card. Look for `Reconnected`, `WorkspaceConnection` and the `resync` of `WorkspaceViewModel` before choosing `PureRead`.
- A typed request goes through `RequestPooledAsync` with its retry mode written at the call. `SocketRequestRetryTests` in `Nx.Architecture.Tests` lists every typed request as a pure read, repeated on the same connection only (with its reason), a read sent once (with its reason) or a write; a new one fails until it is listed. Read the handler, the service and the store before listing it as a read: the test cannot tell.
- Where the answer carries a status, a refusal becomes that status through `RequestRefusal.AsAnswerAsync`.
- A reply is disposable (`using`); a push callback copies into a snapshot before it returns. UI code sees snapshots and outcomes, never packets.
- TOFU is switched on only inside `ServerProbeClient` (D2). Trap: Nalix `TransportOptions.AllowTofu` defaults to `true`, so options that set only the pinned key still trust an unknown key on first use. Every normal session sets `AllowTofu = false` explicitly together with the pinned key.

## Host facts that look like bugs and are not

- Rate limiting is partitioned per connection, with a generous per-address allowance, because a whole school or office arrives from one address.
- The server identity key file must persist; a new key breaks every pinned client (see `deploy-and-ci`).
- TLS ends at the reverse proxy; the listener itself is plain WebSocket and authenticity comes from the pinned key. Native clients send no `Origin`, so a missing one is allowed, and browser origins are restricted by `NX_WS_ALLOWED_ORIGINS`.
- The transport is WebSocket only: there is deliberately no TCP listener (D1).
