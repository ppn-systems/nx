# Nx protocol version handshake (`WireHello`)

Nalix authenticates the *server* (pinned X25519) and encrypts the channel. It knows nothing about Nx protocol
versions, users, or orgs. `WireHello` is the Nx application protocol handshake that runs on **every**
connection — fresh handshake and resume alike — before any other app opcode is permitted.

## Versioning model

- `WireProtocol.Version` (`public const ushort Version = 1;` in `Nx.Contracts.Common`) is a single
  increasing `ushort` (not semver).
- Version negotiation uses **strict exact equality (`==`)** — NEVER `>=` or `min..max` version ranges.
- Bump `WireProtocol.Version` when any packet/opcode is added, retired, or replaced, or when a wire/semantic
  contract changes.

## Frozen packets (shape never changes, ever)

All three shared protocol types live in `Nx.Contracts.Common`:

| Opcode | Packet | Fields (order) |
| :--- | :--- | :--- |
| `0x7F01` (`SharedOpCode.WireHello`) | `WireHello` (C→S request) | `ushort ProtocolVersion`, `ClientPlatform Platform`, `string Build` |
| `0x7F02` (`SharedOpCode.WireHelloReply`) | `WireHelloReply` (S→C response) | `WireHelloStatus Status`, `ushort RequiredVersion` |

Enums:
- `ClientPlatform`: `Unknown = 0`, `Windows = 1`, `MacOs = 2`, `Android = 3`, `Ios = 4`.
- `WireHelloStatus`: includes `Ok`, `VersionMismatch`, `AlreadyNegotiated`.

Rules:
- **No `SessionToken` in `WireHello`.** Authentication runs *after* `WireHello` succeeds (using
  `IdentityOpCode` packets in `Nx.Contracts.Identity`).
- Never add a field to `WireHello` or `WireHelloReply`; they are frozen forever. Anything else the client
  needs at connect comes in a separate packet after `WireHello` succeeds.

## Server flow

1. `ProtocolGateMiddleware` (`10`) allows Nalix framework opcodes (`< 0x0100`), `WireHello` (`0x7F01`), and
   already-negotiated connections; it disconnects any connection sending other app opcodes before negotiation.
2. `WireHello` handler validates the packet and checks `req.ProtocolVersion == WireProtocol.Version`.
3. On mismatch (`req.ProtocolVersion != WireProtocol.Version`): server sends `WireHelloReply` with
   `Status = WireHelloStatus.VersionMismatch` and `RequiredVersion = WireProtocol.Version`, then disconnects.
4. On repeat `WireHello` on an already-negotiated connection: server replies with
   `WireHelloReply` (`Status = WireHelloStatus.AlreadyNegotiated`, `RequiredVersion = WireProtocol.Version`)
   and never re-negotiates mid-connection.
5. On match: server marks this `ConnectionId` as negotiated in the connection registry and replies with
   `WireHelloReply` (`Status = WireHelloStatus.Ok`, `RequiredVersion = WireProtocol.Version`).
6. Only now does `ProtocolGateMiddleware` allow other app opcodes (`>= 0x0100`). Client proceeds to
   authenticate (`IdentityOpCode`) and then `Sync(since)` (`ChatOpCode`).

- Hello deadline: no accepted `WireHello` within 10 s of handshake completion → disconnect (anti-idle-socket).
- The negotiation entry is keyed by `ConnectionId`; a resumed connection has a new `ConnectionId`, so the gate
  stays closed until a new `WireHello` even though Nalix restored `Level`/`UserId` from the snapshot.

## Client flow (`Nx.Socket`)

- First connect: `ConnectWithResumeAsync` / `HandshakeAsync` → send `WireHello(WireProtocol.Version, platform, build)`
  via `RequestAsync<WireHelloReply>`.
- Reconnect (SDK supervisor): `TransportSession.OnResumedAsync` and `OnReauthenticateAsync` both run the same
  `SendWireHelloAsync` (followed by auth re-validation if needed and `Sync`). The supervisor raises `OnReady`
  only after these hooks finish, and pending `RequestAsync` calls wait for it (bounded by their timeout).
- On `WireHelloStatus.VersionMismatch`: stop reconnecting (`DisconnectGracefullyAsync`), surface an upgrade
  prompt comparing local `WireProtocol.Version` with `reply.RequiredVersion`.
- The discovery document (`/.well-known/nx-chat` on `Nx.Sidecar`, Tenant Registry-verified) can also expose version info
  so the "choose server" screen can warn before connecting; `WireHelloReply` remains authoritative.

## Testing

- Exact-match test: `ProtocolVersion == WireProtocol.Version` returns `WireHelloStatus.Ok`; any
  `ProtocolVersion != WireProtocol.Version` (`<` or `>`) returns `WireHelloStatus.VersionMismatch` with
  `RequiredVersion = WireProtocol.Version` and disconnects.
- Repeat `WireHello` on a negotiated connection returns `WireHelloStatus.AlreadyNegotiated`.
- Gate test: every app opcode (`>= 0x0100`) except `WireHello` is rejected/disconnected before negotiation;
  resumed connection without `WireHello` is rejected/disconnected.
- Golden manifest test pins `WireHello` and `WireHelloReply` byte-for-byte.
