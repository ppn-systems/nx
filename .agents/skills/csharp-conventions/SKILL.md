---
name: csharp-conventions
description: >-
  C# house rules for Nx that break the build or a guard test when missed:
  file header, explicit types, usings, ConfigureAwait, dead code, type naming,
  logging, JSON and configuration under Native AOT, adding a NuGet package,
  AOT publish. Use before writing or reviewing any C# in this repository, or
  when a build fails on an analyzer, IL2xxx/IL3xxx or code-style error.
---

# C# conventions

The build is the judge: `TreatWarningsAsErrors`, code style and analyzers all run inside `dotnet build -c Release` (settings in `Directory.Build.props` and `.editorconfig`). There is no separate format step. The rules below are the ones a newcomer breaks first.

## Every file

- Starts with these two lines, tests included (`LayerDependencyTests` checks it):

  ```csharp
  // Copyright (c) 2026 PPN Systems. All rights reserved.
  // Licensed under the Business Source License 1.1. See LICENSE in the repository root.
  ```

  Nx is licensed under BSL 1.1 (`LICENSE`). Migration scripts keep the header they were committed with, because their checksum is stored.

- Explicit types, never `var`. The build does not catch `var`, but the tree has none; keep it so.
- Explicit `using` directives (implicit usings are off); an unused one is an error.
- A folder holds one feature, about 5 to 20 files, under the same name in production, view models and tests; `FolderSizeTests` stops it at 25.
- File-scoped namespace that matches the folder. `this.` on methods, properties and events, not on fields; private static fields start with `s_`.
- Public members of production projects need XML doc comments (missing ones are errors).
- Every `await` in library, server and test code ends with `.ConfigureAwait(false)` (CA2007). View models are the exception.
- Pass the caller's `CancellationToken` through and let its `OperationCanceledException` propagate.

## Names

- A type name never starts with `Nx`, never contains `Nalix` or `Avalonia`, and spells `UI` in capitals. `Nx.*` is for namespaces and assemblies.
- A permission node is named through `PermissionNames` (`contracts/Nx.Contracts.Identity`) and never written as text elsewhere (`PermissionNameGuardTests`).
- The word Organization is never shortened: identifiers, files, SQL objects, resource keys, environment variables, comments, docs (`NamingTests`).
- Server interfaces live in `server/Nx.Abstractions`; client interfaces live in a `*.Abstractions` namespace and have no default members.

## Dead code

Unused private members, unused parameters and production declarations that nothing references fail the build or `DeadCodeGuardTests`. Delete leftovers; do not suppress, and do not add a helper "for later". A member that only a framework calls needs an entry with a reason in that test's allow-list.

## Native AOT

- No reflection-based serialization or service location. Wire packets use Nalix `[SerializePackable]` and `[SerializeOrder]`; JSON always goes through a `JsonSerializerContext`. Reflection fallback is switched off in the AOT executables, so a type missing from the context fails at run time, not at build: register every new JSON type and cover it with a test.
- Never silence IL2xxx/IL3xxx, AOT or nullable warnings with `<NoWarn>`, a pragma or `#nullable disable`. Fix the code. A suppression attribute is acceptable only with a written justification in the code and a sentence in the PR; reviewers treat an unexplained one as a defect.
- Warnings from inside a package appear only at publish. After touching a package version, or a server or satellite executable in a way that could matter for trimming, run what CI runs:

  ```bash
  dotnet restore server/Nx.Host/Nx.Host.csproj -r linux-x64
  dotnet publish server/Nx.Host/Nx.Host.csproj -c Release -r linux-x64 --no-restore
  ```

  A method the AOT compiler cannot compile (an endless generic expansion through an interface, a type that cannot be loaded) fails the publish with `IL1005` naming it: `Directory.Build.props` sets `IlcResilient` to `false`, because ILC's default replaces the method with a throw and succeeds. Fix the method; never turn the setting back on. `IL1005` also fires when a method calls into a missing assembly or member, for example after a package version mismatch; fix the package reference or version there, not the method.

  CI publishes `Nx.Host`, `Nx.Sidecar`, `Nx.Connector.Zalo`, `Nx.Connector.Messenger` and `Nx.FCM`. Nothing publishes the desktop or mobile heads; say so when your change could affect their trimming.

## Packages

- Versions live only in `Directory.Packages.props`; a `Version=` in a `.csproj` fails the restore.
- A new package needs: an AOT publish without new warnings, a licence that allows use in a commercial product under the Business Source License 1.1 (permissive licences such as MIT, BSD or Apache-2.0; no copyleft such as GPL or AGPL, no commercial-only licence), and a line in the PR naming both. `LayerDependencyTests` pins which project may reference which package (Npgsql only in `Nx.Infrastructure`, `Zalo.Net` only in its connector, and so on) and bans EF Core, Dapper, Newtonsoft.Json and FluentAssertions.
- The Nalix packages move together on one version; `Nalix.Database` is the exception and has its own. Nalix and `Zalo.Net` are separate repositories: never patch around them here; their source is not in this checkout, so learn an API from existing call sites and the package's XML docs, and mark anything you could not confirm.

## Logging

- `[LoggerMessage]` declarations live only in each project's `Internal/Logging.cs`, each with an explicit `EventId` that is unique in the repository (`LayerDependencyTests`). Feature logs in `Nx.Application` and `Nx.Host` use `LoggerMessage.Define` in a `*Logging.cs` file. The same test fails on an id repeated across both forms.
- Satellites never pass an exception object to a log call; log the error type (`SatelliteLogExceptionTests`).
- A log field holds ids, counts and enum values only. Never message text, file names, phone numbers, emails, names, tokens, cookies, presigned URLs or provider credentials (D17).
- A deliberate catch-all carries `[SuppressMessage("Design", "CA1031", Justification = "...")]` and logs.

## Other habits the code relies on

- Time comes from an injected `TimeProvider`; ids from `Guid.CreateVersion7()` or the typed id's `NewVersion7()`.
- Configuration is environment variables parsed by hand into an options class (`Parse` method, a constant for each variable name). Error messages name the variable, never its value. No `IConfiguration`, no `IOptions<T>`.
- Server code uses Nalix cryptography only (D6). The Sidecar is not under `server/` and may use the BCL fixed-time compare.
- In handlers and fan-out code use `static` lambdas with a state argument; packets and contexts return to a pool when the handler returns.
- Never hand-edit generated code (`*.g.cs`, `*.Designer.cs`, anything under `artifacts/`); change its source.
