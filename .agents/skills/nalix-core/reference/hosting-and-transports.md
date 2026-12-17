# Hosting & transports (server)

Verified against `src/Nalix.Hosting/NetworkApplicationBuilder*.cs`, `src/Nalix.Network/Options/*`,
`src/Nalix.Runtime/Security/FileCertificateStore.cs`, `samples/BlazorWasm/BlazorWasm.Server/Program.cs`.

## Intended layout (rule, not existing files)

- `Nx.Server` (host executable, Native AOT): composition root only — config, logging, DB, builder.
- `Nx.Realtime` (adapter): handlers, Nx middleware, `NalixRealtimePublisher`, connection registry.
- `Nx.Protocol` (shared with clients): packets, `NxOpCodes`, `NxStatus`, `NxProtocolVersion`.
- Domain/application projects reference none of `Nalix.*` except through `Nx.Protocol` DTO mapping in the adapter.

## Canonical builder (shape — every call below exists in Nalix; values are Nx defaults to tune)

```csharp
await using NetworkApplication app = NetworkApplication.CreateBuilder()
    .UseLogger(logger)
    .Configure<ConnectionGuardOptions>(o => o.MaxConnections = cfg.MaxConnections)
    .Configure<ConnectionQuotaOptions>(o =>
    {
        o.MaxConnectionsPerIpAddress = cfg.MaxPerIp;      // default 10 — far too low behind a school NAT
        o.MaxConnectionsPerSubnet = cfg.MaxPerSubnet;     // default 50
        o.MaxConnectionsPerWindow = cfg.MaxConnectPerWindow; // default 10 per 5 s; morning login storms
    })
    .Configure<TimingWheelOptions>(o => o.IdleTimeoutMs = 60_000)   // client keepalive must be well below
    .Configure<NetworkWebSocketOptions>(o =>
    {
        o.AllowedOrigins = cfg.WebOrigins;   // browser app origin(s) only
        o.AllowMissingOrigin = true;         // native clients may use WSS fallback without Origin
        o.EnableDevOpsEndpoints = cfg.DevOpsEnabled;   // default true; if on, DevOpsBearerToken is mandatory
        o.DevOpsBearerToken = cfg.DevOpsToken;
    })
    .Configure<SessionStoreOptions>(o => o.SessionTtl = TimeSpan.FromMinutes(5))
    .UseSecureConnections(cfg.IdentityKeyPath)   // explicit path; maps Handshake + PoW + SystemControl
    .UseSessions()                               // SessionHandlers + session store/observer
    .UseGroups()                                 // InMemoryGroupStore + GroupMembershipObserver
    .UseTimeSync()
    .ConfigureDispatchOptions(o => o
        .WithMiddleware(gate)                    // NxProtocolGateMiddleware   (-100)
        .WithMiddleware(new PermissionMiddleware())   //                        (-50)
        .WithMiddleware(orgScope)                // NxOrgScopeMiddleware       (-40)
        .WithMiddleware(new RateLimitMiddleware())    //                        (50)
        .WithMiddleware(userLimiter)             // NxUserRateLimitMiddleware  (60)
        .WithMiddleware(new TimeoutMiddleware())      //                        (75)
        .WithMiddleware(auditMetrics))           // outbound, AlwaysExecute
    .MapHandlers(typeof(SystemHandlers))         // explicit list, one per controller
    .MapHandlers(typeof(ChatMessageHandlers))
    // ...
    .MapTcp<DefaultProtocol>().OnPort(cfg.TcpPort).Bind()
    .MapWebSocket<DefaultProtocol>().OnPort(cfg.WsPort).WithPath("/ws/").Bind()
    .Build();

await app.RunAsync(stoppingToken);
```

Rules:
- `Configure<TOptions>` works in any order relative to `Use*` (applied/validated in `Build()`); keep all option
  tuning in one block for review.
- Policy attributes (`[PacketPermission]`, `[PacketRateLimit]`, `[PacketTimeout]`) do nothing unless the matching
  middleware is registered (`NALIX114`). The list above is mandatory; a host test asserts it.
- `ActivateAsync`/`DeactivateAsync` share a non-reentrant gate: call `RunAsync` once; never double-activate.
- Nalix options also bind from its INI configuration loader. Nx sets them in code from Nx config; do not ship a
  second, divergent INI. TBD: confirm whether Nalix writes a default INI on first run inside containers.
- Do not `MapDatagram` in v1.

## Server identity key (pinning anchor)

- `UseSecureConnections(path)` loads the X25519 identity via `FileCertificateStore`. If the file is missing it
  **auto-generates and persists a new key** (and logs a fingerprint). In a container without a volume that means a
  new key every restart → every pinned client fails the handshake.
- Nx rule: the host checks the file exists before calling `UseSecureConnections`; missing key in production =
  fail startup. Key generation is an explicit provisioning step (self-host activation with EYC registers the public
  key; SaaS registers per node).
- `HandshakeHandlers.ServerPublicKey` exposes the public key for the activation/registration flow and logs.
- Rotation: Nalix holds one identity per process. Procedure: register the next key with EYC → clients refresh the
  server record on handshake failure (once) → swap key file → restart. TBD: overlap window and whether EYC lists
  `current + next` so clients can try both.
- TBD: SaaS shards — one key per node (recommended: blast radius) vs one shared key across shards.

## Transports

| Client | Transport | Endpoint |
| :--- | :--- | :--- |
| Windows, macOS, Android, iOS | `TcpSession` → Nalix TCP listener | `tcp://host:port` from server record |
| Browser (WASM) | `WebSocketSession` (`UseTls = true`) | `wss://host/ws/` via reverse proxy |
| Native fallback | `WebSocketSession` over 443 | same `wss://` endpoint |

- The Nalix WebSocket listener speaks plain `ws`; TLS terminates at the reverse proxy (Caddy/nginx/Cloudflare).
  Proxy must allow long-lived upgrades (read timeout > server idle timeout) and forward the client IP.
- Client IP behind proxies: enable `ForwardedHeadersOptions` only together with `RequireTrustedProxy = true` and a
  populated trusted-proxy list. Otherwise any client spoofs `X-Forwarded-For` and walks around bans and quotas.
- WS message size: `NetworkWebSocketOptions.MaxMessageSize` and SDK `WebSocketTransportOptions.MaxMessageSize`
  (both 1 MiB default) must agree. Chat packets stay far below; files never go over Nalix.
- `MapGet`/`MapPost` exist on the WS binding (minimal single-buffer HTTP). Nx does **not** use them for the
  webhook/presign/discovery sidecar (decision: the sidecar is a separate, ordinary HTTP surface). TBD: revisit if the
  sidecar becomes trivial enough to co-host.
- DevOps endpoints (`/metrics`, `/healthz`) are on by default on the WS port with an empty bearer token. Either
  disable or set a token and block them at the proxy.

## Capacity knobs that bite chat workloads

| Option | Default | Nx guidance |
| :--- | :--- | :--- |
| `ConnectionGuardOptions.MaxConnections` | 2 000 | Size per node: users × devices × 1.2. |
| `ConnectionGuardOptions.MaxPacketPerSecond` | 128 | Fine per connection; typing must be client-throttled. |
| `ConnectionQuotaOptions.MaxConnectionsPerIpAddress` | 10 | Raise for org NAT ranges; TBD: per-org allowlist of egress IPs. |
| `TimingWheelOptions.IdleTimeoutMs` | 60 000 | Keep; clients ping every 20 s. |
| `TimingWheelOptions.HandshakeTimeoutMs` | 15 000 | Keep; mobile cold-start networks are slow. |
| `SessionStoreOptions.SessionTtl` | 5 min | Keep; longer only adds stale secrets in memory. |
| `NetworkSocketOptions.ProcessChannelCapacity` | 256 | Verify semantics and drop/backpressure policy in `Nalix.Network` before changing. |

## Sessions & resume (server side)

- Snapshot saved after handshake and again when the connection unregisters (`SessionPersistenceObserver`); holds
  secret, cipher, `UserId`, `Level`, attributes. `ConsumeAsync` is atomic and single-use; proof is HMAC-Keccak256
  over a 30 s window.
- Resume restores `Level`, `UserId` and copies attributes, and re-maps Nalix's per-user group. It does **not** restore
  Nx org/channel groups and does **not** run any Nx code → NxHello must follow (see `protocol-version.md`).
- Store is in-memory: node restart or org move = every client does a full handshake + NxHello with token. Acceptable.
- `UseSessionStore(ISessionStore)` is the seam for a durable store; not needed while org-per-node holds.
