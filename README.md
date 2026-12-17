# Nx

Internal-team chat and omnichannel inbox platform built on **Nalix** and **Avalonia UI**.

## Overview

- **Internal chat:** 1-1 DMs, org-wide public and private channels, threads, emoji reactions, edit/recall, read receipts, typing indicators, `@user`/`@all` mentions, media attachments, Vietnamese-aware search, pins, drafts, auto-groups, and audited read-only oversee mode.
- **Omnichannel inbox:** Personal Zalo (`Zalo.Net`) and Facebook Page Messenger in a unified agent inbox with assignment, auto-distribution, tags, internal notes, quick replies, and merged contacts.
- **Multi-server client:** Avalonia 12 apps for Windows, macOS, Android, and iOS with a "choose server" discovery flow, Tenant Registry activation verification, and server public-key pinning.
- **Strict tenancy:** Per-organization isolation (`organization_id` in every table and query, fail-closed). One organization lives on one node; no cross-org messaging.

## Repository Layout

| Folder | Contents |
|:--|:--|
| `contracts/` | Shared Nalix wire packets & opcodes (`Nx.Contracts.{Common,Identity,Chat,Omnichannel,Storage}`) |
| `server/` | Core realtime server (`Nx.{Domain,Abstractions,Application,Infrastructure,Handlers,Host}`) |
| `satellites/` | Independent satellite processes (`Nx.Sidecar`, `Nx.Connector.Zalo`, `Nx.Connector.Messenger`) |
| `ui/` | Shared UI layers (`Nx.UI.{Core,ViewModels,Components}`) |
| `app/` | Client transport & platform heads (`Nx.{Socket,Shell,Desktop,Android,iOS}`) |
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

See [ARCHITECTURE.md](ARCHITECTURE.md) for system design and [CONTRIBUTING.md](CONTRIBUTING.md) for contribution rules.
