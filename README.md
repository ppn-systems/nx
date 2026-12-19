# Nx

Internal-team chat and omnichannel inbox platform built on **Nalix** and **Avalonia UI**.

## Overview

- **Internal chat:** 1-1 DMs, organization-wide public and private channels, threads, emoji reactions, edit/recall, read receipts, typing indicators, `@user`/`@all` mentions, media attachments, Vietnamese-aware search, pins, drafts, auto-groups, and audited read-only oversee mode.
- **Omnichannel inbox:** Personal Zalo (`Zalo.Net`) and Facebook Page Messenger in a unified agent inbox with assignment, auto-distribution, tags, internal notes, quick replies, and merged contacts.
- **Multi-server client:** Avalonia 12 apps for Windows, macOS, Android, and iOS with a "choose server" flow that probes the server over Nalix WebSocket, confirms its key fingerprint (TOFU), and pins its public key.
- **Strict tenancy:** Per-organization isolation (`organization_id` in every table and query, fail-closed). One organization lives on one node; no cross-organization messaging.

## Repository Layout

| Folder | Contents |
|:--|:--|
| `contracts/` | Shared Nalix wire packets & opcodes (`Nx.Contracts.{Common,Identity,Chat,Omnichannel,Storage}`) |
| `server/` | Core realtime server (`Nx.{Domain,Abstractions,Application,Infrastructure,Handlers,Host}`) |
| `satellites/` | Independent satellite processes (`Nx.Sidecar`, `Nx.Connector.Zalo`, `Nx.Connector.Messenger`, `Nx.FCM`) |
| `ui/` | Shared UI layers (`Nx.UI.{Core,Storage,Showcase,ViewModels,Components}`) |
| `client/` | Nalix client transport and session lifecycle (`Nx.{Socket,Client.Sessions}`) |
| `app/` | Shell & platform heads (`Nx.{Shell,Desktop,Android,iOS}`) |
| `wasm/` | Blazor WebAssembly admin portal (`Nx.Web`, `Nx.Web.ViewModels`) |
| `deploy/` | Compose files, Dockerfiles, remote deploy script, SeaweedFS config |
| `docs/` | Deployment docs and numbered execution prompts |
| `scripts/` | Repository administration scripts |
| `tests/` | Unit, architecture, contract, integration (Testcontainers), and Avalonia headless UI tests |
| `.agents/` | Project agent rules and skills |

## Build & Test

Requires **.NET 10 SDK** (or newer with `net10.0` targeting).

```bash
dotnet build server/Nx.Host/Nx.Host.csproj
dotnet build satellites/Nx.Sidecar/Nx.Sidecar.csproj
dotnet build app/Nx.Desktop/Nx.Desktop.csproj
dotnet test tests/contracts/Nx.Contracts.Tests/Nx.Contracts.Tests.csproj
```

### Local dependencies (development only)

```bash
docker compose -f deploy/docker-compose.dev.yml up -d     # PostgreSQL on localhost:5432 (user nx, database nx), S3 on localhost:8333 (bucket nx-objects)
docker compose -f deploy/docker-compose.dev.yml down      # add -v to wipe data
```

Dev credentials are in the compose file. This file is for development only; production is `deploy/docker-compose.yml`.

See [ARCHITECTURE.md](ARCHITECTURE.md) for system design and [CONTRIBUTING.md](CONTRIBUTING.md) for contribution rules.
