---
name: nalix-core
description: >-
  Use when writing or reviewing anything that touches Nalix in Nx: server hosting
  (NetworkApplication builder, TCP/WebSocket bindings, options), handshake/encryption/
  server key pinning, session resume, packet classes and opcodes (band table, wire
  compatibility), handlers and the Nx middleware order, ReplyAsync vs SendAsync,
  pooling/lifetime, fan-out groups, the Nx protocol-version handshake (NxHello), the
  Avalonia client SDK connection lifecycle (native TCP + Browser WASM WebSocket) and
  reconnect, or the internal seam that keeps Nalix types out of domain code.
---

# Nalix Core — how Nx uses Nalix

Nalix (owner's .NET framework, source `E:\Cs\nalix`) is the only realtime/core transport. Every app
command is a Nalix packet. The single HTTP sidecar (webhooks, file presign, server discovery) is out of
scope here. Facts below were verified against Nalix `src/` and `samples/` (Dec 2026); when a fact is marked
"verify", re-check the named file before relying on it.

## Non-negotiables

- **Nalix stays behind the seam.** Only the adapter layer (`Nx.Realtime.*` server, `Nx.Client.Sdk.Transport`
  client) may reference `Nalix.*`. Domain/application code sees `NxRequestContext`, `IRealtimePublisher`,
  `INxConnection` — never `IConnection`, `IPacketContext<T>`, `PacketScope<T>`, `PermissionLevel`. Packets
  (`Nx.Protocol`) are the one shared exception, and only the adapter maps them to/from domain commands.
- **Opcodes come from one table.** All values live in `Nx.Protocol` as `const ushort` in `NxOpCodes.<Module>`
  inside the module's band (table below). The packet's `StaticOpCode` and the handler's `[PacketOpcode]`
  reference the same const. `0x0000–0x00FF` is Nalix-reserved (`NALIX035`); never use it.
- **A shipped packet's wire shape is frozen.** Nalix's codec is positional with no length tolerance: a body
  one field short or long is rejected as malformed (`PacketRegistry.Deserialize`, `SerializationFailureException`).
  Appending a field is safe only before the packet ships in a released protocol version. After that, a change
  = new packet type + new opcode, gated by the negotiated Nx protocol version.
- **Every connection says NxHello first.** After the Nalix handshake *or resume*, the first app packet is
  `NxHello` (frozen forever). Until the server accepts it on *this* `ConnectionId`, the protocol gate drops
  every non-hello packet. Resume restores `Level`/`UserId`/attributes from a snapshot — never treat a resumed
  connection as authenticated without re-validating the token in NxHello.
- **Encrypt and pin, always.** Server: `UseSecureConnections(<explicit identity path on a persistent volume>)`.
  Client: `ServerPublicKey` = key from the EYC-verified server record, `AllowTofu = false`,
  `EncryptRequestsByDefault = true`. Every Nx handler carries `[PacketEncryption(true)]`.
- **Explicit policy on every handler:** `[PacketOpcode]`, `[PacketPermission]`, `[PacketEncryption(true)]`,
  plus `[PacketTimeout]` and `[PacketRateLimit]` where the defaults are wrong. Permission middleware is
  fail-closed; a missing attribute is a denial, which is intended.
- **Request handlers reply exactly once.** Success or failure, reply with the typed response carrying
  `NxStatus` via `context.Sender.ReplyAsync` (or return the packet). Never throw for an expected failure:
  Nalix logs and drops the exception, and the client waits until timeout.
- **`ReplyAsync` for responses and stream frames; `SendAsync`/broadcast only for unsolicited pushes.**
  `ReplyAsync` stamps the request `SequenceId` that `RequestAsync`/`StreamAsync` correlate on.
- **Pooled objects do not escape.** `IPacketContext<T>` returns to the pool when the handler returns; copy
  values out before any background work. Rent responses with `PacketFactory<T>.Acquire()` and dispose after
  send (`DisposeOnCompletionAsync`). On the client, `On<T>` disposes the packet after the callback by default —
  copy into an immutable Nx model inside the callback.
- **Org isolation is structural.** Group names always embed the org (`o:{org}`, `o:{org}/c:{channel}`); the
  org-scope middleware rejects any packet whose target org ≠ the connection's bound org. No cross-org fan-out.
- **Native AOT and trimming hold.** Handlers are registered explicitly (`MapHandlers<T>()` /
  `MapHandlers(typeof(T))`), never by assembly scan. Nx metadata attributes on handler methods are read through
  `context.Attributes.GetCustomAttribute<T>()` (emitted by the source generator, no runtime reflection).

## Opcode bands (Nx-owned, uniqueness enforced by analyzer + band test)

| Band | Module | Notes |
| :--- | :--- | :--- |
| `0x0000–0x00FF` | Nalix reserved | Handshake, control, session, time sync. Never assign. |
| `0x0100–0x01FF` | `System` | `NxHello`/`NxWelcome`/`NxReject` (frozen), server notices, NxError push. |
| `0x1000–0x13FF` | `Auth` | IdP sign-in exchange, token refresh, device sessions, sign-out. |
| `0x2000–0x2FFF` | `Chat` | Messages, channels, DMs, threads, reactions, receipts, pins, search, sync. |
| `0x3000–0x33FF` | `Presence` | Presence, typing, activity. |
| `0x4000–0x4FFF` | `Omnichannel` | Conversations, assignment, distribution, tags, notes, quick replies, contacts. |
| `0x5000–0x57FF` | `Admin` | Org settings, members/invites, roles, audit queries. |
| `0x6000–0x63FF` | `Files` | Presign requests, attachment metadata. Bytes travel over the HTTP sidecar. |
| `0x7000–0x70FF` | `Notify` (TBD) | Push token registration, notification preferences. Confirm owner. |
| `0xF000–0xFEFF` | Dev/diagnostics | Debug builds only; a release build fails if any is mapped. |

Gaps between bands are unassigned reserve. Within a band: requests at even values, their response at +1;
server→client events in the band's upper half. Full rules: `reference/packets-and-opcodes.md`.

## Nx server middleware order (inbound ascending `[MiddlewareOrder]`)

| Order | Middleware | Owner | Purpose |
| :--- | :--- | :--- | :--- |
| -100 | `NxProtocolGateMiddleware` | Nx | Only `NxHello` before hello accepted on this `ConnectionId`; drop opcodes above the negotiated version. |
| -50 | `PermissionMiddleware` | Nalix (fixed) | Coarse `PermissionLevel` check, fail-closed. |
| -40 | `NxOrgScopeMiddleware` | Nx | Bind principal + org; reject cross-org targets; Nx fine-grained `[NxRequire]`. |
| 50 | `RateLimitMiddleware` | Nalix (fixed) | Per-IP token bucket (IP + opcode/policy). Keep generous: schools share one NAT IP. |
| 60 | `NxUserRateLimitMiddleware` | Nx | Per-account/device buckets — the real abuse control. |
| 75 | `TimeoutMiddleware` | Nalix (fixed) | Bounds handler time via `[PacketTimeout]`. |
| outbound-always | `NxAuditMetricsMiddleware` | Nx | Metrics + audit; runs even when the handler throws. |

Nalix's built-in orders are fixed by their attributes. Nx middleware slots in around them; do not subclass
the built-ins to re-order. Detail: `reference/handlers-and-middleware.md`.

## Decisions (with one-line rationale)

- **Transports:** TCP for desktop/mobile, WebSocket for Browser. Native clients fall back to WSS on 443 when
  TCP fails twice in a row. *School/enterprise firewalls often block non-443 ports.*
- **TLS for WSS ends at the reverse proxy.** The Nalix WS listener has no TLS. Nalix AEAD still runs inside.
  *Pinning, not TLS, is what stops a fake server.*
- **App auth never depends on Nalix resume.** Resume is a latency optimisation (`SessionTtl` default 5 min,
  in-memory store, lost on restart). The Nx session token in NxHello is the source of truth.
- **Errors:** domain failures → `NxStatus` in the typed response. Transport/policy failures → Nalix `Directive`
  (FAIL + `ProtocolReason`). The client wrapper maps both into one `NxResult`.
- **One `NalixHost` per process, one org per node.** Groups/sessions are in-memory, single-process. Backplane
  seam = `IRealtimePublisher` + `IConnectionGroupRegistry`; do not build a backplane in v1.
- **No UDP/datagram in v1** (`MapDatagram` unused). Calls/media are out of scope.

## Anti-patterns

- `ListenTcp`/`ListenWebSocket` (obsolete), or relying on `UseSecureConnections()` without a path (auto-generates
  a new identity in an empty container: every pinned client breaks).
- `AllowTofu = true` or pinning a key typed by the user. The key comes only from the EYC-verified record.
- Keeping default `ConnectionQuotaOptions.MaxConnectionsPerIpAddress = 10` in production (one school = one IP).
- Client `KeepAliveIntervalMillis = 0` (default) against server `IdleTimeoutMs = 60 000`: idle sockets get reaped.
- Storing "hello done"/auth state as a plain connection attribute: attributes are copied on resume.
- Retrying a non-idempotent request after timeout. `[PacketIdempotent]` is advisory only; Nx dedupe uses
  client-generated IDs (see the chat-domain skill).
- Long DB/EYC work in a handler without `[PacketTimeout]`: packets on one connection run strictly FIFO, so one
  slow handler stalls that client's typing, receipts and sends.
- Broadcasting with `BroadcastAsync` (all connections on the node). Use org/channel/user groups.
- Raw-buffer broadcast overloads (`NALIX_NET001`): they bypass compression and encryption.

## Known Nalix gaps relevant to chat (Nx fills them in the chat-domain skill)

- No app-level ack, ordering across reconnects, or replay of missed pushes. A request in flight during a drop fails
  and is **not** replayed. Nx: per-conversation sequence numbers + `Sync(since)` after every NxHello.
- `[PacketIdempotent]` only gates client retry (analyzer `NALIX115`); the server does not dedupe. Nx: client
  message ID + server unique constraint.
- Groups (`InMemoryGroupStore`) and sessions (`InMemorySessionStore`) are single-process. Nx: org-per-node.
- Resume restores Nalix's user group only; Nx org/channel groups must be rejoined after NxHello.
- SDK `RequestAsync` does not surface a server `Directive` FAIL; the caller sees a timeout (verify in
  `Nalix.SDK/Transport/Extensions/RequestExtensions.cs`). Nx client correlates Directives itself; upstream fix TBD.
- Rate limiting and connection quotas are per IP only. Nx adds per-account limits.

## Detail reference — load when needed

| Trigger | File |
| :--- | :--- |
| Server bootstrap, options tuning, identity key, proxies/TLS, quotas, DevOps endpoints | `reference/hosting-and-transports.md` |
| Defining/changing a packet, opcode allocation, wire evolution, nullable fields, streams | `reference/packets-and-opcodes.md` |
| Writing a handler or middleware, replies, errors, pooling, fan-out groups, seam types | `reference/handlers-and-middleware.md` |
| NxHello/NxWelcome, version range negotiation, feature flags, upgrade prompts | `reference/protocol-version.md` |
| Client SDK in Avalonia (WASM + native): connect, pin, hello, reconnect, UI threading | `reference/client-lifecycle.md` |
