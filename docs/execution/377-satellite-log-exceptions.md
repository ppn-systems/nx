# 377 — Connector logs carry the error type, never the exception

> **Type:** fix
> **Scope:** `satellites`
> **Depends on:** none (runs in parallel with 374 and 376)
> **Declared paths:**
> - `satellites/Nx.Connector.Zalo/**`, `satellites/Nx.Connector.Messenger/**`
> - `tests/satellites/Nx.Connector.Zalo.Tests/**`, `tests/satellites/Nx.Connector.Messenger.Tests/**`
> - `tests/architecture/Nx.Architecture.Tests/SatelliteLogExceptionTests.cs` (new)

## Context

A provider exception can hold a phone number, a user id, a thread id or message text, and a request error can hold a URL with a token. Most satellite log messages therefore take `ex.GetType().Name`. Five still pass the exception object, so its text and stack trace go to the log.

## Findings

- Verified: `Nx.Connector.Zalo/Internal/Logging.cs`: `InboundFailed` (line 32), `CommandCrashed` (44), `SweepFailed` (50), `BackfillFailed` (110). `Nx.Connector.Messenger/Internal/Logging.cs`: `SweepFailed` (25).
- Verified: the other messages in the satellites use an `errorType` or `errorCode` string.
- Verified: `Program.cs` of both connectors writes `ex.Message` to the error stream for a configuration error. These are the project's own validation messages.
- Suspected: a database failure becomes harder to diagnose without the stack trace.

## Tasks

1. Change the five messages to take the error type, as the neighbours do. For a chain of exceptions give the outer and the innermost type. For `PostgresException` add its `SqlState`, and for `HttpRequestException` its status code. Use one small helper per connector or an existing shared one.
2. Confirm that the configuration errors in `Program.cs` cannot contain a secret value or provider text; fix a message that can.
3. Add one tree-wide rule test: no `[LoggerMessage]` method and no direct logger call under `satellites/` takes an `Exception`. Use reflection over the satellite assemblies for the declarations if they are referenced there, otherwise a scan of the whole tree. It must fail when it finds no log declarations at all.
4. Add behaviour tests for the inbound, command and sweep failures: an exception whose message holds a phone number, a user id and message text leaves none of them in the captured log, and the error type is there. The capturing logger must also record the exception argument.

## Constraints

- `omnichannel`, `csharp-aot`, `testing`, `do-not-do`. Event ids and log levels stay.
- No change to retry, dead-letter or state handling.
- Plausible wrong results: logging `ex.Message` as a string; dropping the log; a test logger that ignores the exception argument.
- PR #495 changes `ZaloBackfillCoordinatorTests.cs`; do not edit that file.
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue, not an ad-hoc change.

## Definition of done

- [ ] No log call under `satellites/` receives an exception object or its message.
- [ ] The rule test and the behaviour tests fail when one of the five messages is changed back.
- [ ] Every `Verification` command exits `0` with `0 Warning(s), 0 Error(s)`.

## Verification

```pwsh
dotnet build satellites/Nx.Connector.Zalo/Nx.Connector.Zalo.csproj -c Release
dotnet build satellites/Nx.Connector.Messenger/Nx.Connector.Messenger.csproj -c Release
dotnet test tests/satellites/Nx.Connector.Zalo.Tests/Nx.Connector.Zalo.Tests.csproj -c Release --verbosity minimal
dotnet test tests/satellites/Nx.Connector.Messenger.Tests/Nx.Connector.Messenger.Tests.csproj -c Release --verbosity minimal
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
```

## Out of scope

- Server logs (`Nx.Application`, `Nx.Host`), log sinks and retention.
