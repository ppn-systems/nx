# Nx — instructions for agents

Nx is an internal-team chat and omnichannel inbox: a Nalix realtime server (.NET 10, Native AOT, PostgreSQL), isolated satellite processes, Avalonia clients and a Blazor WebAssembly admin portal.

This file is loaded in every session. It holds what the code cannot tell you: the owner's decisions, how to build and test here, and which skill to read for which work. For everything else the code, the tests and CI are the truth. If an instruction disagrees with them, follow the code and correct the instruction in the same PR. This does not apply to the owner decisions below or to any security or privacy rule: when code falls short of one of those, the code is wrong. Report it and never adapt the rule to the code.

## Owner decisions

Only the owner changes these. If a task cannot be done without breaking one, stop that part and raise it (unattended: a `blocked` issue, see `prompt-execute`). Cite them by number.

- **D1 Transport.** Nalix over WebSocket (`/ws/`; `MapWebSocket<DefaultProtocol>()` on `server/Nx.Host`, `WebSocketSession` wrapped by `SocketSession` in `socket/Nx.Socket`) is the only realtime and command transport, and every application command is a Nalix packet. Nalix server packages (`Nalix.Hosting`, `Nalix.Network`, `Nalix.Runtime`) stay in `server/Nx.Handlers` and `server/Nx.Host`; `Nalix.SDK` stays in `socket/Nx.Socket`. `Nalix.Abstractions` (`PermissionLevel`) and the `contracts/Nx.Contracts.*` enums are used directly in `server/` and `ui/`, without duplicate wrapper enums.
- **D2 Server key pinning.** SSH-style trust on first use, built into Nalix: an unknown server is probed with `AllowTofu = true` and `PersistTofuKey = false`, the user confirms the server's X25519 public key, and from then on the key is pinned (`AllowTofu = false`). Server discovery is this probe (`ServerProbeClient`), never HTTP.
- **D3 HTTP surface.** `satellites/Nx.Sidecar` (ASP.NET Core, `PublishAot=true`) is the only HTTP surface, and only for: inbound Facebook Messenger webhooks (`X-Hub-Signature-256` verified), file upload/download presign and S3 handoff, and `GET /healthz`. No other HTTP or REST endpoint anywhere. A webhook for another platform needs an explicit owner amendment of this list; nobody adds one by implication.
- **D4 Satellites.** `Nx.Connector.Zalo` (`Zalo.Net`), `Nx.Connector.Messenger` (Meta Graph API outbound) and `Nx.FCM` (push through FCM for Android/iOS, APNs for macOS, WNS for Windows; outbound HTTPS only, no listener) are isolated processes. The connectors talk to `Nx.Host` through PostgreSQL inbox/outbox tables with `LISTEN/NOTIFY` and a periodic fallback sweep; `Nx.FCM` talks to `Nx.Host` only through PostgreSQL (`notification_outbox`, `LISTEN/NOTIFY` on `nx_push`, and a periodic sweep).
- **D5 Wire version.** `WireProtocol.Version` (`ushort`, `Nx.Contracts.Common`) is compared for exact equality (`==`) through `WireHello` (`0x7F01`) and `WireHelloReply` (`0x7F02`) before any other application opcode.
- **D6 Runtime.** .NET 10. Server and satellites are Native AOT and trimming-safe (`PublishAot=true`, warnings are errors). Source generators only: no reflection serializers, no EF Core. Code under `server/` never uses `System.Security.Cryptography`; it uses Nalix cryptography (`Pbkdf2`, `Keccak256`, `Csprng`, `BitwiseOperations.FixedTimeEquals`, `MemorySecurity.ZeroMemory`).
- **D7 Data and storage.** PostgreSQL through Npgsql with hand-written SQL and hand-written `NpgsqlDataReader` mappers; no Dapper, no ORM. Files live in private S3-compatible buckets (Cloudflare R2 for SaaS, SeaweedFS or disk for self-host) behind short-lived presigned URLs.
- **D8 Topology.** SaaS is a shared cluster, sharded so that one organization lives entirely on one node; self-host is single-node Docker Compose. No Redis/Valkey backplane in v1; keep a clean seam for one in case a single organization outgrows a node.
- **D9 Tenancy.** Strict per-organization isolation, fail-closed: `organization_id` in every table and every query. No cross-organization messaging or friending; personal contacts, friend requests, group invitations and stranger-DM classification stay inside one organization.
- **D10 Sign-in and roles.** Standalone authentication: no external tenant registry, no OIDC, no self sign-up, no domain auto-creation. Organizations are created by `ServerBootstrapService` or a system admin; organization admins pre-provision member accounts, which sign in with email and password (Nalix PBKDF2-HMAC-SHA512). Two-tier RBAC: Nalix `PermissionLevel` plus PostgreSQL `organization_role`/`member_role`, evaluated in O(1) through `CompiledRole`; custom roles obey strict `Priority` anti-escalation; `compliance.oversee.read` is granted only explicitly.
- **D11 Clients.** Avalonia 12 for Windows, macOS, Android and iOS; the chat client has no browser head. The heads `app/Nx.{Desktop,Android,iOS}` share `ui/Nx.UI.{Core,Storage,ViewModels,Components}`, `socket/Nx.{Socket,Socket.Sessions}` and `app/Nx.Shell`; `ui/Nx.UI.Showcase` is referenced only by `app/Nx.Desktop` and tests. Localization is standard `.resx` with `vi-VN` as default plus `en-US`. Vietnamese IME (Telex/VNI) and unaccented Vietnamese search are first-class requirements. C# type names never start with `Nx`.
- **D12 Admin portal.** `wasm/` is a Blazor WebAssembly static site for organization administration only: accounts, roles and permissions, device sessions, audit log, channel-account setup, customer tags, shared quick replies, agent availability, customer-care and sales figures, the steps of a deal, administration of chat rooms, storage use, the organization's profile with announcements, and the CRM: the organization's customers with their deals and tasks (amended 2026-12-29). It also keeps staff records, seen only by whom the owner grants it (amended 2026-12-30). It never hosts chat or inbox screens, never shows the text of a message or a conversation, with one exception to showing its content: the file library, where whoever the owner grants it opens the files of public channels and of conversations with customers, profile pictures and logos, and sees of a file of a private channel or of a 1-1 message only its sender, time, kind and size, never its name and never the file; with a second right deletes files of messages, those included; never the text beside a file; every list, every link given out and every deletion is audited (amended 2026-12-31), shows a contact only in the CRM and as the place or sender of a file in the file library, adds no HTTP endpoint to any server process, stores no password or message text in the browser, and reaches `Nx.Host` only through `socket/Nx.Socket` over `wss://`. Its key-trust, server-address and CSP rules are owner decisions too; they are listed in the `admin-portal` skill. The portal moves the organization's logo and the files of staff records directly to and from the one storage address configured at its deployment, loads from it, but never uploads, the pictures members set of themselves and the files of the file library, and moves no other file (amended 2026-12-31).
- **D13 Internal chat (v1).** 1-1 DM, public (organization-wide) and private channels, inline quote-replies (`ReplyToMessageId`), emoji reactions, edit and recall, removal of a message's file by an administrator, which keeps the text of the message (amended 2026-12-31), read receipts and typing, `@user`/`@all` mentions, files/images/video, search, pins, drafts, auto-groups (class/campus/team), read-only audited "oversee" mode, reminders that notify the room at their time and polls, both in internal rooms only; the polls of a Zalo group stand under D16 (amended 2026-12-24 and 2026-12-31). Primary keys are `Guid.CreateVersion7()`, order is a monotonic per-room `long RoomSeq`, and every write is its own per-verb packet.
- **D14 Omnichannel (v1).** Zalo personal and Facebook Page Messenger (messages only: no Facebook comments, Instagram or Zalo OA) are the first channels, not the last. Features: assign, auto-distribution (round-robin or load-based), tags, internal notes, quick replies, unified contact merge, and sales care: the steps of a deal, in one or more pipelines, its value and its outcome, follow-ups that remind the agent, and figures about them, and a book of all customers, which members may add to by hand, import and export; no orders, products, stock or shipping (amended 2026-12-29 and 2026-12-30). Whoever holds the right of the file library may see and delete the files of conversations with customers; the platform keeps its own copy (amended 2026-12-31).
- **D15 Multi-platform standard.** `ChannelCapabilitiesTable` in `contracts/Nx.Contracts.Omnichannel` is the only place that names a platform; nothing else branches on `ChannelKind`. Each platform is its own connector satellite on `satellites/Nx.Satellites.Runtime`, and a new platform changes no inbound or outbound table. The full standard is in the `omnichannel` skill.
- **D16 Zalo personal scope (owner decision 2026-12-20, amended 2026-12-31).** Four additional features are allowed: group chat in groups the account already belongs to, the polls of those groups (see, vote, create, end), manual friend requests and find-by-phone, showing the friend requests an account receives and accepting or declining them, always by an agent and one at a time, and conversation pin/mute/labels sync. Each of them is its own later prompt, always agent-initiated and rate-limited per account. Forbidden: bulk or marketing messaging, bots and auto-replies, automatic answers to friend requests, automatic votes and polls, contact-list scraping, bulk phone-lookup sweeps, group administration. The exact wording and limits are in the `omnichannel` skill; read it before any Zalo work, because these features carry account-ban risk and personal-data exposure.
- **D17 Security and privacy.** Encrypted in transit (Nalix X25519 + ChaCha20-Poly1305, TLS) and at rest; no E2EE. Push payloads (FCM, APNs, WNS) never contain message text; a notification the desktop app makes itself from its own connection names the sender and shows the text unless the member turns that off or the app is locked (amended 2026-12-28). Nx complies with Vietnam PDP Law 91/2025 and Decree 356/2025. For the Zalo features of D16, phone numbers and group member data are personal data: no phone number, member name or message text in logs, push payloads or audit payloads; list views mask them by default; PDP export and erase cover them. The data on a device opens only with a value the server gives a member who is signed in, and closes after 15 minutes without a connection (amended 2026-12-25).
- **D18 Repository.** `Nx.sln` (production projects only), `Directory.*.props`, `nuget.config`, `.editorconfig`, `.dockerignore` and this file stay at the root; no compose or other deployment file lives there. Nothing references or depends on external legacy systems, their paths, ADRs or opcode numbers.

## Build and test

- Run one `dotnet` command at a time, on a `.csproj`, with `-c Release`. All projects write to one shared `artifacts/` tree, so parallel runs corrupt each other. Never build `Nx.sln`: it contains the mobile heads, which need workloads.
- In a cloud session `dotnet` is at `/root/.dotnet`, there is no Docker and no mobile workload.

```bash
dotnet build <path/to/project.csproj> -c Release
dotnet test <path/to/tests.csproj> -c Release --no-build --verbosity minimal
```

- Integration tests (`Category=Integration`) need Docker and fail without it; they do not skip. Without Docker add `--filter "Category!=Integration"` and say so in the PR.
- After any code change also run `tests/architecture/Nx.Architecture.Tests`. Most repository rules fail there, and its error messages name the remedy.
- CI is green when the single check `CI gate` is green. A PR that touches only `docs/` (no file that a project embeds), `.agents/` or `*.md` runs no build and no test, yet `NamingTests` scans every text file: the word Organization is never shortened, anywhere. Run that test yourself for such a PR.

## Before you report work as done

- Every command you report was run in this session, and you give its result. Say what the environment could not run.
- A test you added fails when your change is reverted. A test asserts behaviour or a tree-wide rule, never the text of one file or a line count.
- The diff holds only the task's files. No secret, token, `.env`, customer data or real phone number, in tests and screenshots too.
- Work on a branch with a PR, never on `master`. Subjects follow Conventional Commits. One concern per PR.

## Skills

Skills are in `.agents/skills/<name>/SKILL.md`. Read the ones whose row matches before you start that work; they list the files that must change together and the rules no test enforces.

| Work | Skill |
|:--|:--|
| Any C# edit: conventions that break the build, AOT, packages, logging | `csharp-conventions` |
| A packet, opcode, wire DTO, handler, middleware or socket client | `wire-and-handlers` |
| SQL, a store, a migration, tenant isolation | `postgres-and-tenancy` |
| Sign-in, sessions, roles and permissions, audit, personal data (PDP), retention | `identity-and-privacy` |
| Rooms, messages, ordering, sync, recall, reactions, mentions, receipts, search, oversee | `chat-rules` |
| Zalo, Messenger, connectors, Sidecar webhook, contacts, routing, a new platform | `omnichannel` |
| Avalonia views and view models, localization, Vietnamese IME, local storage, mobile heads | `avalonia-client` |
| Anything under `wasm/` | `admin-portal` |
| Writing or changing tests, fixtures, guard tests | `testing` |
| `deploy/`, `.github/workflows/`, environment variables, a new project | `deploy-and-ci` |
| Writing a numbered prompt | `prompt-author` |
| Executing a numbered prompt | `prompt-execute` |
| Reviewing a prompt's PR | `prompt-review` |
| Coordinating executor and reviewer sessions | `prompt-orchestrate` |
| Editing this file or a skill | `agent-instructions` |
