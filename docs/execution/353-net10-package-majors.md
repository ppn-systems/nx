# 353 — Keep the .NET platform packages on major 10 while the target framework is net10.0

> **Type:** chore
> **Scope:** shared: central package versions, Dependabot rules and one architecture guard. No product code.
> **Depends on:** none
> **Declared paths:**
> - `Directory.Packages.props`
> - `.github/dependabot.yml`
> - `tests/architecture/Nx.Architecture.Tests/PlatformPackageMajorTests.cs`

## Context

`AGENTS.md` locks the runtime to .NET 10. The Dependabot PR #466 moved seven packages to major 11 while every project still targets `net10.0`, so the portal now mixes `Microsoft.AspNetCore.Components.WebAssembly` 10.0.16 with a DevServer and Localization from 11, and server and satellites use Npgsql 11 on .NET 10. CI on master is green, so this is alignment and risk reduction before the next production image, not a fix for a known failure. The same bump would come back every Monday unless Dependabot is told to skip these majors.

## Findings

- Verified: the target framework is `net10.0` — `Directory.Build.props:4`; also `net10.0-android` in `app/Nx.Android/Nx.Android.csproj:8` and `net10.0-ios` in `app/Nx.iOS/Nx.iOS.csproj:6`.
- Verified: commit `d4dfeea` (#466) changed only `Directory.Packages.props`. The versions before it were `Microsoft.Extensions.Logging.Abstractions`, `Microsoft.Data.Sqlite.Core`, `Microsoft.Extensions.Logging.Console`, `System.Security.Cryptography.ProtectedData`, `Microsoft.AspNetCore.Components.WebAssembly.DevServer`, `Microsoft.Extensions.Localization` = `10.0.16`, and `Npgsql` = `10.0.3`.
- Verified: the `dotnet-major` group in `.github/dependabot.yml` takes every major NuGet update and the nuget entry has no `ignore` list.
- Verified: no `packages.lock.json` exists in the repository.
- Suspected: none.

## Tasks

1. `Directory.Packages.props`: set the six Microsoft/System packages listed above to `10.0.16` and `Npgsql` to `10.0.3`. Change no other line.
2. `.github/dependabot.yml`: in the `nuget` entry only, add an `ignore` list with one item per pattern `Microsoft.Extensions.*`, `Microsoft.AspNetCore.*`, `Microsoft.Data.Sqlite*`, `System.Security.Cryptography.ProtectedData` and `Npgsql`, each with `update-types: ["version-update:semver-major"]`. Put a one-line comment above it: these follow the .NET major of the target framework and are raised together with it. Keep both groups; minor and patch updates must still arrive.
3. Add `tests/architecture/Nx.Architecture.Tests/PlatformPackageMajorTests.cs`, `public sealed class PlatformPackageMajorTests`, reading files through `RepositoryLayout.Root` as `NuGetSourceTests` does:
   - `[Fact] PlatformPackages_CentralVersions_MatchTargetFrameworkMajor`: parse the major from the `net<major>.0` target framework in `Directory.Build.props` (do not hard-code 10); parse `Directory.Packages.props` with `XDocument`; for every `PackageVersion` whose `Include` matches one of the five patterns, assert that the major of `Version` equals it. Assert that the matched set is non-empty and contains `Npgsql`. The failure message lists every offending package and version.
   - `[Fact] Dependabot_NugetEntry_IgnoresPlatformMajors`: for each of the five patterns assert that the text of the nuget entry (from `package-ecosystem: "nuget"` up to the next `package-ecosystem:`) contains its `dependency-name` item followed by the semver-major update type. Normalise `\r` first.

## Constraints

- `csharp-aot`, `testing`, `do-not-do`: two-line PPN Systems Apache-2.0 header, explicit types (no `var`), file-scoped namespace, `[GeneratedRegex]` for any regex.
- Plausible wrong fix: raising `Microsoft.AspNetCore.Components.WebAssembly` or the target framework to 11. The runtime is locked to .NET 10 in `AGENTS.md`.
- Plausible wrong fix: ignoring all NuGet majors. Packages such as Avalonia, xunit and AWSSDK must still get major update PRs.
- If a downgrade raises NU1605 or NU1608 because another package requires major 11, do not suppress it: open a `blocked` issue with the exact output.
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue.

## Definition of done

- [ ] The seven packages have exactly the versions in task 1, and `git diff origin/master -- Directory.Packages.props` shows seven changed lines.
- [ ] `PlatformPackageMajorTests.PlatformPackages_CentralVersions_MatchTargetFrameworkMajor` passes, and fails when `Npgsql` is temporarily set to `11.0.0` (check, then restore).
- [ ] `PlatformPackageMajorTests.Dependabot_NugetEntry_IgnoresPlatformMajors` passes.
- [ ] Every `Verification` command exits `0`, builds with `0 Warning(s), 0 Error(s)`.
- [ ] The PR's CI is green, including every `Native AOT publish` job and the mobile head.

## Verification

```bash
# Sequential, one project at a time.
dotnet build server/Nx.Host/Nx.Host.csproj -c Release
dotnet build satellites/Nx.Connector.Zalo/Nx.Connector.Zalo.csproj -c Release
dotnet build satellites/Nx.Connector.Messenger/Nx.Connector.Messenger.csproj -c Release
dotnet build satellites/Nx.FCM/Nx.FCM.csproj -c Release
dotnet build satellites/Nx.Sidecar/Nx.Sidecar.csproj -c Release
dotnet build wasm/Nx.Web/Nx.Web.csproj -c Release
dotnet build app/Nx.Desktop/Nx.Desktop.csproj -c Release
dotnet test tests/wasm/Nx.Web.Tests/Nx.Web.Tests.csproj -c Release --verbosity minimal
dotnet test tests/app/Nx.UI.Tests/Nx.UI.Tests.csproj -c Release --verbosity minimal
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
```

Testcontainers classes need Docker; if it is missing, leave them to CI and say so in the PR body.

## Out of scope

- Moving to .NET 11, the Avalonia 12.2 update, the postgres image and any other dependency.
- Any product code change.
