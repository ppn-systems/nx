# 36 — Nx.FCM: replace template-string log calls with source-generated `[LoggerMessage]`

> **Type:** refactor
> **Scope:** `satellites/fcm` logging (shared: architecture rule `tests/architecture`)
> **Depends on:** none (safe in parallel with any prompt that does not touch `satellites/Nx.FCM`; prompts 18 and 19 touch `satellites/Nx.Connector.Zalo`, which this prompt does not edit)
> **Declared paths:**
> - `satellites/Nx.FCM/**`
> - `tests/architecture/Nx.Architecture.Tests/**`
> - `docs/execution/36-fcm-satellite-source-generated-logging.md`
>
> Other satellites are **not** declared: the audit below found no violations in them. If the new rule fails on any file outside `satellites/Nx.FCM/**` when the executor runs it, stop and open a `blocked` issue listing the files (do not edit `satellites/Nx.Connector.Zalo/**` here, prompts 18/19 own it).

## Context

`AGENTS.md` and `.agents/skills/csharp-aot/SKILL.md:86` require logging through `[LoggerMessage]` source-generated extension methods in `<Project>/Internal/Logging.cs`, never template strings passed to `Log*`. `satellites/Nx.FCM` (the push satellite from prompt 10) instead calls `ILogger.LogInformation/LogWarning/LogError/LogCritical` with template strings and silences analyzer CA1873 with `#pragma warning disable`. This prompt moves all of them to a new `Internal/Logging.cs`, removes the pragmas, and adds an architecture rule so no satellite can regress. Behaviour (levels, message text, what is logged) must not change.

## Findings

All facts from `origin/master`.

- Verified: exactly **13** template-string log calls exist in `satellites/Nx.FCM`, and no other file in `satellites/` or `server/` has a direct `.Log<Level>(` call (`git grep -n -E "\.Log(Information|Warning|Error|Debug|Critical|Trace)\(" origin/master -- satellites server` returns only the 13 below).
  - `satellites/Nx.FCM/Delivery/PushDispatcher.cs:143` Information, `push job {JobId} provider {Provider} device {DeviceId} token {Fingerprint} -> {Outcome} http {Status} ({Code})`
  - `satellites/Nx.FCM/Delivery/PushDispatcher.cs:157` Warning, `push job {JobId} provider {Provider} device {DeviceId} transport failure {ExceptionType}`
  - `satellites/Nx.FCM/Delivery/PushWorker.cs:130` Error, `push job {JobId} dispatch failed: {ExceptionType}`
  - `satellites/Nx.FCM/Delivery/PushWorker.cs:151` Error, `push organization {OrganizationId} processing failed: {ExceptionType}`
  - `satellites/Nx.FCM/Delivery/PushWorker.cs:188` Error, `push sweep failed: {ExceptionType}`
  - `satellites/Nx.FCM/Program.cs:46` Critical, `Configuration error: {Message}`
  - `satellites/Nx.FCM/Program.cs:65` Information, `push providers: fcm={Fcm} apns={Apns} wns={Wns}`
  - `satellites/Nx.FCM/Program.cs:68` Warning, `all push providers are disabled; due jobs will be marked no_device (provider_disabled)`
  - `satellites/Nx.FCM/Program.cs:75` Warning (inside the `errorObserver` lambda), `listener error: {ExceptionType}`
  - `satellites/Nx.FCM/Program.cs:81` Information, `Nx.FCM started`
  - `satellites/Nx.FCM/Program.cs:96` Information, `Nx.FCM stopped`
  - `satellites/Nx.FCM/Program.cs:115` Error, `FCM configuration invalid ({ExceptionType}); FCM disabled`
  - `satellites/Nx.FCM/Program.cs:131` Error, `APNs configuration invalid ({ExceptionType}); APNs disabled`
- Verified: the `#pragma warning disable CA1873` lines are `satellites/Nx.FCM/Program.cs:4` and `satellites/Nx.FCM/Delivery/PushDispatcher.cs:4`. `PushWorker.cs` has no pragma. No `CA1873` appears in `.editorconfig` or `Directory.Build.props`.
- Verified: `satellites/Nx.FCM` has no `Internal/Logging.cs` and no `[LoggerMessage]` anywhere. `Nx.FCM.csproj` already references `Microsoft.Extensions.Logging.Console`, so the generator (part of `Microsoft.Extensions.Logging.Abstractions`) is available.
- Verified, what is logged today for tokens: only `ProviderHttp.Fingerprint(device.Token)` (`satellites/Nx.FCM/Providers/ProviderHttp.cs:35-37`, first 8 hex chars of SHA-256 of the token; doc comment "the only token form allowed in logs"), used at `PushDispatcher.cs:149` via `PushDispatcher.Fingerprint` (`:134`). The full token, message text, names and phones are not logged. Exceptions are logged by type name only; the comment at `PushDispatcher.cs:155` forbids `ex.Message` because it may echo URLs containing tokens. Keep exactly this.
- Verified: the only `ex.Message` logged is `Program.cs:46`, and the only `InvalidOperationException` thrown by `PushOptions.Read` is the fixed text `NX_POSTGRES_CONNECTION_STRING is required.` (`satellites/Nx.FCM/Configuration/PushOptions.cs:60`), so it contains no secret. Keep logging it as a string parameter.
- Verified, pattern used elsewhere (state it, follow it):
  - File `<Project>/Internal/Logging.cs`, namespace `<Project>.Internal`, `internal static partial class Logging` (`server/Nx.Host/Internal/Logging.cs:10`, `satellites/Nx.Sidecar/Internal/Logging.cs:9`, `satellites/Nx.Connector.Zalo/Internal/Logging.cs:11`).
  - Each method is `public static partial void Name(this ILogger logger, ...)` with `[LoggerMessage(EventId = N, Level = LogLevel.X, Message = "...")]`. An `Exception exception` parameter, when present, is the first parameter after `logger` (`satellites/Nx.Connector.Zalo/Internal/Logging.cs:26-33`).
  - Event-id convention: the architecture test requires an explicit `EventId` on every attribute and global uniqueness (`tests/architecture/Nx.Architecture.Tests/LayerDependencyTests.cs:598-613`). Used ranges on master: Host `1-3`, Handlers `1001-1004`, Application `2001, 2101-2102`, Sidecar `5100-5103`, Zalo `5200-5214`. A satellite gets its own hundred block starting `51xx`/`52xx`; **FCM takes `5300-5312`** (verify 53xx is still free with `git grep -n "EventId = 53" origin/master` before writing).
- Verified: `LayerDependencyTests.AllLoggerMessageDeclarations_LiveStrictlyInCentralizedInternalLoggingFiles` (`tests/architecture/Nx.Architecture.Tests/LayerDependencyTests.cs:555-623`) already scans `satellites` and requires `[LoggerMessage]` to live in `/Internal/Logging.cs` inside `internal static partial class Logging`, with explicit unique `EventId`s. It does **not** forbid direct `Log*` template calls or the CA1873 pragma anywhere, which is why FCM passed. No other test enforces this (`git grep -n "LogInformation" origin/master -- tests/architecture` is empty).
- Verified: `tests/satellites/Nx.FCM.Tests/DispatcherTests.cs:37` constructs `PushDispatcher` with `NullLogger.Instance`; `PushDispatcher` and `PushWorker` take an `ILogger` in their constructors. Keep those constructor signatures unchanged (tests call them).
- Suspected: none beyond the count being stable on `origin/master`; re-run the grep at the start and use the real list if it differs.

## Tasks

1. **Create `satellites/Nx.FCM/Internal/Logging.cs`** (2-line PPN Systems Apache-2.0 header, namespace `Nx.FCM.Internal`, `internal static partial class Logging`, XML summary stating "parameters are ids, counters, enum names, exception type names and a token fingerprint only — never message text, names, phones, full device tokens, or `Exception.Message`"). One method per call, same level and same message text, `EventId` in order:

   | EventId | Method | Level | Parameters after `ILogger logger` |
   |:--|:--|:--|:--|
   | 5300 | `PushDeliveryAttempted` | Information | `Guid jobId, PushProvider provider, Guid deviceId, string fingerprint, PushOutcome outcome, int status, string? code` |
   | 5301 | `PushTransportFailure` | Warning | `Guid jobId, PushProvider provider, Guid deviceId, string exceptionType` |
   | 5302 | `PushJobDispatchFailed` | Error | `Guid jobId, string exceptionType` |
   | 5303 | `PushOrganizationFailed` | Error | `Guid organizationId, string exceptionType` |
   | 5304 | `PushSweepFailed` | Error | `string exceptionType` |
   | 5305 | `ConfigurationError` | Critical | `string message` |
   | 5306 | `PushProvidersEnabled` | Information | `bool fcm, bool apns, bool wns` |
   | 5307 | `AllProvidersDisabled` | Warning | none |
   | 5308 | `ListenerError` | Warning | `string exceptionType` |
   | 5309 | `Started` | Information | none |
   | 5310 | `Stopped` | Information | none |
   | 5311 | `FcmConfigurationInvalid` | Error | `string exceptionType` |
   | 5312 | `ApnsConfigurationInvalid` | Error | `string exceptionType` |

   Use the exact `Message` templates from the Findings list. **Parameter types and placeholder names must match what the call sites pass today:** open each call site, take the real types of `entry.Id`, `device.Id`, `org.Value`, `result.StatusCode`, `result.Code` (nullable or not), `result.Outcome`, `device.Provider`, and use those types, keeping placeholder names (`{JobId}`, `{Provider}`, `{DeviceId}`, `{Fingerprint}`, `{Outcome}`, `{Status}`, `{Code}`, `{OrganizationId}`, `{ExceptionType}`, `{Message}`, `{Fcm}`, `{Apns}`, `{Wns}`) so log output is identical. Do not add `Exception exception` parameters: exceptions are deliberately logged by type name only.
2. **Convert all 13 call sites** to the new extension methods (add `using Nx.FCM.Internal;`). Pass `ex.GetType().Name` exactly where it is passed today. `PushDispatcher.cs:143` keeps calling `Fingerprint(device)` (never `device.Token`). Inside the `errorObserver` lambda at `Program.cs:75` call `logger.ListenerError(ex.GetType().Name)`.
3. **Remove both `#pragma warning disable CA1873 ...` lines** (`Program.cs:4`, `PushDispatcher.cs:4`) and the blank line that followed. Do not add any other pragma or `NoWarn`. If CA1873 or another analyzer still fires after conversion, fix the cause; do not suppress.
4. **Extend the architecture rule.** In `tests/architecture/Nx.Architecture.Tests/LayerDependencyTests.cs` add a `[Fact]` `Satellites_UseOnlySourceGeneratedLogging_NoDirectLogCallsOrCa1873Pragma` beside `AllLoggerMessageDeclarations_...`:
   - Enumerate `*.cs` under `RepositoryLayout.Root/satellites` (skip `/bin/` and `/obj/`, same style as the existing tests).
   - Add a `[GeneratedRegex(@"\.Log(Trace|Debug|Information|Warning|Error|Critical)\s*\(", RegexOptions.CultureInvariant)]` partial method and flag every match, plus any file containing `CA1873`.
   - Assert the violation list is empty with a message listing `file` paths (relative, `/` separators), like the existing tests.
   - Do not modify the existing test. Do not widen to `server/` in this prompt (it currently has no violations, but widening is a separate decision).
5. **Check other satellites.** Run the new test; on `origin/master` it must report nothing for `Nx.Connector.Zalo`, `Nx.Connector.Messenger` (if present) and `Nx.Sidecar`. If it reports a file outside `satellites/Nx.FCM/**`, stop and open a `blocked` issue listing the files and lines (see Declared paths).
6. **Existing tests.** No new FCM test is required (the constructors are unchanged and `NullLogger` swallows output). Do not edit `tests/satellites/Nx.FCM.Tests/**` unless it fails to compile because of a signature you changed, which should not happen.

## Constraints

- Source-generated logging only; no reflection, no `string.Format`/interpolation passed to a logger (`csharp-aot`, `do-not-do`).
- Privacy: log content must stay free of message text, names, phones and full device tokens. The token may appear only as `ProviderHttp.Fingerprint(...)` (8 hex chars), as today. Never log `Exception.Message` or `ToString()` (it can echo provider URLs and tokens); the single `ConfigurationError(message)` is the fixed `NX_POSTGRES_CONNECTION_STRING is required.` text only (`identity-and-deployment`, `do-not-do`).
- Wrong fix: keeping the template calls and replacing the pragma with `NoWarn`/`.editorconfig` severity changes, or wrapping them in `if (logger.IsEnabled(...))` to satisfy CA1873. Also wrong: declaring `[LoggerMessage]` in `PushWorker`/`Program`/`PushDispatcher` (the existing architecture test requires `Internal/Logging.cs`), and "improving" messages, levels or parameters while converting.
- Behaviour otherwise unchanged: same levels, same templates, same placeholder names, same exit code (`return 2`) and control flow in `Program.Main`.
- Native AOT and trimming-safe, warnings are errors, explicit types (no `var`), `this.` on instance members, 2-line PPN Systems Apache-2.0 header on the new file; no `Nx`-prefixed type names (`csharp-aot`).
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue, not an ad-hoc change.

## Definition of done

- [ ] `git grep -n -E "\.Log(Trace|Debug|Information|Warning|Error|Critical)\(" -- satellites` returns nothing, and `git grep -n "CA1873" -- satellites` returns nothing.
- [ ] `satellites/Nx.FCM/Internal/Logging.cs` declares exactly 13 `[LoggerMessage]` methods with `EventId` 5300 to 5312, each with the level and `Message` text listed in Findings.
- [ ] `LayerDependencyTests.AllLoggerMessageDeclarations_LiveStrictlyInCentralizedInternalLoggingFiles` still passes (no duplicate `EventId`, all in `Internal/Logging.cs`).
- [ ] New test `LayerDependencyTests.Satellites_UseOnlySourceGeneratedLogging_NoDirectLogCallsOrCa1873Pragma` passes on the final tree, and when a temporary `logger.LogInformation("x");` is added to any satellite file it fails naming that file (the executor checks this once locally and reverts it; do not commit it).
- [ ] `PushDispatcher.cs` still logs the token only through `Fingerprint(device)`; `git grep -n "Token" satellites/Nx.FCM/Internal/Logging.cs` shows no token parameter other than `fingerprint`.
- [ ] `tests/satellites/Nx.FCM.Tests` passes unchanged.
- [ ] All `Verification` commands exit `0` with `0 Warning(s), 0 Error(s)`.

## Verification

```bash
dotnet build satellites/Nx.FCM/Nx.FCM.csproj -c Release
dotnet test tests/satellites/Nx.FCM.Tests/Nx.FCM.Tests.csproj -c Release --verbosity minimal
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
git grep -n -E "\.Log(Trace|Debug|Information|Warning|Error|Critical)\(|CA1873" -- satellites
```

Run sequentially, never in parallel. The last command must print nothing.

## Out of scope

- Any change to `satellites/Nx.Connector.Zalo/**`, `satellites/Nx.Sidecar/**`, `server/**` or other satellites (see Declared paths for the blocker path).
- Changing what FCM logs, adding new log lines, changing log levels, or adding structured exception logging.
- Extending the new rule to `server/`, `ui/`, `app/` or `client/`.
- Any change to push delivery behaviour, retry policy, payload building or the wire protocol.
