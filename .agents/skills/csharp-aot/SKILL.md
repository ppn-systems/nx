---
name: csharp-aot
description: >-
  Use when writing or reviewing any Nx C# (Nalix server, HTTP sidecar, shared
  contracts, client SDK, Avalonia ViewModels, tests) or when editing
  Directory.Build.props / Directory.Packages.props / .editorconfig — C# 14 /
  .NET 10 style, nullable, naming, file layout, central package management,
  Native AOT and trimming rules (source-gen only: Nalix formatters,
  System.Text.Json contexts, LoggerMessage), async rules, and hot-path
  allocation discipline. Load when a build fails on an analyzer, IL2xxx, or IL3xxx warning.
---

# C# 14, .NET 10 & Native AOT for Nx

Nx follows the Nalix house style because one owner maintains both. `.editorconfig` encodes it and
`TreatWarningsAsErrors=true` turns any violation into a build failure. If this skill and `.editorconfig` disagree, fix one of them in the same PR.

## Non-negotiables

- **Server and sidecar are Native AOT** (`PublishAot=true`). Every library they reference sets `IsAotCompatible=true`
  (this implies `IsTrimmable` and turns on the trim, AOT, and single-file analyzers). Treat IL2xxx/IL3xxx warnings as errors and never suppress them.
- **No runtime reflection on any production path.** Generate the code at build time instead:
  wire packets use Nalix `[GenerateFormatter]` + `[SerializeOrder(n)]`, SQL uses hand-written Npgsql readers (no mapper library),
  sidecar JSON uses a `JsonSerializerContext`, and logs use `[LoggerMessage]` or `LoggerMessage.Define` (see Logging).
- **Nullable is enabled everywhere**; never write `#nullable disable`. `!` (null-forgiving) needs a one-line comment saying why it holds.
- **No `ImplicitUsings`, no global usings.** Write explicit `using`s with `System.*` sorted first and all of them outside the namespace.
- **Central Package Management.** Package versions live only in `Directory.Packages.props`
  (`ManagePackageVersionsCentrally=true`). A `.csproj` never carries a `Version=` attribute.
  Adding a package needs a stated reason in the PR and an AOT-compat check (see reference).
- **Root namespace `Nx`.** The namespace matches the folder path (`IDE0130`). Use file-scoped namespaces. Put one public type per file.
- **LF line endings, UTF-8, no BOM, final newline.** Only `.ps1` / `.cmd` / `.bat` use CRLF. After any scripted edit, check `git diff --stat` for whole-file rewrites.
- **License header** (2 lines, Apache-2.0) at the top of every `.cs` file: `// Copyright (c) 2026 PPN Systems. All rights reserved.` and `// Licensed under the Apache License, Version 2.0.` (enforced by `Nx.Architecture.Tests`).

## Style (compiler-enforced, matching Nalix)

| Rule | Decision | Why |
|:--|:--|:--|
| `var` | Never. Declare explicit types. Target-typed `new()` is fine when the left side is explicit | Readable diffs; same as Nalix |
| `this.` | Required on instance properties, methods, and events; forbidden on fields | Same as Nalix (`:error`) |
| Fields | `_camelCase`; `s_camelCase` static; `t_camelCase` `[ThreadStatic]`; `const` is PascalCase | Same as Nalix |
| Braces | Allman, always braced | Same as Nalix |
| Types | `sealed` by default; `readonly struct` / `readonly record struct` for values | JIT/AOT devirtualization; intent |
| Guards | `ArgumentNullException.ThrowIfNull`, `ArgumentOutOfRangeException.ThrowIf*` at public entry | CA1062 |
| Null tests | `is null` / `is not null` | Overload-proof |
| Strings | `StringComparison.Ordinal*` for identifiers; `CultureInfo.InvariantCulture` for parse/format; `string.Empty` | CA1305/CA1307/CA1310 |
| Docs | English XML docs on every public member | CS1591 |
| File size | Keep one cohesive type per file; split by responsibility into collaborators, not by line count. Never add a line-count limit or pin | Design is enforced structurally (dependency direction, forbidden references, no new partials) |
| Folders | No `Common`, `Helpers`, `Utils`, `Misc` folders | They collect cross-layer junk |

**Strongly typed ids:** `OrganizationId`, `MemberId`, `DeviceSessionId`, `InviteId`, `ChannelId`, `MessageId`, `ContactId` are `readonly record struct` wrappers (use full `Organization*` names, never abbreviate to `Organization*`).
A method that touches tenant data takes `OrganizationId` explicitly, and it is never optional.
Public ids are UUIDv7 (`Guid.CreateVersion7()` / `<TypedId>.NewVersion7()`), generated directly in application code (`chat-domain` owns the schema).

## Native AOT / trimming

- Never use `Activator.CreateInstance(Type)`, `Type.GetType(string)`, `Assembly.GetTypes()` scanning, `Expression.Compile`, `dynamic`,
  `MakeGenericType` on runtime types, or reflection-based `JsonSerializer` overloads without a `JsonTypeInfo`.
- Generic registration APIs that need members carry `[DynamicallyAccessedMembers(...)]`, which Nalix's `MapHandlers` / `MapWebSocket<T>` already do.
  Do not wrap them in a non-annotated generic.
- **Sidecar** = ASP.NET Core `WebApplication.CreateSlimBuilder` + minimal APIs (the Request Delegate Generator is on under AOT).
  One `[JsonSerializable]` context per surface, registered with `ConfigureHttpJsonOptions(o => o.SerializerOptions.TypeInfoResolverChain.Insert(0, SidecarJsonContext.Default))`.
  Never use MVC controllers or Newtonsoft.
- **Data access:** use Npgsql with hand-written SQL and hand-written `NpgsqlDataReader` mappers (no mapper library, no ORM, no reflection mapping).
  Map rows to named `sealed record` types and keep SQL in `const string` fields. EF Core is banned (`do-not-do`).
- **Config** binds through the configuration binding source generator (`EnableConfigurationBindingGenerator=true`) or Nalix `ConfigurationLoader`.
  Never use reflection-based `Bind` on the server.
- **Avalonia client:** use compiled bindings (`x:CompileBindings="True"`, `x:DataType` on every view) and never reflection bindings.
  Mobile (iOS/Android) trimming must stay warning-free. `avalonia-client` owns the per-head AOT/trim mode and the MVVM stack (CommunityToolkit.Mvvm).
- **Verify with a publish, not a build.** `dotnet build` does not surface every AOT warning.
  `dotnet publish -c Release -r <rid>` of the server and the sidecar must come out warning-free (`review-gates` Gate 2).

## Async

- `async` all the way down. Never call `.Result`, `.Wait()`, or `GetAwaiter().GetResult()`, except in `Main`, and never in Avalonia UI code.
- Every async method takes a `CancellationToken` as its last parameter and passes it to every callee, including Npgsql and Nalix `SendAsync`/`ReplyAsync`.
- Let `OperationCanceledException` from the caller's token propagate. Never wrap or log it as an error.
- Library code uses `ConfigureAwait(false)`. ViewModels do not; they need the UI context.
- Return `ValueTask` only on hot or usually-synchronous paths (Nalix handlers, caches) and await it exactly once. Use `Task` elsewhere.
- Never write `async void`, except Avalonia event handlers, which must catch everything.
  Fire-and-forget work goes through a tracked background queue that logs failures and never through a discarded `Task`.
- Time comes from an injected `TimeProvider`, and the production one is Nalix `Clock.TimeProvider` (verify in Nalix source).
  Never call `DateTime.Now`/`UtcNow` directly. Store and transmit UTC only.

## Logging

- Log through `Microsoft.Extensions.Logging` (Nalix `UseLogger(ILogger)` takes the same abstraction), using `[LoggerMessage]` source-generated extension methods centralized in `<Project>/Internal/Logging.cs` (`internal static partial class Logging`, matching `Nalix.Hosting/Internal/Logging.cs`) with globally unique `EventId`s (enforced by `Nx.Architecture.Tests`). The `[LoggerMessage]` attribute is allowed **only** in `<Project>/Internal/Logging.cs` (`LayerDependencyTests.AllLoggerMessageDeclarations_LiveStrictlyInCentralizedInternalLoggingFiles`); satellites additionally may not call `ILogger.Log*` directly (`Satellites_UseOnlySourceGeneratedLogging_NoDirectLogCallsOrCa1873Pragma`). The established alternative for feature-scoped logs in `Nx.Application` / `Nx.Host` is a feature `*Logging.cs` file (`internal static class`) holding `static readonly Action<ILogger, ..., Exception?>` fields built with `LoggerMessage.Define<...>` (`LogLevel`, `new EventId(<unique id>, nameof(Method))`, message template) behind `ILogger` extension methods (example: `server/Nx.Application/Omnichannel/Inbox/InboxLogging.cs`); no test enforces unique ids for these, so pick an unused `EventId` (grep `new EventId(` in the project first). Never pass interpolated strings to `Log*`.
- Structured fields only: `OrganizationId`, `UserId`, `ConnectionId`, `Opcode`, `ElapsedMs`. **Never log** message text, attachment names,
  contact phone numbers or emails, tokens, IdP claims, presigned URLs, Zalo cookies/session blobs, or Facebook page tokens.
- Level discipline: per-packet logging goes at `Trace`/`Debug` only. `Warning` means a human should look; `Error` means a bug or an outage.

## Hot paths vs cold paths

- **Hot** (packet handlers for send/typing/read, fan-out to organization connections, serialization, presence):
  use pooled packets (`PacketFactory<T>.Acquire()` returns a `PacketScope<T>`), `Span<T>`, static lambdas, and no LINQ, closures, boxing, or per-message `string.Format`.
  Typing and read receipts are ephemeral, so never write them per keystroke and coalesce them.
- **Cold** (startup, admin commands, omnichannel webhook ingestion, migrations): clarity first. LINQ and records are fine.
- Fan-out serializes once per message and not once per recipient (verify the broadcast API in Nalix source).
- Never claim a speed-up without before/after numbers (BenchmarkDotNet or a load harness).

## Anti-patterns

- `JsonSerializer.Serialize(obj)` without a `JsonTypeInfo` / context → IL2026/IL3050 under AOT.
- `dynamic`, `object` or anonymous-type row results → reflection and no compile-time shape. Map to a named `sealed record`.
- String-concatenated SQL → injection risk and no interception. Use parameters only, with SQL in `const string` fields.
- `catch (Exception) { }`. A deliberate catch-all needs `[SuppressMessage("Design","CA1031", Justification=...)]` and a log line.
- Adding `<NoWarn>` or `#pragma warning disable` for IL/AOT/nullable warnings. Fix the code instead.
- `static` mutable state keyed by organization. That breaks the "one organization per node, seam for backplane" design. Use injected per-organization services.

## Detail reference — load when needed

| Topic | File |
|:--|:--|
| Directory.Build.props / Directory.Packages.props / .editorconfig baseline, project layout, package admission checklist | [reference/build-and-packages.md](reference/build-and-packages.md) |
| AOT patterns: sidecar JSON context, Npgsql data-access patterns, config binding, Avalonia compiled bindings, warning triage | [reference/aot-patterns.md](reference/aot-patterns.md) |
