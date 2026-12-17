# Nx protocol version handshake (NxHello)

Nalix authenticates the *server* (pinned X25519) and encrypts the channel. It knows nothing about Nx versions,
users, or orgs. NxHello is the Nx application handshake that runs on **every** connection — fresh handshake and
resume alike. Model: Meteor DDP `connect{version, support[]}` → `connected | failed{version}`, plus Mattermost's
`hello` event that starts a sync.

## Versioning model

- `NxProtocolVersion` is a single increasing `ushort` (not semver). Bump it when any packet/opcode is added, retired,
  or replaced, or when a semantic contract changes. Purely additive server features that need no new packet use
  feature flags instead.
- Each build declares `[Min, Max]` it can speak. Server: `Max` = current; `Min` = oldest client it still serves.
  Client: `Max` = its own; `Min` = oldest **server** it still supports (self-host servers lag behind app-store clients).
- Negotiated = `min(client.Max, server.Max)`, valid only if `≥ max(client.Min, server.Min)`.
- Support window — TBD: proposal N-4 versions or 12 months, whichever is longer, for self-host compatibility.
- `[NxSince(v)]` / `[NxUntil(v)]` custom attributes on packets (and copied on handler methods) define validity. The
  gate rejects inbound opcodes invalid at the negotiated version; the publisher never sends an outbound packet whose
  range excludes the connection's version (it picks the variant or skips with a metric).

## Frozen packets (shape never changes, ever)

| Opcode | Packet | Fields (order) |
| :--- | :--- | :--- |
| `0x0100` | `NxHello` (C→S request) | `ushort ProtoMin`, `ushort ProtoMax`, `string AppVersion`, `byte Platform`, `Guid DeviceId`, `string SessionToken` (empty when not signed in), `string Locale` |
| `0x0101` | `NxWelcome` (S→C response) | `ushort Status` (`NxStatus`), `ushort Negotiated`, `ushort ServerMin`, `ushort ServerMax`, `string ServerBuild`, `ulong Features` (bitmask), `long ServerUnixMs`, `byte AuthState` (Anonymous/Authenticated/TokenExpired/Revoked) |
| `0x0180` | `NxReject` (S→C push before close; upper-half = event) | `ushort Reason` (UpgradeClient/UpgradeServer/OrgSuspended/ServerMaintenance), `ushort ServerMin`, `ushort ServerMax`, `string Message` |

Anything else the client needs at connect (limits, org settings, capability details) comes in a versioned
`ServerInfo` packet requested after NxWelcome. Never add a field to these three; if they ever must change, that is a
new opcode in the System band and a transport-level break — avoid.

## Server flow

1. Gate allows only `NxHello` while the registry has no accepted entry for this `ConnectionId`.
2. Validate shape (`IPacketValidatable`); negotiate version. Out of range → `NxReject` via `SendAsync`, then
   `Disconnect("nx-version")` after a short grace (let the frame flush).
3. If `SessionToken` present: validate against the Nx session store (Postgres-backed; signature + revocation +
   account active + org active/activated). On success set `connection.Level = USER` (or admin level), `UserId`,
   registry principal/org, map user group, join org + conversation groups. On failure → `AuthState = TokenExpired/Revoked`,
   stay at `ESTABLISHED` (client goes to sign-in or refresh).
4. Reply `NxWelcome` with `ReplyAsync`. Only now does the gate open for the negotiated opcode set.
5. Client follows with `Sync(since)` (chat-domain skill) to recover anything missed while disconnected.

- Hello deadline: no accepted hello within 10 s of handshake completion → disconnect (anti-idle-socket).
- Repeat hello on the same connection → `NxStatus.StateViolation`; never re-negotiate mid-connection.
- The registry entry is keyed by `ConnectionId`; a resumed connection has a new `ConnectionId`, so the gate stays
  closed until a new hello even though Nalix restored `Level`/`UserId` from the snapshot.
- Token validation must not call EYC on every hello: EYC checks happen at sign-in and on the cached schedule defined
  by the `identity-and-deployment` skill. Hello validates Nx's own session token.

## Client flow

- First connect: `ConnectAsync` → `HandshakeAsync` (or `ConnectWithResumeAsync`) → send `NxHello` via `RequestAsync<NxWelcome>`.
- Reconnect (SDK supervisor): `TransportSession.OnResumedAsync` (after a resume) and `OnReauthenticateAsync` (after a
  fresh handshake) both run the same `SendHelloAsync`. The supervisor raises `OnReady` only after these hooks finish,
  and pending `RequestAsync` calls wait for it (bounded by their timeout).
- `NxReject.UpgradeClient` → stop reconnecting, show update UI with store/web link. `UpgradeServer` → tell the user the
  org's server is too old (self-host admin action); keep reconnect off until app restart.
- `Features` bitmask gates UI (e.g., omnichannel enabled for this org). Unknown bits are ignored.
- The discovery record (HTTP sidecar, EYC-verified) also carries `ServerMin/Max` so the "choose server" screen can
  warn before connecting. NxWelcome remains authoritative.

## Testing

- Matrix test: every supported (client version, server version) pair negotiates as expected, including both edges.
- Gate test: every Nx opcode except `NxHello` is dropped before hello; resumed connection without hello is dropped.
- Golden manifest test pins the three frozen packets byte-for-byte.
