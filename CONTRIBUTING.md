# Contributing to Nx

Thank you for contributing to **Nx**. Please read [AGENTS.md](AGENTS.md) and [ARCHITECTURE.md](ARCHITECTURE.md) before opening a pull request.

## Repository Layout

`Nx.sln` at the root contains production projects only (no `tests/`). Per-folder `.slnx` solutions are available for scoped builds (`contracts/Nx.Contracts.slnx`, `server/Nx.Host.slnx`, `satellites/Nx.Satellites.slnx`, `ui/Nx.UI.slnx`, `app/Nx.Desktop.slnx`, `app/Nx.Mobile.slnx`, `wasm/Nx.Web.slnx`, and `tests/Nx.Tests.slnx`).

| Folder | Contents |
|:--|:--|
| `contracts/` | Shared Nalix wire packets & opcodes (`Nx.Contracts.{Common,Identity,Chat,Omnichannel,Storage}`) |
| `server/` | Core realtime server (`Nx.{Domain,Abstractions,Application,Infrastructure,Handlers,Host}`) |
| `satellites/` | Independent satellites & shared libraries (`Nx.Sidecar`, `Nx.Connector.Zalo`, `Nx.Connector.Messenger`, `Nx.FCM`, `Nx.Satellites.{Http,Media,Runtime}`) |
| `ui/` | Shared UI layers (`Nx.UI.{Core,Storage,Showcase,ViewModels,Components}`) |
| `socket/` | Nalix client transport and session lifecycle (`Nx.{Socket,Socket.Sessions}`) |
| `app/` | Shell & platform heads (`Nx.{Shell,Desktop,Android,iOS}`) |
| `wasm/` | Blazor WebAssembly admin portal (`Nx.Web`, `Nx.Web.ViewModels`) |
| `deploy/` | Compose files, Dockerfiles, backup scripts, remote deploy script, Postgres/SeaweedFS config |
| `docs/` | Deployment docs, client secret storage doc, assets, and numbered execution prompts |
| `scripts/` | Repository administration scripts (`gh-bootstrap-environments.sh`) |
| `tests/` | Unit, architecture, contract, integration (Testcontainers), Avalonia headless UI, portal, and deploy shell tests (`Nx.Server.TestDoubles` and `Nx.Satellites.TestDoubles` are shared fakes) |
| `.agents/` | Project agent rules and skills |

## Build & Test

Requires a **.NET 10 SDK** (`global.json` accepts no other major version)

```bash
dotnet build server/Nx.Host/Nx.Host.csproj
dotnet build satellites/Nx.Sidecar/Nx.Sidecar.csproj
dotnet build app/Nx.Desktop/Nx.Desktop.csproj
dotnet test tests/contracts/Nx.Contracts.Tests/Nx.Contracts.Tests.csproj
```

### Line endings

`.gitattributes` checks every text file out with LF, also on Windows; only `Nx.sln` is CRLF. A checkout made before that file keeps its CRLF files until they are written again. Commit or stash your work first, because the second command discards it:

```bash
git rm -r --cached -q .
git reset --hard
```

Any database that a Host built from a CRLF checkout has migrated holds other checksums, and a Host built from LF refuses it with "checksum mismatch": a development, staging or self-host database alike. The published images are built from LF and are not affected. Create a development database again (`docker compose -f deploy/docker-compose.dev.yml down -v`, then `up -d`). Nx has no tool that rewrites stored checksums, and `down -v` deletes the data: for a database whose data has to be kept, ask the maintainers before you change anything in it.

### Local dependencies (development only)

```bash
docker compose -f deploy/docker-compose.dev.yml up -d     # PostgreSQL on localhost:5432 (user nx, database nx), S3 on localhost:8333 (bucket nx-objects)
docker compose -f deploy/docker-compose.dev.yml down      # add -v to wipe data
```

Dev credentials are in the compose file. This file is for development only; production/staging uses `deploy/docker-compose.yml` (see [docs/deploy/README.md](docs/deploy/README.md)).

## Development Rules

- **Branching:** Never commit directly to `master`. Create a feature/fix branch and open a PR against `master`.
- **Code style:** `.editorconfig` and `<TreatWarningsAsErrors>true</TreatWarningsAsErrors>` are enforced on build. Run `dotnet build` locally before pushing. Never prefix C# type names with `Nx`.
- **Native AOT & trimming:** Do not introduce reflection-based serializers, EF Core, or unannotated trim/AOT suppressions (`IL2xxx`/`IL3xxx`). Server projects (`server/`) forbid `System.Security.Cryptography` and must use Nalix cryptography.
- **Central Package Management:** All NuGet package versions live in `Directory.Packages.props`. Never put `Version=` in a `.csproj`.
- **Organization isolation:** Every domain table and SQL query must be scoped by `organization_id` and accompanied by a multi-tenant isolation test.
- **Multi-platform standard:** Do not branch on `ChannelKind` outside `ChannelCapabilitiesTable` in `Nx.Contracts.Omnichannel`.
- **Wire changes:** Until the first public release, wire contracts may change freely, but handlers, clients, tests, [`tests/contracts/Nx.Contracts.Tests/wire-manifest.v1.txt`](tests/contracts/Nx.Contracts.Tests/wire-manifest.v1.txt), and docs must change in the same PR while `WireProtocol.Version` stays `1` (see `.agents/skills/wire-and-handlers/SKILL.md`).
- **Sidecar boundary:** Do not add HTTP/REST endpoints to `Nx.Sidecar` beyond Facebook webhooks, file presign, and `/healthz` without an explicit owner amendment of decision D3 in `AGENTS.md`.

## Pull Request Checklist

1. Keep each PR focused on a single concern.
2. Ensure all affected projects and tests build with zero warnings.
3. Include unit and/or integration tests for behavior changes.
4. Never commit secrets, certificates, `.env` files, or real customer/phone data.

## Licensing of Contributions

Nx is distributed under the [Business Source License 1.1 (BSL 1.1)](LICENSE). By submitting a pull request or other contribution, you grant PPN Systems permission to distribute your contribution under the BSL 1.1, the Change License (Apache License 2.0), and separate commercial licenses.
