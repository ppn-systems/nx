# Build files, packages, and project layout

These are the rules for the build files. If an architecture ADR changes the layout, the ADR wins and this file gets updated in the same PR.

## Locked project layout

| Project (namespace = assembly) | Kind | AOT setting |
|:--|:--|:--|
| `contracts/Nx.Contracts.{Common,Identity,Chat,Omnichannel,Storage}` | Packets, per-module `*OpCode` static classes, enums, and ids shared by server, satellites, and `Nx.Socket` | `IsAotCompatible=true` |
| `server/Nx.{Domain,Abstractions,Application,Infrastructure,Handlers}` | Domain, ports, use cases, Npgsql (hand-written SQL and readers) + S3, and Nalix handlers | `IsAotCompatible=true` |
| `server/Nx.Host` | Nalix host entrypoint | `PublishAot=true` |
| `satellites/Nx.Sidecar` | ASP.NET Core slim host: FB webhook, S3 presign, `/healthz` | `PublishAot=true` |
| `satellites/Nx.FCM` | Push delivery satellite (outbound HTTPS only; PG `notification_outbox` + `LISTEN/NOTIFY`) | `PublishAot=true` |
| `satellites/Nx.Connector.{Zalo,Messenger}` | Isolated Zalo (`Zalo.Net`) and Meta Graph API outbound satellites (PG inbox/outbox + `LISTEN/NOTIFY`) | `PublishAot=true` (TBD: verify `Zalo.Net` AOT-cleanliness) |
| `ui/Nx.UI.{Core,Storage,Showcase,ViewModels,Components}` | Shared Avalonia UI core, storage, showcase, ViewModels, and components | `IsAotCompatible=true` on Core/Storage/Showcase/ViewModels; per `avalonia-client` |
| `client/Nx.{Socket,Client.Sessions}`, `app/Nx.{Shell,Desktop,Android,iOS}` | `Nx.Socket` (`Nalix.SDK` wrapper), `Nx.Client.Sessions` (session lifecycle state machine; no Nalix, no Avalonia), `Nx.Shell` (shared Avalonia `Application`), and native heads (Win/macOS, Android, iOS; the chat client has no Browser/WASM head; the admin portal under `wasm/` is Blazor WebAssembly) | `IsAotCompatible=true` on `Nx.Socket`; `Nx.Desktop` `PublishAot=true`; mobile heads per `avalonia-client` |
| `wasm/Nx.{Web,Web.ViewModels}` | Blazor WebAssembly admin portal (`Nx.Web`, `Microsoft.NET.Sdk.BlazorWebAssembly`, static site) and its UI-free ViewModels; talks to `Nx.Host` only through `Nx.Socket` | `IsAotCompatible=true` inherited from root props; no `PublishAot` |
| `tests/architecture/Nx.Architecture.Tests`, `tests/contracts/Nx.Contracts.Tests`, `tests/server/Nx.{Application,Host}.Tests`, `tests/server/Nx.Server.TestDoubles` and `tests/satellites/Nx.Satellites.TestDoubles` (shared fakes, `IsTestProject=false`), `tests/satellites/Nx.{Sidecar,Connector.Zalo,FCM}.Tests`, `tests/client/Nx.{Socket,Client.Sessions}.Tests`, `tests/app/Nx.UI.Tests`, `tests/wasm/Nx.Web.Tests` | xUnit 2.9.x | Not AOT |

Dependency direction: `Nx.Contracts.*` ← `Nx.Domain` ← `Nx.Abstractions` ← `Nx.Application` ← `Nx.Infrastructure` / `Nx.Handlers` ← `Nx.Host` (satellites depend on `Nx.Contracts.*` / `Nx.Abstractions` / `Nx.Infrastructure` as needed). Client: `Nx.Contracts.*` ← `Nx.UI.Core` ← `Nx.UI.ViewModels` ← `Nx.UI.Components` ← `Nx.Shell` ← `Nx.Desktop` / `Nx.Android` / `Nx.iOS`; `Nx.Shell` also references `Nx.Socket` (← `Nx.Contracts.*`), `Nx.Client.Sessions` (← `Nx.Contracts.Common`, `Nx.Contracts.Identity`) and `Nx.UI.Storage` (← `Nx.UI.Core`). Admin portal: `Nx.Contracts.*` ← `Nx.Socket` ← `Nx.Web.ViewModels` ← `Nx.Web`. The client never references `server/*` or `satellites/*`, and `Nx.Contracts.*` references nothing Nx-specific.

There is **no root `.slnx`** file; build and test target `.csproj` files directly.

## Directory.Build.props (root) — required properties

```xml
<TargetFramework>net10.0</TargetFramework>
<LangVersion>14</LangVersion>            <!-- or latest; never preview without an ADR -->
<Nullable>enable</Nullable>
<ImplicitUsings>disable</ImplicitUsings>
<TreatWarningsAsErrors>true</TreatWarningsAsErrors>
<AnalysisLevel>latest-recommended</AnalysisLevel>
<EnforceCodeStyleInBuild>true</EnforceCodeStyleInBuild>
<GenerateDocumentationFile>true</GenerateDocumentationFile>
<Deterministic>true</Deterministic>
<ContinuousIntegrationBuild Condition="'$(CI)' == 'true'">true</ContinuousIntegrationBuild>
<RootNamespace>$(MSBuildProjectName)</RootNamespace>
```

- `tests/Directory.Build.props` imports the root file, then sets `IsPackable=false`, `IsAotCompatible=false`, and may relax `CS1591`. It must not relax nullable or warnings-as-errors.
- Mobile heads (`Nx.Android`, `Nx.iOS`) may need their own `Directory.Build.props` for workloads. Keep the overrides minimal and commented.
- The .NET 10 SDK is selected by CI with `dotnet-version: "10.0.x"` (`.github/workflows/ci.yml`); no `global.json` is committed (Owner question 2).

## Directory.Packages.props

- `ManagePackageVersionsCentrally=true` and `CentralPackageTransitivePinningEnabled=true`.
- Group the entries with comments: Nalix, data (Npgsql), sidecar (ASP.NET Core is a framework reference, not a package),
  storage (S3 SDK — TBD: AWSSDK.S3 vs a minimal SigV4 presigner; check AOT warnings first), client (Avalonia 12.x — all Avalonia packages on one version),
  test (xunit 2.9.x, xunit.runner.visualstudio, Testcontainers.PostgreSql, Testcontainers (generic, SeaweedFS), Avalonia.Headless, Avalonia.Skia, Microsoft.Extensions.TimeProvider.Testing).
- Nalix references: TBD whether to use NuGet packages from Nalix releases or a `ProjectReference` to `E:\Cs\nalix` during co-development.
  Never mix the two in one build. Never edit Nalix source from an Nx task; file the change upstream.

## Package admission checklist (put the answers in the PR)

1. Why the BCL, Nalix, or an existing package cannot do it.
2. Does it declare `IsAotCompatible` / `IsTrimmable`? Run `dotnet publish -r <rid>` and get zero new IL2xxx/IL3xxx warnings.
3. License is compatible with Apache-2.0 (no GPL, no commercial-only license; note that FluentAssertions v8+ is commercial, so it is not used).
4. Maintained, with no known CVEs. `dotnet list package --vulnerable` stays clean.
5. For the client: it works on every supported head (Windows, macOS, Android, iOS) or is isolated behind a platform service interface.

## .editorconfig baseline

Copy the Nalix `.editorconfig` severity levels as a starting point and do not copy its license header text verbatim (the header differs).
These rules are mandatory at `:error`:
`csharp_style_var_* = false`, `dotnet_style_qualification_for_field = false`, `dotnet_style_qualification_for_property|method|event = true`,
naming rules (`_camelCase`, `s_`, `t_`, `I` prefix, PascalCase const), `csharp_style_namespace_declarations = file_scoped`,
`csharp_new_line_before_open_brace = all`, `dotnet_style_require_accessibility_modifiers = always`,
`csharp_prefer_static_anonymous_function = true`, `IDE0130` (namespace matches folder), and max line length 150.
