# 378 — One failed avatar check never stops the avatar worker

> **Type:** fix
> **Scope:** `satellites`
> **Depends on:** none (377 changes other files of the same connector)
> **Declared paths:**
> - `satellites/Nx.Connector.Zalo/Media/ZaloAvatarRefresher.cs`
> - `tests/satellites/Nx.Connector.Zalo.Tests/**`

## Context

The avatar worker is one loop for all Zalo accounts of the process. An unexpected error ends the loop, and avatars are then not refreshed until the process restarts. Nothing is logged at that moment.

## Findings

- Verified: `ZaloAvatarRefresher.ProcessAsync` catches `ZaloApiException`, `IOException`, `HttpRequestException`, `TimeoutException` and `DbException` only. Its suppression text says that an avatar failure must never stop the worker.
- Verified: `RunAsync` catches only its own cancellation, so any other type (for example `JsonException`, `InvalidOperationException`, or an `OperationCanceledException` from an inner timeout) leaves the loop.
- Verified: `Program.cs` awaits the task only after the supervisor stops, so the error appears unhandled at shutdown, with its text on the error stream.

## Tasks

1. `ProcessAsync`: any exception except the cancellation of `ct` gives the outcome `failed`, and the loop continues with the next job. Log the error type through the existing message, never the exception or its text.
2. Tests through `RunAsync`: the first job throws an unexpected type, the second is still processed; the same with an `OperationCanceledException` while `ct` is not cancelled; cancelling `ct` still ends the loop without an error; the log holds the type and not the text.

## Constraints

- `omnichannel`, `csharp-aot`, `testing`, `do-not-do`.
- The recheck window, the retry for a missing contact and the queue limits stay.
- Plausible wrong results: treating shutdown as a failed check; swallowing the error without a log line; an immediate retry that repeats provider calls.
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue, not an ad-hoc change.

## Definition of done

- [ ] No exception from one job ends the worker, except shutdown.
- [ ] The new tests fail on the old code.
- [ ] Every `Verification` command exits `0` with `0 Warning(s), 0 Error(s)`.

## Verification

```pwsh
dotnet build satellites/Nx.Connector.Zalo/Nx.Connector.Zalo.csproj -c Release
dotnet test tests/satellites/Nx.Connector.Zalo.Tests/Nx.Connector.Zalo.Tests.csproj -c Release --verbosity minimal
```

## Out of scope

- Other workers of the connector, avatar storage and the media rehoster.
