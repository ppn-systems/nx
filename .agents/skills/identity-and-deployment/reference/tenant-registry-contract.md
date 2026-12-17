# Tenant Registry Registry — Abstract Contract

Tenant Registry is the owner's registry/licensing service. **It does not exist yet.** Nx depends only on the
contract below. Implementations: `InMemoryTenantRegistry` (local sandbox, strictly gated on
`Environment == Development` and refused at startup in `Production`), `FakeTenantRegistry`
(tests, scenario-driven), `HttpTenantRegistry` (TBD when Tenant Registry ships). Everything on the wire here is a proposal for the Tenant Registry team; field names may
change, semantics must not.

## 1. Responsibilities

| Concern | Owner |
|---|---|
| Is this organization a registered customer? Plan/entitlements, deployment mode | Tenant Registry |
| Is this person a registered account of that organization? | Tenant Registry (TBD: master vs mirror, §6) |
| Which servers are genuine (activation, revocation) | Tenant Registry |
| Users' profiles, rooms, messages, roles inside Nx | Nx (never sent to Tenant Registry) |

Data minimization: Nx sends Tenant Registry only identifiers needed for the check (org id, IdP issuer key +
subject, normalized email). Never message content, never contact lists.

## 2. Interface (C#, namespace `Nx.Abstractions.Registry`)

```csharp
public interface ITenantRegistry
{
    ValueTask<RegistryResult<RegistryOrganization>> CheckOrganizationAsync(RegistryOrganizationQuery query, CancellationToken ct);
    ValueTask<RegistryResult<RegistryAccount>>      CheckAccountAsync(RegistryAccountQuery query, CancellationToken ct);
    ValueTask<RegistryResult<ServerActivation>>   ActivateServerAsync(ServerActivationRequest request, CancellationToken ct);
    ValueTask<RegistryResult<ServerActivation>>   RenewActivationAsync(ServerActivationRenewRequest request, CancellationToken ct);
    ValueTask<RegistryResult<RegistryServerStatus>> GetServerStatusAsync(string serverId, CancellationToken ct);
}
// RegistryResult<T>: either Value or Error (RegistryError code + retryable flag + correlation id). No exceptions for expected outcomes.
```

Records (all immutable; JSON via source-generated `JsonSerializerContext`):

- `RegistryOrganizationQuery { string? RegistryOrganizationId; string? IdpIssuerKey; string? GoogleHostedDomain; string ServerId; }`
- `RegistryOrganization { string RegistryOrganizationId; OrgStatus Status; string DisplayName; DeploymentMode Mode /*Saas|SelfHost*/; string? HomeServerId; Entitlements Entitlements /*seats, omnichannel, retention caps*/; DateTimeOffset? ExpiresAt; DateTimeOffset IssuedAt; }`
- `RegistryAccountQuery { string RegistryOrganizationId; string Provider; string IssuerKey; string Subject; string? NormalizedEmail; }`
- `RegistryAccount { string RegistryAccountId; AccountStatus Status; DateTimeOffset IssuedAt; }`
- `ServerActivationRequest { string ActivationCode; string ServerX25519PublicKeyHex; string PublicHostname; string[] RealtimeEndpoints; string NxVersion; ushort WireProtocolVersion; }`
- `ServerActivation { string ServerId; string RegistryOrganizationId; byte[] ProofBytes /*canonical payload*/; byte[] Signature; string SignatureKeyId; DateTimeOffset NotAfter; }`
- `RegistryServerStatus { ServerStatus Status /*Active|Suspended|Revoked|Expired*/; DateTimeOffset CheckedAt; }`

Enums: `OrgStatus { Registered, Suspended, NotRegistered, Expired }`,
`AccountStatus { Registered, Disabled, NotRegistered }`.

## 3. Error codes

| Code | Meaning | Retry | Nx behaviour |
|---|---|---|---|
| `NOT_REGISTERED` | Org/account unknown to Tenant Registry | no | Deny; cache negative 60 s |
| `SUSPENDED` | Org/account/server suspended | no | Deny + revoke sessions |
| `EXPIRED` | Licence/activation expired | no | Deny new sign-ins; existing → grace policy |
| `INVALID_REQUEST` | Malformed query | no | Bug: log error, deny |
| `UNAUTHORIZED` | Nx server credential rejected | no | Server is not (or no longer) activated → enter "unactivated" mode |
| `RATE_LIMITED` | Back off (honor retry-after) | yes | Treat as `UNAVAILABLE` for this request |
| `UNAVAILABLE` | Timeout, 5xx, network, circuit open | yes | §5 outage rules |

## 4. Transport & authentication (proposal for `HttpTenantRegistry`)

- Outbound HTTPS only (Nx server → Tenant Registry). This is not part of the Nx HTTP surface.
- Server authenticates with its activation identity: TBD mTLS client cert issued at activation vs
  request signing (`server_id`, timestamp, body hash, signature). Reject clock skew > 5 min.
- Pre-activation, only `ActivateServerAsync` is callable, authenticated by the one-time activation code.
- Timeouts: connect 2 s, total 3 s. One retry with jitter (100–400 ms) on idempotent calls only
  (`Check*`, `GetServerStatus`). Circuit breaker: open after 5 consecutive failures, half-open after 30 s.
- AOT: `HttpClient` + `System.Text.Json` source generation; no reflection-based serializers.

## 5. Caching & outage behaviour

| Item | Positive TTL | Negative TTL | Notes |
|---|---|---|---|
| Organization | 10 min | 60 s | Key `(server_id, registry_organization_id)` |
| Account | 5 min | 60 s | Key `(registry_organization_id, provider, issuer_key, subject)` |
| Server status | 15 min | — | Background refresh |
| `UNAVAILABLE` | never cached | — | — |

- Per-node in-memory cache, org-scoped keys; plus persisted "last known good" row per org/account
  (`registry_organization_id`, status, checked_at) used only for the grace decision.
- Single-flight: concurrent identical checks share one outbound call.
- **New sign-in / new device / invite acceptance:** require a fresh positive answer (cache hit
  within TTL counts). `UNAVAILABLE` → deny with `REGISTRY_UNAVAILABLE` (fail closed).
- **Existing device session** (token rotation, resume): if cache expired and Tenant Registry unavailable, allow
  while `now - last_known_good.checked_at <= grace`. TBD grace: proposal 24 h SaaS, 72 h self-host.
  Beyond grace → reject with `REGISTRY_UNAVAILABLE`, keep data intact.
- Re-validate accounts lazily at token rotation and eagerly via a background sweep (TBD interval,
  proposal hourly per active org) so Tenant Registry-side disable propagates within ≤ 1 h.
- TBD: instant suspend propagation. Do not add an inbound Tenant Registry webhook (sidecar scope is locked);
  use Nx polling or an outbound long-poll/stream to Tenant Registry.

## 6. Activation lifecycle (self-host and SaaS nodes)

1. Admin obtains an activation code from Tenant Registry (out of band).
2. First boot: Nalix generates/loads the server X25519 identity (`UseSecureConnections`,
   `ICertificateStore`). Server is in **unactivated mode**: only the activation admin flow and
   discovery (showing `activation: none`) work; all sign-ins denied.
3. `ActivateServerAsync` with code + public key + hostname + endpoints → `ServerActivation`.
4. Persist activation (DB + mounted volume). Discovery doc now embeds proof + signature.
5. Renew at 50 % of lifetime (TBD lifetime: proposal 30 d). Renewal failure → keep serving until
   `NotAfter` + offline grace (TBD: proposal 14 d), then unactivated mode (read-only? TBD).
6. Key rotation or hostname change = new activation; old proof is revoked by Tenant Registry.
7. Tenant Registry `Revoked`/`Suspended` → stop accepting sign-ins, disconnect sessions, show admin banner.

Canonical proof payload (signed bytes, deterministic encoding — TBD: canonical JSON (RFC 8785) vs
fixed binary layout):
`{ v, server_id, registry_organization_id|null (SaaS shared = null), hostname, x25519_pub, endpoints_hash,
wire_protocol_version, not_before, not_after, key_id }`.
Signature algorithm: **ECDSA P-256 (`ECDsa` + SHA-256)** via .NET BCL (`ServerActivationProofVerifier`), AOT-safe across all targets.
Client embeds Tenant Registry root public keys (≥ 2, for rotation) and rejects unknown `key_id`.

## 7. Open questions for the Tenant Registry team

- TBD: Is Tenant Registry the master of accounts (Nx mirrors) or does Nx register accounts into Tenant Registry on invite?
  Default assumption: Nx calls a future `RegisterAccountAsync` when an admin provisions; until
  decided, provisioning requires `CheckAccountAsync == Registered`.
- TBD: Org identity mapping — does Tenant Registry store allowed Entra `tid` / Google `hd` per org?
- TBD: Online revocation endpoint for clients (choose-server screen) or CRL-style signed list.
- TBD: SLA and region of Tenant Registry (affects outage grace and cross-border transfer analysis).
