---
name: do-not-do
description: >-
  Use as a fast prohibition check before writing, reviewing, or committing any
  Nx change, or whenever unsure whether an action is allowed — one line per hard
  ban (tenancy, data access, serialization, privacy, storage, HTTP surface,
  wire protocol, generated code, secrets, omnichannel sending, stack and
  dependency bans) with the required alternative and the skill that owns the rule.
---

# Do-not-do

If an action is listed here, **stop**. An exception needs explicit owner approval and, if it is architectural, an ADR merged first.
The full mechanics live in the owning skill. Where an owner reads "… domain skill", the rule belongs to the Nx skill for that area (protocol, storage, push, architecture). Use that skill once it exists.

## Tenancy & identity

| Do not | Instead | Owner |
|:--|:--|:--|
| Read, write, join, search, count, or fan out across organizations. That includes cross-organization DMs, friending, shared channels, and a global user directory | Scope everything by the session's `OrganizationId`. The directory is the members of that organization | `identity-and-deployment`, `testing` |
| Trust an `OrganizationId`, `UserId`, or role sent by the client | Derive them from the authenticated Nalix session. Re-check resource membership in the service | `review-gates` Gate 4 |
| Write a SQL statement without `organization_id` scoping, or grow the allowlist silently | Scope the statement, or add an allowlist entry with a reason and get a security review | `testing` (isolation reference) |
| Add self sign-up, public registration, or invite-by-anyone | Organizations are created via bootstrap/system admin; organization admins pre-provision members before Email+Password sign-in | `identity-and-deployment` |
| Pin a server key silently on first use or ignore a `HostKeyMismatch` | Probe unknown hosts with `AllowTofu = true, PersistTofuKey = false`, require explicit user SSH-fingerprint confirmation before pinning, and hard-fail on key change (`AllowTofu = false`) (browser portal included: warning, fingerprint, explicit confirm, stored key, hard mismatch) | `identity-and-deployment`, `avalonia-client` |
| Add any non-`wss:` remote source (`ws://` beyond loopback, `https:`, `*`, a third-party host) to the portal `connect-src`, nor an HTTP endpoint | Keep it `'self' wss:` (+ dev loopback) and let the user pick servers only through the shared normaliser and confirmation | `admin-portal` |
| Prefix any C# class, struct, record, interface, or enum name with `Nx` | Keep `Nx.*` for namespaces/assemblies only; use clean domain type names (`SocketSession`, `LocalizationService`, `RequestContext`, etc.) | `csharp-aot`, `Nx.Architecture.Tests` |
| Keep per-organization state in statics, or assume multi-node for one organization | Use injected per-organization services. Keep the backplane seam and do not build Redis/Valkey | architecture domain skill |
| Shorten the word Organization to a three-letter form in any identifier, file, folder, SQL object, resx key, environment variable, comment or doc | Always spell out `Organization` / `organization_` | `Nx.Architecture.Tests` (`NamingTests`) |

## Data access & serialization

| Do not | Instead | Owner |
|:--|:--|:--|
| Use EF Core or any ORM with runtime model building | Npgsql + hand-written SQL and readers | `csharp-aot` |
| Build SQL by string concatenation or interpolation | Parameters and `const string` SQL | `csharp-aot` |
| Use reflection serializers (Newtonsoft, reflection-mode System.Text.Json, BinaryFormatter, MessagePack dynamic resolvers) | Nalix `[GenerateFormatter]` for wire, a `JsonSerializerContext` for the sidecar and client JSON | `csharp-aot` |
| Suppress IL2xxx/IL3xxx/DAP warnings, add `<NoWarn>`, or `#nullable disable` | Fix the code. Use a proven `UnconditionalSuppressMessage` only with a reviewer's sign-off | `csharp-aot` |
| Put a `Version=` in a `.csproj`, or add a package without the admission checklist | Add it to `Directory.Packages.props` and record the AOT and license check in the PR | `csharp-aot` |
| Add or raise a per-file line-count budget, pin or cap in a test, prompt or doc | Assert structure (forbidden references, dependency direction, no new partials, required types) | `Nx.Architecture.Tests` (`NoLineBudgetTests`), `prompt-author` |
| Call `DateTime.Now`/`UtcNow` or `Guid.NewGuid()` in logic that tests must control | Inject `TimeProvider` for time and use `Guid.CreateVersion7()` / `<Id>.NewVersion7()` for UUIDv7 identifiers | `csharp-aot`, `testing` |

## Privacy, logging, storage

| Do not | Instead | Owner |
|:--|:--|:--|
| Put message text, file names, or contact PII in push payloads (FCM, APNs, desktop) | Send ids and counts only. The client fetches the content over Nalix after wake-up | push domain skill, `testing` |
| Log message text, attachments, phone numbers or emails, tokens, presigned URLs, Zalo cookies, or FB page tokens | Use structured ids only, through `[LoggerMessage]` / `LoggerMessage.Define` (see `csharp-aot` Logging) | `csharp-aot` |
| Create public buckets, public object URLs, or long-lived or unexpiring presigned URLs | Private buckets, short-expiry presign issued after a membership check | storage domain skill |
| Use user-supplied file names or paths as object keys | Use server-generated keys. Keep the original name as metadata in the DB | storage domain skill |
| Send binary media through Nalix packets | Upload and download via presigned URLs. Packets carry metadata only | storage domain skill |
| Add E2EE, or skip encryption in transit or at rest | Nalix handshake/AEAD and/or TLS in transit; at-rest encryption on the DB and storage | architecture domain skill |
| Add personal-data fields without purpose, retention, and a deletion path | Update the data inventory (VN PDPL 91/2025 + Decree 356/2025) | `review-gates` Gate 5 |

## Surface area & protocol

| Do not | Instead | Owner |
|:--|:--|:--|
| Add any HTTP/REST endpoint beyond the sidecar allowlist (FB webhook, file presign, `/healthz`) | Put the app command over a Nalix packet. Server key probing uses direct Nalix WebSocket TOFU (`ServerProbeClient`) | `review-gates` Gate 6 |
| Add a second realtime framework (SignalR, gRPC streaming, raw WebSocket server, MQTT) | Nalix only | architecture domain skill |
| Change a wire shape without updating handlers, clients, tests, `wire-manifest.v1.txt` and docs in the same PR, edit `WireHello`/`WireHelloReply`/`MutationResult`, or reuse a retired opcode in the same development cycle | Follow the development-phase wire rule in `nalix-core/reference/packets-and-opcodes.md` | `review-gates` protocol rules, `testing` |
| Leave a non-wire public/internal member on a `[GenerateFormatter]` type unattributed | Mark it `[SerializeIgnore]` (unattributed members serialize at `int.MaxValue`) | protocol domain skill |
| Use opcodes `0x0000–0x00FF` | They are reserved for Nalix (`NALIX035`). Use the per-module `*OpCode` bands (`0x1000–0x13FF` Identity, `0x2000–0x2FFF` Chat, `0x4000–0x4FFF` Omnichannel, `0x6000–0x63FF` Storage, `0x7F00–0x7FFF` Shared) | protocol domain skill |
| Hand-edit generated code (`*.g.cs`, `obj/`, source-generator output, `*.Designer.cs`, Avalonia-generated XAML code) | Change the source or the attribute that drives the generator | `csharp-aot` |
| Edit Nalix or Zalo.Net source from an Nx task | Open an upstream change in that repo and consume the new version | `csharp-aot` reference |

## Omnichannel

| Do not | Instead | Owner |
|:--|:--|:--|
| Send to a customer (Zalo/Facebook) automatically without a human agent action | Agent-triggered sends only. Auto-replies or bots require a designed, ADR-approved feature with opt-in and audit | `omnichannel` |
| Process a Facebook webhook without verifying `X-Hub-Signature-256` over the raw body | Verify the HMAC first, reject on mismatch, then deserialize | `omnichannel` |
| Support FB comments, Instagram, or Zalo OA in v1 | Messenger messages and Zalo personal accounts only (OA later) | `omnichannel` |
| Do bulk or marketing sends, bots/auto-replies, contact-list scraping, bulk phone-lookup sweeps, or Zalo group administration | Allowed Zalo scope is the list in the `omnichannel` skill (groups receive/reply/members, manual capped friend requests and find-by-phone, pin/mute/labels sync default off); anything else needs an owner decision | `omnichannel` |
| Branch on `ChannelKind` (or a provider name) in Domain, Application, Handlers, Host, clients or the shared connector runtime | Add a field to `ChannelCapabilitiesTable` and read the capability; a new platform is a table row plus a connector satellite | `omnichannel` |
| Add an HTTP webhook for a new platform to `Nx.Sidecar` | Requires an explicit owner amendment of `AGENTS.md`; today the Sidecar serves Facebook only | `omnichannel` |
| Store Zalo session credentials or FB page tokens in plaintext or in the repo | Encrypt them at rest in a secret store, scoped per organization | `omnichannel` |

## Repo & process

| Do not | Instead | Owner |
|:--|:--|:--|
| Commit secrets, tokens, certificates, `.env`, customer data, or real phone numbers (tests and screenshots included) | Use a secret store or environment variables, and synthetic fixtures | `review-gates` |
| Mention, reference, or depend on external legacy systems, their paths, ADRs, or opcode numbers | Nx is standalone. Write its own ADRs and opcode bands | `review-gates` |
| Invent file paths in skills or docs as if they exist, or fake a citation of a Nalix API | Say "intended layout", or "verify in Nalix source" | all |
| Commit to `master`, report placeholder or unfinished work as done, or claim a build you did not run | Use a branch + PR, name the blocker, report honest evidence | `review-gates` |
| Use wall-clock sleeps, fixed ports, or real external services in tests | Use `FakeTimeProvider`, a free-port helper, signals with bounded timeouts, and fakes | `testing` |
| Refactor broadly inside a feature PR | Keep to one concern per PR | `review-gates` |
