---
name: nalix-core
description: >-
  Use when writing or reviewing anything that touches Nalix in Nx: server hosting
  (NetworkApplication builder, WebSocket binding on /ws/, options), handshake/
  encryption/server key pinning, session resume, packet classes and opcodes (band
  table, wire compatibility), handlers and the Nx middleware order, ReplyAsync vs
  SendAsync, pooling/lifetime, fan-out groups, the Nx protocol-version handshake
  (WireHello), the Avalonia client SDK connection lifecycle (WebSocketSession) and
  reconnect, or the internal seam that keeps Nalix types out of domain code.
---

# Nalix Core — how Nx uses Nalix

Nalix (owner's .NET framework) is the only realtime/core transport. Every app command is a Nalix packet.
`satellites/Nx.Sidecar` is the only HTTP/ASP.NET Core surface (FB Messenger webhooks, S3 presign, and
`/healthz`) and is out of scope here; `satellites/Nx.Connector.Zalo` and
`satellites/Nx.Connector.Messenger` run as isolated processes communicating with `Nx.Host` via PostgreSQL
inbox/outbox tables + `LISTEN/NOTIFY` (+ periodic sweep).

## Non-negotiables

- **Nalix stays behind the seam.** Only the adapter layers (`server/Nx.Handlers` and `server/Nx.Host` on the
  server; `client/Nx.Socket` on the client) may reference `Nalix.*`. Domain, application, and UI layers
  (`Nx.Domain`, `Nx.Abstractions`, `Nx.Application`, `Nx.UI.*`, `Nx.Shell`) never reference `Nalix.*`.
  Contracts (`Nx.Contracts.*`) hold the shared packets, `*OpCode` constants, `OpStatus`, `MutationResult`,
  and `WireProtocol.Version`.
- **Opcodes come from one table.** All values live in per-module `*OpCode` static classes in `Nx.Contracts.*`
  as `const ushort` inside the module's band (table below). The packet's `StaticOpCode` and the handler's
  `[PacketOpcode]` reference the same const. `0x0000–0x00FF` is Nalix-reserved (`NALIX035`); never use it.
- **Wire shapes change together, in one PR (development phase).** Nalix's codec is positional with no length
  tolerance: a body one field short or long is rejected as malformed (`PacketRegistry.Deserialize`,
  `SerializationFailureException`). Until the first public release packets may be changed freely while handlers,
  clients, tests, the golden manifest and docs move in the same PR; `WireProtocol.Version` stays `1`. See
  [packets-and-opcodes.md](reference/packets-and-opcodes.md#wire-evolution--development-phase-rule) (also the
  `Reply`/`Event` suffix rule and the `Sync*`/`List*`/`Get*` verb convention).
- **Every connection says `WireHello` first.** After the Nalix handshake *or resume*, the first app packet is
  `WireHello` (`SharedOpCode.WireHello = 0x7F01`, frozen forever: `ProtocolVersion`, `ClientPlatform Platform`,
  `Build`). Until the server accepts it on *this* `ConnectionId`, `ProtocolGateMiddleware` rejects/disconnects
  every non-hello packet (`>= 0x0100`). There is **no** `SessionToken` in `WireHello` — authentication runs
  after `WireHello` succeeds. Resume restores Nalix state from a snapshot — never treat a resumed connection
  as negotiated or authenticated without `WireHello` and re-validating auth.
- **Strict version equality (`==`).** `WireProtocol.Version` (`public const ushort Version = 1;` in
  `Nx.Contracts.Common`) is compared strictly for exact equality (`==`), never `>=` or `min..max` ranges.
  On mismatch, the server sends `WireHelloReply` (`WireHelloStatus.VersionMismatch`) and disconnects.
- **Encrypt and pin, always.** Server: `UseSecureConnections(<explicit identity path on a persistent volume>)`.
  Client: `ServerPublicKey` = the key pinned in `IKnownHostStore` after the user confirmed the TOFU fingerprint, `AllowTofu = false`,
  `EncryptRequestsByDefault = true`. Every Nx handler carries `[PacketEncryption(true)]`.
- **Explicit policy on every handler:** `[PacketOpcode]`, `[PacketPermission]`, `[PacketEncryption(true)]`,
  plus `[PacketTimeout]` and `[PacketRateLimit]` where the defaults are wrong. `PermissionMiddleware` is
  fail-closed; a missing attribute is a denial, which is intended.
- **Request handlers reply exactly once.** Success or expected failure, reply with the typed response or
  `MutationResult` (`OpStatus`, `RequestOpCode`) via `context.Sender.ReplyAsync` (or return the packet). Never
  throw for an expected failure; unexpected exceptions are caught by `HandlerFaultMiddleware` (`110`).
- **`ReplyAsync` for responses and stream frames; `SendAsync`/broadcast only for unsolicited pushes.**
  `ReplyAsync` stamps the request `SequenceId` that `RequestAsync`/`StreamAsync` correlate on.
- **Pooled objects do not escape.** `IPacketContext<T>` returns to the pool when the handler returns; copy
  values out before any background work. Rent responses with `PacketFactory<T>.Acquire()` and dispose after
  send (`DisposeOnCompletionAsync`). On the client, `On<T>` disposes the packet after the callback by default —
  copy into an immutable Nx model inside the callback.
- **Organization isolation is structural.** Group names always embed the organization (`o:{organization}`, `o:{organization}/c:{channel}`);
  `OrganizationScopeMiddleware` (`100`) rejects any packet whose target organization ≠ the connection's bound organization. No cross-organization fan-out.
- **Native AOT and trimming hold.** Handlers are registered explicitly (`MapHandlers<T>()` /
  `MapHandlers(typeof(T))`), never by assembly scan. Nx metadata attributes on handler methods are read through
  `context.Attributes.GetCustomAttribute<T>()` (emitted by the source generator, no runtime reflection).

## Opcode bands (Nx-owned, uniqueness enforced by analyzer + band test)

| Band | Class & Project | Notes |
| :--- | :--- | :--- |
| `0x0000–0x00FF` | Nalix reserved | Handshake, control, session, time sync (`NALIX035`). Never assign. |
| `0x1000–0x13FF` | `IdentityOpCode` (`Nx.Contracts.Identity`) | Password sign-in, session authentication, sign-out, device sessions, member provisioning, roles, profiles, push-device registration, audit log. |
| `0x2000–0x2FFF` | `ChatOpCode` (`Nx.Contracts.Chat`) | Messages, channels, DMs, threads, reactions, receipts, pins, search, sync. |
| `0x4000–0x4FFF` | `OmnichannelOpCode` (`Nx.Contracts.Omnichannel`) | Conversations, assignment, distribution, tags, notes, quick replies, contacts. |
| `0x6000–0x63FF` | `StorageOpCode` (`Nx.Contracts.Storage`) | Presign requests, attachment metadata. Bytes travel over `Nx.Sidecar`. |
| `0x7F00–0x7FFF` | `SharedOpCode` (`Nx.Contracts.Common`) | `MutationResult = 0x7F00`, `WireHello = 0x7F01`, `WireHelloReply = 0x7F02`. |

Gaps between bands are unassigned reserve. Within a band: requests at even values, their response at `+1`;
server→client events in the band's upper half. Full rules: `reference/packets-and-opcodes.md`.

## Nx server middleware order (inbound ascending `[MiddlewareOrder]`)

| Order | Middleware | Owner | Purpose |
| :--- | :--- | :--- | :--- |
| -50 | `PermissionMiddleware` | Nalix (fixed) | Coarse `PermissionLevel` check, fail-closed. |
| 10 | `ProtocolGateMiddleware` | `Nx.Handlers` | Allows Nalix `< 0x0100`, `WireHello` (`0x7F01`), and negotiated connections; disconnects otherwise. |
| 50 | `RateLimitMiddleware` | Nalix (fixed) | Standard Nalix per-connection token buckets (`TokenBucketOptions.Partition = RateLimitPartition.Connection`) from `[PacketRateLimit]` plus a per-connection global bucket for packets without the attribute (`NX_RATE_LIMIT_CAPACITY` 64 / `NX_RATE_LIMIT_REFILL_PER_SECOND` 32), and a soft-only per-IP aggregate bucket sized `NX_RATE_LIMIT_ENDPOINT_AGGREGATE_MULTIPLIER` (100) x each limit. |
| 75 | `TimeoutMiddleware` | Nalix (fixed) | Bounds handler time via `[PacketTimeout]`. |
| 100 | `OrganizationScopeMiddleware` | `Nx.Handlers` | Bind/verify principal + organization; reject cross-organization targets; fine-grained permission checks. |
| 110 | `HandlerFaultMiddleware` | `Nx.Handlers` | Catches unhandled handler exceptions, logs with correlation ID, replies with fault `OpStatus`. |

Nalix's built-in orders are fixed by their attributes. Nx middleware slots in around them; do not subclass
the built-ins to re-order. Detail: `reference/handlers-and-middleware.md`.

- Packet rate limiters (`TokenBucketLimiter`, `PolicyRateLimiter`) are created per `Startup.BuildCore` and registered in `InstanceManager` (bucket first); the `ConnectionGuard` and its `ConnectionQuotaOptions` stay process-wide Nalix singletons, so a test that builds a second host with different quota settings must remove the `IConnectionGuard`/`ConnectionGuard`/`IProofOfWorkPolicy` registrations first.

## Decisions (with one-line rationale)

- **Transports:** WebSocket (`MapWebSocket<DefaultProtocol>()` on `/ws/` on server, `WebSocketSession` in
  `client/Nx.Socket` on client) is the **sole** realtime transport across all 4 client platforms (Windows,
  macOS, Android, iOS — the chat client has no Browser WASM head; the admin portal under `wasm/` is Blazor WebAssembly). *Works uniformly through Cloudflare Tunnel, L7 proxies,
  firewalls, and mobile NATs.*
- **TLS for WSS ends at the reverse proxy.** The Nalix WS listener has no TLS. Nalix AEAD still runs inside.
  *Pinning, not TLS, is what stops a fake server.*
- **App auth never depends on Nalix resume.** Resume is a latency optimisation (`SessionTtl` default 5 min,
  in-memory store, lost on restart). Auth runs explicitly after `WireHello` succeeds.
- **Errors:** domain/write failures → `OpStatus` in `MutationResult` or typed response. Transport/policy
  failures → Nalix `Directive` (FAIL + `ProtocolReason`). `Nx.Socket` maps both into one `NxResult`.
- **One `NetworkApplication` (`Nx.Host`) per process, one organization per node.** Groups/sessions are in-memory,
  single-process. Backplane seam = `IRealtimePublisher` + `IConnectionGroupRegistry`; do not build a backplane in v1.
- **No UDP/datagram in v1** (`MapDatagram` unused). Calls/media are out of scope.

## Anti-patterns

- Switching `TokenBucketOptions.Partition` back to `Endpoint` or raising per-connection capacity to office-sized numbers (the pre-14.4.4 NAT workaround).

- `ListenTcp`/`ListenWebSocket` (obsolete), or relying on `UseSecureConnections()` without a path (auto-generates
  a new identity in an empty container: every pinned client breaks).
- `AllowTofu = true` or pinning a key typed by the user. The key comes only from the TOFU probe the user confirmed (`IKnownHostStore`), never typed or pasted. The admin portal may also read `ServerPublicKeyHex` from its deployer-written configuration (`Server:PublicKeyHex`); without it the portal follows the same TOFU confirmation flow, and a user never types or pastes a key at runtime.
- Leaving `ConnectionQuotaOptions.MaxConnectionsPerIpAddress` at the Nalix default of 10 in production (one school = one IP); Nx sets it from `NX_MAX_CONNECTIONS_PER_IP` (default 600).
- Client `KeepAliveIntervalMillis = 0` (default) against server `IdleTimeoutMs = 60 000`: idle sockets get reaped.
- Storing "hello done"/auth state as a plain connection attribute: attributes are copied on resume.
- Retrying a non-idempotent request after timeout. `[PacketIdempotent]` is advisory only; Nx dedupe uses
  client-generated IDs (see the `chat-domain` skill).
- Long DB work in a handler without `[PacketTimeout]`: packets on one connection run strictly FIFO, so one
  slow handler stalls that client's typing, receipts and sends.
- Broadcasting with `BroadcastAsync` (all connections on the node). Use organization/channel/user groups.
- Raw-buffer broadcast overloads (`NALIX_NET001`): they bypass compression and encryption.

## Known Nalix gaps relevant to chat (Nx fills them in the `chat-domain` skill)

- No app-level ack, ordering across reconnects, or replay of missed pushes. A request in flight during a drop fails
  and is **not** replayed. Nx: per-conversation sequence numbers + `Sync(since)` after `WireHello` + auth.
- `[PacketIdempotent]` only gates client retry (analyzer `NALIX115`); the server does not dedupe. Nx: client
  message ID + server unique constraint.
- Groups (`InMemoryGroupStore`) and sessions (`InMemorySessionStore`) are single-process. Nx: organization-per-node.
- Resume restores Nalix's user group only; Nx organization/channel groups must be rejoined after `WireHello` + auth.
- SDK `RequestAsync` does not surface a server `Directive` FAIL; the caller sees a timeout (verify in
  `Nalix.SDK/Transport/Extensions/RequestExtensions.cs`). `Nx.Socket` correlates Directives itself; upstream fix TBD.
- The connection quota (`NX_MAX_CONNECTIONS_PER_IP`) is still per client address; rate limits are per connection (`RateLimitPartition.Connection`, Nalix 14.4.4) with a soft-only per-IP aggregate (`EndpointAggregateMultiplier`), so an office behind one NAT does not share buckets. `TokenBucketOptions.MaxTrackedEndpoints` must cover live connections x limited opcodes (Nx derives it from `NX_MAX_CONNECTIONS` x 256, clamped 100000..4000000) or new keys are denied. Nx adds per-account limits.

## Detail reference — load when needed

| Trigger | File |
| :--- | :--- |
| Server bootstrap, options tuning, identity key, proxies/TLS, quotas, DevOps endpoints | `reference/hosting-and-transports.md` |
| Defining/changing a packet, opcode allocation, wire evolution, nullable fields, streams | `reference/packets-and-opcodes.md` |
| Writing a handler or middleware, replies, errors, pooling, fan-out groups, seam types | `reference/handlers-and-middleware.md` |
| `WireHello`/`WireHelloReply`, strict `WireProtocol.Version` equality, upgrade prompts | `reference/protocol-version.md` |
| `Nx.Socket` in Avalonia (Windows, macOS, Android, iOS): connect, pin, `WireHello`, reconnect, UI threading | `reference/client-lifecycle.md` |
