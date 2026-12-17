# Build files, packages, and project layout

Nothing here exists yet. These are the rules for when the build files are created. If an architecture ADR later fixes the layout, the ADR wins and this file gets updated in the same PR.

## Intended project layout (rule, not existing paths)

| Project (namespace = assembly) | Kind | AOT setting |
|:--|:--|:--|
| `Nx.Contracts` | Packets, opcodes, enums, and ids shared by the server and the client SDK | `IsAotCompatible=true` |
| `Nx.Server` (+ `Nx.Server.*` feature libraries if needed) | Nalix host, handlers, services | `PublishAot=true` |
| `Nx.Data` | Npgsql + Dapper.AOT repositories and SQL migrations | `IsAotCompatible=true` |
| `Nx.Sidecar` | ASP.NET Core slim host: FB webhook, presign, discovery | `PublishAot=true` |
| `Nx.Omnichannel.*` | Zalo (Zalo.Net) and Facebook connectors | `IsAotCompatible=true`. TBD: is Zalo.Net AOT-clean? |
| `Nx.Client.*` (`Sdk`, `Core`, `ViewModels`, `UI`, plus the heads `Desktop`, `Android`, `iOS`, `Browser`) | Client. `avalonia-client` owns this layout | `IsAotCompatible=true` on non-UI libraries; Desktop `PublishAot=true`; the other heads per `avalonia-client` |
| `tests/Nx.<Project>.Tests` | xUnit | Not AOT |

Dependency direction: `Contracts` ← `Data` ← `Server`. `Contracts` ← `Client.Sdk` ← `Client.Core` ← `Client.ViewModels` ← `Client.UI` ← heads. The client never references `Server`, `Data`, or `Sidecar`, and `Contracts` references nothing Nx-specific.

Solution format is `.slnx` (as in `avalonia-client`). Every new project must appear in a solution, because CI builds solutions. TBD: one solution or several (server / client).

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
- Mobile and WASM heads may need their own `Directory.Build.props` for workloads. Keep the overrides minimal and commented.
- `global.json` pins the .NET 10 SDK feature band (`rollForward: latestFeature`).

## Directory.Packages.props

- `ManagePackageVersionsCentrally=true` and `CentralPackageTransitivePinningEnabled=true`.
- Group the entries with comments: Nalix, data (Npgsql, Dapper.AOT), sidecar (ASP.NET Core is a framework reference, not a package),
  storage (S3 SDK — TBD: AWSSDK.S3 vs a minimal SigV4 presigner; check AOT warnings first), client (Avalonia 12.x — all Avalonia packages on one version),
  test (xunit.v3, Testcontainers.PostgreSql, Testcontainers.Minio, Avalonia.Headless.XUnit, Microsoft.Extensions.TimeProvider.Testing).
- Nalix references: TBD whether to use NuGet packages from Nalix releases or a `ProjectReference` to `E:\Cs\nalix` during co-development.
  Never mix the two in one build. Never edit Nalix source from an Nx task; file the change upstream.

## Package admission checklist (put the answers in the PR)

1. Why the BCL, Nalix, or an existing package cannot do it.
2. Does it declare `IsAotCompatible` / `IsTrimmable`? Run `dotnet publish -r <rid>` and get zero new IL2xxx/IL3xxx warnings.
3. License is compatible with Apache-2.0 (no GPL, no commercial-only license; note that FluentAssertions v8+ is commercial, so it is not used).
4. Maintained, with no known CVEs. `dotnet list package --vulnerable` stays clean.
5. For the client: it works on every head (Windows, macOS, Android, iOS, Browser) or is isolated behind a platform service interface.

## .editorconfig baseline

Copy the Nalix `.editorconfig` severity levels as a starting point and do not copy its license header text verbatim (the header differs).
These rules are mandatory at `:error`:
`csharp_style_var_* = false`, `dotnet_style_qualification_for_field = false`, `dotnet_style_qualification_for_property|method|event = true`,
naming rules (`_camelCase`, `s_`, `t_`, `I` prefix, PascalCase const), `csharp_style_namespace_declarations = file_scoped`,
`csharp_new_line_before_open_brace = all`, `dotnet_style_require_accessibility_modifiers = always`,
`csharp_prefer_static_anonymous_function = true`, `IDE0130` (namespace matches folder), and max line length 150.
