# Contributing to Nx

Thank you for contributing to **Nx**. Please read [AGENTS.md](AGENTS.md) and the rules below before opening a pull request.

## Development Rules

- **Branching:** Never commit directly to `master`. Create a feature/fix branch and open a PR against `master`.
- **Code style:** `.editorconfig` and `<TreatWarningsAsErrors>true</TreatWarningsAsErrors>` are enforced on build. Run `dotnet build` locally before pushing.
- **Native AOT & trimming:** Do not introduce reflection-based serializers, EF Core, or unannotated trim/AOT suppressions (`IL2xxx`/`IL3xxx`).
- **Central Package Management:** All NuGet package versions live in `Directory.Packages.props`. Never put `Version=` in a `.csproj`.
- **Organization isolation:** Every domain table and SQL query must be scoped by `organization_id` and accompanied by a multi-tenant isolation test.
- **Wire changes:** Until the first public release, wire contracts may change freely, but handlers, clients, tests, `wire-manifest.v1.txt` and docs must change in the same PR and `WireProtocol.Version` stays `1` (see `.agents/skills/nalix-core/reference/packets-and-opcodes.md`).
- **Sidecar boundary:** Do not add HTTP/REST endpoints to `Nx.Sidecar` beyond webhooks, file presign, and `/healthz` without an approved ADR.

## Pull Request Checklist

1. Keep each PR focused on a single concern.
2. Ensure all affected projects and tests build with zero warnings.
3. Include unit and/or integration tests for behavior changes.
4. Never commit secrets, certificates, `.env` files, or real customer/phone data.
