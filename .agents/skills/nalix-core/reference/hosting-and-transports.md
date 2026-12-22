# Hosting & transports (server)

Verified against Nalix `src/Nalix.Hosting/NetworkApplicationBuilder*.cs`, `src/Nalix.Network/Options/*`,
and `src/Nalix.Runtime/Security/FileCertificateStore.cs`.

## Locked server & contract layout

- `server/Nx.Host` (host executable, Native AOT): composition root only — config, logging, DB, `NetworkApplication` builder.
- `server/Nx.Handlers`: Nalix handlers, Nx middleware (`ProtocolGateMiddleware`, `OrganizationScopeMiddleware`,
  `HandlerFaultMiddleware`), `IRealtimePublisher` implementation, connection registry.
- `contracts/Nx.Contracts.{Common,Identity,Chat,Omnichannel,Storage}`: shared packets, `*OpCode`, `OpStatus`,
  `MutationResult`, `WireProtocol.Version`.
- `satellites/Nx.Sidecar`: only HTTP/ASP.NET Core (`PublishAot=true`) surface (FB Messenger webhooks, S3 presign,
  `/healthz`).
- `satellites/Nx.Connector.Zalo` (`Zalo.Net`) and `satellites/Nx.Connector.Messenger`: isolated satellite processes
  communicating with `Nx.Host` via PostgreSQL inbox/outbox tables + `LISTEN/NOTIFY` (+ periodic sweep).
- `Nx.Domain`, `Nx.Abstractions`, `Nx.Application`, `Nx.Infrastructure` never reference `Nalix.*`.

## Canonical builder (`Nx.Host`)

```csharp
await using NetworkApplication app = NetworkApplication.CreateBuilder()
    .UseLogger(logger)
    .Configure<ConnectionGuardOptions>(o => o.MaxConnections = cfg.MaxConnections)
    .Configure<ConnectionQuotaOptions>(o =>
    {
        o.MaxConnectionsPerIpAddress = cfg.MaxPerIp;         // Nx: NX_MAX_CONNECTIONS_PER_IP, default 600 (Nalix default 10 is far too low behind a school NAT)
        o.MaxConnectionsPerSubnet = cfg.MaxPerSubnet;        // default 50
        o.MaxConnectionsPerWindow = cfg.MaxConnectPerWindow; // default 10 per 5 s; morning login storms
    })
    .Configure<TimingWheelOptions>(o => o.IdleTimeoutMs = 60_000)   // client keepalive must be well below
    .Configure<NetworkWebSocketOptions>(o =>
    {
        o.AllowMissingOrigin = true;                     // native clients send no Origin
        o.EnableDevOpsEndpoints = cfg.DevOpsEnabled;     // default true; if on, DevOpsBearerToken is mandatory
        o.DevOpsBearerToken = cfg.DevOpsToken;
    })
    .Configure<SessionStoreOptions>(o => o.SessionTtl = TimeSpan.FromMinutes(5))
    .UseSecureConnections(cfg.IdentityKeyPath)   // explicit path; maps Handshake + PoW + SystemControl
    .UseSessions()                               // SessionHandlers + session store/observer
    .UseGroups()                                 // InMemoryGroupStore + GroupMembershipObserver
    .Configure<TokenBucketOptions>(o =>
    {
        o.CapacityTokens = cfg.RateCapacity;                    // per-connection global bucket (default 64)
        o.RefillTokensPerSecond = cfg.RateRefill;               // default 32
        o.Partition = RateLimitPartition.Connection;            // never Endpoint: one NAT address must not share buckets
        o.EndpointAggregateMultiplier = cfg.AggregateMultiplier; // soft per-IP aggregate, default 100 (0 = off)
        o.MaxTrackedEndpoints = cfg.TrackedEndpoints;           // MaxConnections x 256, clamped 100000..4000000
    })
    .UseTimeSync()
    .ConfigureDispatchOptions(o => o
        .WithMiddleware(new PermissionMiddleware())   //                        (-50)
        .WithMiddleware(protocolGate)            // ProtocolGateMiddleware     (10)
        .WithMiddleware(new RateLimitMiddleware(policy, bucket))  //                        (50)
        .WithMiddleware(new TimeoutMiddleware())      //                        (75)
        .WithMiddleware(organizationScope)                // OrganizationScopeMiddleware         (100)
        .WithMiddleware(handlerFault))           // HandlerFaultMiddleware     (110)
    .MapHandlers(typeof(WireHelloHandlers))      // explicit list, one per controller
    .MapHandlers(typeof(ChatMessageHandlers))
    // ...
    .MapWebSocket<DefaultProtocol>().OnPort(cfg.WsPort).WithPath("/ws/").Bind() // sole realtime transport
    .Build();

await app.RunAsync(stoppingToken);
```

Rules:
- `Configure<TOptions>` works in any order relative to `Use*` (applied/validated in `Build()`); keep all option
  tuning in one block for review.
- Policy attributes (`[PacketPermission]`, `[PacketRateLimit]`, `[PacketTimeout]`) do nothing unless the matching
  middleware is registered (`NALIX114`). The list above is mandatory; a host test in `Nx.Host.Tests` asserts it.
- The global bucket (packets without `[PacketRateLimit]`) honours `CapacityTokens`/`RefillTokensPerSecond`; attributed handlers honour only the attribute's rps/burst plus the inherited lockout defaults, so leave `HardLockoutSeconds`/`MaxSoftViolations` at defaults.
- `ActivateAsync`/`DeactivateAsync` share a non-reentrant gate: call `RunAsync` once; never double-activate.
- Nalix options also bind from its INI configuration loader. Nx sets them in code from Nx config; do not ship a
  second, divergent INI.
- Do not `MapDatagram` in v1.

## Server identity key (pinning anchor)

- `UseSecureConnections(path)` loads the X25519 identity via `FileCertificateStore`. If the file is missing it
  **auto-generates and persists a new key** (and logs a fingerprint). In a container without a volume that means a
  new key every restart → every pinned client fails the handshake.
- Nx rule (implemented): `Nx.Host` requires an absolute `NX_CERT_PATH` outside Development (exit code 78 otherwise) and logs a
  Warning when the file is missing and a new key will be generated; generation on first start is allowed. Compose mounts the
  `nx_host_identity` volume for it.
- `HandshakeHandlers.ServerPublicKey` exposes the public key for the TOFU fingerprint and logs.
- Rotation: Nalix holds one identity per process. Procedure: swap key file → restart; clients must re-confirm the new fingerprint (`HostKeyMismatch`); admin-portal deployments also update `ADMIN_SERVER_PUBLIC_KEY` (`docs/deploy/README.md:49`).

## Transports

Supported client platforms are **Windows, macOS, Android, and iOS only** (the chat client has no Browser WASM head; the admin portal under `wasm/` is Blazor WebAssembly). WebSocket
(`MapWebSocket<DefaultProtocol>()` on `/ws/` on server, `WebSocketSession` in `socket/Nx.Socket` on client) is the
**sole** realtime transport across all 4 client platforms — works uniformly through Cloudflare Tunnel, L7
proxies, firewalls, and mobile NATs.

| Client | Transport | Endpoint |
| :--- | :--- | :--- |
| Windows, macOS, Android, iOS | `WebSocketSession` over 443 (`UseTls = true`) | `wss://host/ws/` via reverse proxy |

- The Nalix WebSocket listener speaks plain `ws`; TLS terminates at the reverse proxy (Caddy/nginx/Cloudflare).
  Proxy must allow long-lived upgrades (read timeout > server idle timeout) and forward the client IP.
- Client IP behind proxies: `Nx.Host` enables `ForwardedHeadersOptions` only when `NX_TRUSTED_PROXIES` is non-empty,
  always with `RequireTrustedProxy = true`; `ClientAddressOptions` writes the trusted list to `nx_trusted_proxies.txt`
  before the connection hub is created (Nalix reads trusted proxies only from that file, at guard creation).
- WS message size: `NetworkWebSocketOptions.MaxMessageSize` and SDK `WebSocketTransportOptions.MaxMessageSize`
  (both 1 MiB default) must agree. Chat packets stay far below; files never go over Nalix.
- `MapGet`/`MapPost` exist on the WS binding (minimal single-buffer HTTP). Nx does **not** use them for the
  webhook/presign sidecar (`Nx.Sidecar` is a separate HTTP surface).
- DevOps endpoints (`/metrics`, `/healthz`) are on by default on the WS port with an empty bearer token. Either
  disable or set a token and block them at the proxy.

## Capacity knobs that bite chat workloads

| Option | Default | Nx guidance |
| :--- | :--- | :--- |
| `ConnectionGuardOptions.MaxConnections` | 2 000 | Size per node: users × devices × 1.2. |
| `ConnectionGuardOptions.MaxPacketPerSecond` | 128 | Fine per connection; typing must be client-throttled. |
| `TokenBucketOptions.Partition` | `Endpoint` (Nx sets `Connection`) | Per-connection buckets; one abusive connection locks out only itself. |
| `TokenBucketOptions.EndpointAggregateMultiplier` | 0 (Nx sets 100 via `NX_RATE_LIMIT_ENDPOINT_AGGREGATE_MULTIPLIER`) | Soft-only per-IP aggregate = multiplier x each limit. |
| `TokenBucketOptions.MaxTrackedEndpoints` | 100 000 (Nx derives `MaxConnections` x 256, clamped 100000..4000000) | Must cover connections x limited opcodes; past the cap new keys are denied. Different from `ConnectionQuotaOptions.MaxTrackedEndpoints`. |
| `ConnectionQuotaOptions.MaxConnectionsPerIpAddress` | 10 (Nx sets 600 via `NX_MAX_CONNECTIONS_PER_IP`) | Raise for organization NAT ranges. |
| `TimingWheelOptions.IdleTimeoutMs` | 60 000 | Keep; clients ping every 20 s. |
| `TimingWheelOptions.HandshakeTimeoutMs` | 15 000 | Keep; mobile cold-start networks are slow. |
| `SessionStoreOptions.SessionTtl` | 5 min | Keep; longer only adds stale secrets in memory. |
| `NetworkSocketOptions.ProcessChannelCapacity` | 256 | Verify semantics and drop/backpressure policy in `Nalix.Network` before changing. |

## Sessions & resume (server side)

- Snapshot saved after handshake and again when the connection unregisters (`SessionPersistenceObserver`); holds
  secret, cipher, `UserId`, `Level`, attributes. `ConsumeAsync` is atomic and single-use; proof is HMAC-Keccak256
  over a 30 s window.
- Resume restores `Level`, `UserId` and copies attributes, and re-maps Nalix's per-user group. It does **not** restore
  Nx organization/channel groups and does **not** run any Nx code → `WireHello` must follow (see `protocol-version.md`).
- Store is in-memory: node restart or organization move = every client does a full handshake + `WireHello` + auth. Acceptable.
- `UseSessionStore(ISessionStore)` is the seam for a durable store; not needed while organization-per-node holds.
