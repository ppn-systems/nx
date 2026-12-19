# 204 — Dispose inbound worker when HostWorkers.Start fails, drop constant ActionDispatch.Kind, add TimeProvider seam to FileSessionTokenVault

> **Type:** refactor
> **Scope:** shared: three independent follow-ups (`server/host`, `server/omnichannel` + `satellites/zalo` tests, `app/shell` session vault)
> **Depends on:** none (prompts 201 and 202 are already merged; prompt 203 is open and must not be touched)
> **Declared paths:**
> - `server/Nx.Host/Composition/HostWorkers.cs`
> - `tests/architecture/Nx.Architecture.Tests/HostCompositionStructureTests.cs`
> - `server/Nx.Domain/Omnichannel/OutboundActionDispatch.cs`
> - `server/Nx.Infrastructure/Persistence/Omnichannel/PostgresMessageActionStore.cs`
> - `server/Nx.Infrastructure/Persistence/Omnichannel/OmnichannelSql.cs`
> - `tests/satellites/Nx.Connector.Zalo.Tests/ZaloMessageActionTests.cs`
> - `tests/satellites/Nx.Connector.Zalo.Tests/ZaloOutboundTimeoutTests.cs`
> - `tests/server/Nx.Application.Tests/OmnichannelMessageActionStoreIntegrationTests.cs`
> - `app/Nx.Shell/Platform/FileSessionTokenVault.cs`
> - `tests/app/Nx.UI.Tests/FileSessionTokenVaultTests.cs`

> **Coordinator decisions (apply to this prompt):** Nx is in the dev phase. Merge `origin/master` into the branch, never rebase. The executor has no Docker: Testcontainers-based tests (for example `OmnichannelMessageActionStoreIntegrationTests`) are built but cannot run there; run every test that can run and never skip or delete a test. Never abbreviate "Organization" as "Org". Never prefix C# type names with `Nx`. Branch: `refactor/204-host-worker-disposal-action-dispatch-vault-clock`. Do NOT touch any file of open prompt 203 (`tests/app/Nx.UI.Tests/{AvatarHydrationTests,HeadlessChatSearchFlowTests,PrivacyNoticeGateHeadlessTests,PushRegistrationCoordinatorTests,RoomInChatSearchViewModelTests,VideoAttachmentTests,FileScopeKeyStoreTests}.cs`, `tests/wasm/Nx.Web.Tests/{AdminSessionReconnectTests,AdminSessionTests,ChannelAccountsScreenTests}.cs`, `tests/architecture/Nx.Architecture.Tests/SocketWorkspaceSessionStructureTests.cs`).

## Context

Three small review follow-ups, each independent and in a different area. (1) PR #277 moved worker start-up out of `Program.Main` into `HostWorkers.Start`; the old `using` on the inbound worker no longer covers a throw inside `Start`, so the worker leaks on that path. (2) PR #278 (prompt 202) retired outbound recall, so the `kind` of an action dispatch is always `React`. (3) Prompt 203 removed most real-time waits from client tests; one remaining `Task.Delay(5)` exists only because the vault quarantine file name uses the wall clock. Dev phase: no compatibility shims; wire contracts, the DB column and migrations are not touched.

## Findings

- Verified: `HostWorkers.Start` creates `OmnichannelInboundWorker inboundWorker` at `server/Nx.Host/Composition/HostWorkers.cs:80`, then can still throw before returning `new HostWorkers(...)` at `:156`: `routing ?? throw new InvalidOperationException(...)` at `:97`, the `as IOmnichannelRealtimeNotifier ?? throw` at `:78-79` (before creation, harmless), and any later constructor or `RunAsync` call (`:101-154`). Only `HostWorkers.Dispose` (`:164`, `=> this._inboundWorker.Dispose()`) disposes the worker, and it is never reached when `Start` throws.
- Verified: caller `server/Nx.Host/Composition/PostgresHost.cs:136` does `using HostWorkers workers = HostWorkers.Start(...)`; the `try/finally` starts only at `:138`, so it cannot dispose a worker that `Start` never returned. `Dispose` of the worker is `_gate.Dispose()` (`server/Nx.Host/Omnichannel/OmnichannelInboundWorker.cs:104`), not observable from outside.
- Verified: `HostWorkers` is `internal`; `Nx.Host.csproj:14` has `InternalsVisibleTo Nx.Host.Tests`. `Start` needs `HostOptions`, `PostgresStores`, `StorageServices`, `HostRuntime` (`server/Nx.Host/HostRuntime.cs:17`, `IAsyncDisposable`), so there is no light seam to unit-test it; the existing coverage of this file is structural (`tests/architecture/Nx.Architecture.Tests/HostCompositionStructureTests.cs:66-83` and `tests/server/Nx.Host.Tests/DataSubjectWebSocketIntegrationTests.cs:246-253`, which asserts `HostWorkers.cs` contains `new DataSubjectWorker(` — keep that text).
- Verified: budget pin `("Composition/HostWorkers.cs", 165)` at `HostCompositionStructureTests.cs:27` (file is exactly 165 lines at origin/master); `("Composition/PostgresHost.cs", 156)` at `:23` (file is 156 lines).
- Verified: `ActionDispatch` is `public sealed record ActionDispatch(Guid JobId, OutboundJobKind Kind, Guid MessageId, string ProviderThreadId, string ProviderMessageId, string ProviderCliMessageId, Reaction Reaction)` at `server/Nx.Domain/Omnichannel/OutboundActionDispatch.cs:27-34`. The only producer is `PostgresMessageActionStore.GetActionDispatchAsync` (`server/Nx.Infrastructure/Persistence/Omnichannel/PostgresMessageActionStore.cs:82-89`, reads `(OutboundJobKind)reader.GetInt16(1)`), whose SQL `OmnichannelSql.GetActionDispatch` (`OmnichannelSql.cs:658-668`) selects `j.kind` as the 2nd column and filters `j.kind = {OutboundJobKindReact}` (`:666`), so the value is constant `React`. The in-memory double throws `NotSupportedException` (`tests/server/Nx.Server.TestDoubles/InMemoryOmnichannelStore.cs:753`) and does not construct `ActionDispatch`.
- Verified: the only reader of `ActionDispatch.Kind` is test code: `OmnichannelMessageActionStoreIntegrationTests.cs:174` and `:209` (`Assert.Equal(OutboundJobKind.React, action.Kind)`). Production consumer `ZaloOutboundSender.DeliverActionAsync` (`satellites/Nx.Connector.Zalo/Outbound/ZaloOutboundSender.cs:408-434`) uses only `Reaction`, `ProviderThreadId`, `ProviderMessageId`, `ProviderCliMessageId`, `MessageId`. Constructors in tests: `ZaloMessageActionTests.cs:102` and `:115` (`new ActionDispatch(job.Id, OutboundJobKind.React, job.MessageId, ...)`), `ZaloOutboundTimeoutTests.cs:151` (`new ActionDispatch(job.Id, action.Kind, ...)`; `action` there is an `OutboundJobRecord`, whose own `Kind` stays).
- Verified: `FileSessionTokenVault` is in `app/Nx.Shell/Platform/FileSessionTokenVault.cs`; constructor at `:54` is `FileSessionTokenVault(string? filePath = null, Func<byte[], byte[]>? protect = null, Func<byte[], byte[]>? unprotect = null, Action<TimeSpan>? retryDelay = null, Func<byte[], bool>? isCurrentFormat = null)`; `Quarantine()` builds the name at `:289` with `DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()`. The sole production caller `app/Nx.Shell/Platform/DesktopSessionTokenVault.cs:22-25` uses named arguments only, so a new trailing optional parameter is source compatible.
- Verified: `tests/app/Nx.UI.Tests/FileSessionTokenVaultTests.cs:276` is the only `Task.Delay`/`Thread.Sleep` in that file, inside `CorruptPrimary_KeepsAtMostThreeQuarantinedFiles` (`:269-282`), which creates a new vault per round and asserts 3 files kept and the round-0 file pruned (`:279-281`). `Nx.UI.Tests.csproj:10` already references `Microsoft.Extensions.TimeProvider.Testing` (`Directory.Packages.props:69`); no csproj edit is needed.
- Suspected: none. If `PruneQuarantine` (`FileSessionTokenVault.cs:302+`) orders by the timestamp suffix or by last-write time, confirm by reading it before relying on the fake clock; if it orders by last-write time the test may need `File.SetLastWriteTimeUtc` instead (stay inside the declared paths and explain in the PR).

## Tasks

1. **Host disposal.** In `HostWorkers.Start` (`HostWorkers.cs`) wrap everything after the `inboundWorker` construction (`:95-156`) in `try { ... return new HostWorkers(...); } catch { inboundWorker.Dispose(); throw; }` (bare `catch` + `throw;`, preserve the stack; no filter that swallows). Do not change the worker start order, `PostgresHost.cs`, or any other file. Update the `Start` XML doc `<returns>`/add a `<remarks>` sentence saying the inbound worker is disposed if start-up throws.
2. **Test for task 1.** Because `Start` has no light seam (see Findings), add `HostWorkers_Start_DisposesInboundWorkerWhenStartupThrows` to `HostCompositionStructureTests.cs`: read `Composition/HostWorkers.cs` via the existing `Read(...)` helper and assert the text contains `catch`, `inboundWorker.Dispose();` and `throw;` in that order after `new OmnichannelInboundWorker(`. If during implementation you find a cheap real seam (for example `Start` is exercised by an existing Host test with fakes), prefer a behavioural test in `tests/server/Nx.Host.Tests/` — but that path is not declared, so only if it is an existing declared file; otherwise keep the structural test and say so in the PR.
3. **Budget.** The fix adds roughly 5-6 lines to `HostWorkers.cs`. Measure the new line count (`wc -l`) and change the pin at `HostCompositionStructureTests.cs:27` from `165` to exactly that measured size, and no other pin. This is coordinator-approved (budget created by #277) only because the fix strictly needs the lines; state the old/new number and the reason in the PR description. Do not raise `PostgresHost.cs` or any other budget. Also adjust the comment on `:19` only if it becomes false.
4. **Remove `ActionDispatch.Kind`.** Because the SQL already filters `j.kind = React`, no schema change is needed (do not touch the DB column, any migration, `OutboundJobKind`, or `OutboundJobRecord.Kind`):
   - `OutboundActionDispatch.cs`: delete the `OutboundJobKind Kind,` parameter from `ActionDispatch`; keep the `using Nx.Contracts.Omnichannel;` only if `Reaction` still needs it (it does); update the `<summary>` to say the job is always a react job.
   - `OmnichannelSql.cs:658-668`: change the select list to `j.id, j.message_id, c.provider_thread_id, m.provider_message_id, m.provider_cli_message_id, j.reaction`; keep the `AND j.kind = {OutboundJobKindReact}` filter (it is the guard, not a read).
   - `PostgresMessageActionStore.cs:82-89`: remove the `(OutboundJobKind)reader.GetInt16(1)` argument and shift every following ordinal down by one (`GetGuid(0)`, `GetGuid(1)`, `GetString(2)`, `GetString(3)`, `GetString(4)`, `(Reaction)(byte)reader.GetInt16(5)`); remove an unused `using` if one becomes unused (warnings are errors).
   - `ZaloMessageActionTests.cs:102,115` and `ZaloOutboundTimeoutTests.cs:151`: drop the kind argument (`new ActionDispatch(job.Id, job.MessageId, "thread-9", "msg-1", "cli-1", reaction)`); keep `var`-free explicit style and keep `OutboundJobKind` usings only if still used.
   - `OmnichannelMessageActionStoreIntegrationTests.cs:174,209`: delete the two `Assert.Equal(OutboundJobKind.React, action.Kind)` lines; keep the other assertions on those dispatches (the `React` filter is still proven by the dispatch being found for a react job; do not delete or skip a test).
   - Before editing, re-run `git grep -n "ActionDispatch\b" -- '*.cs'` and `git grep -n "\.Kind" -- satellites/Nx.Connector.Zalo server/Nx.Infrastructure/Persistence/Omnichannel tests/satellites/Nx.Connector.Zalo.Tests` and confirm no other read of `ActionDispatch.Kind` exists; if one does, stop and report as a blocker.
5. **TimeProvider seam.** In `FileSessionTokenVault.cs` add a trailing optional constructor parameter `TimeProvider? timeProvider = null` (XML `<param>`: "Clock for the quarantine file name; defaults to <see cref="TimeProvider.System"/>."), store it in `private readonly TimeProvider _time;` (`_time = timeProvider ?? TimeProvider.System;`, matching the file's existing `_field` + `this.` style), and replace `DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()` at `:289` with `_time.GetUtcNow().ToUnixTimeMilliseconds()`. `TimeProvider` is AOT/trim-safe; no reflection. Leave `Thread.Sleep` retry default and all other behaviour unchanged. Update the class doc comment `.corrupt-<ms>` only if wrong.
6. **Test for task 5.** In `FileSessionTokenVaultTests.CorruptPrimary_KeepsAtMostThreeQuarantinedFiles` create `FakeTimeProvider time = new();` (`using Microsoft.Extensions.Time.Testing;`), pass `timeProvider: time` to each `new FileSessionTokenVault(this.FilePath, timeProvider: time)` and replace `await Task.Delay(5)...` with `time.Advance(TimeSpan.FromMilliseconds(5));`. Keep the existing assertions (3 files kept; the round-0 file removed). Add `CorruptPrimary_NamesQuarantineFileFromInjectedClock`: set `FakeTimeProvider` to `new DateTimeOffset(2026, 12, 19, 0, 0, 0, TimeSpan.Zero)`, corrupt the primary, read, and assert `Assert.Single(Directory.GetFiles(_dir, "sessions.bin.corrupt-*"))` equals `this.FilePath + ".corrupt-" + time.GetUtcNow().ToUnixTimeMilliseconds()` (invariant culture). Remove `System.Threading.Tasks` using only if unused (it is still needed for `Task`).

## Constraints

- Skills: `do-not-do`, `csharp-aot`, `omnichannel`, `testing`, `review-gates`, `avalonia-client`. 2-line PPN Systems Apache-2.0 header already present; explicit types (no `var`), `this.` on instance members where the file already does so, no `Nx`/`Nalix`/`Avalonia` type prefixes, never "Org". No `System.Security.Cryptography` added in `server/`.
- Plausible wrong fix 1: restoring `using` in `PostgresHost.cs` or adding disposal in the caller — the worker is never returned from `Start` on failure, so only `Start` itself can dispose it. Do not swallow the exception and do not raise any budget other than `HostWorkers.cs` to its measured size.
- Plausible wrong fix 2: dropping the `j.kind = {OutboundJobKindReact}` SQL filter, editing `OutboundJobKind`, `OutboundJobRecord`, a migration, or the `kind` column — all forbidden. Only the select column and the record member go.
- Plausible wrong fix 3: making the vault read `DateTimeOffset.UtcNow` through a `Func<DateTimeOffset>` or a static clock, or leaving a smaller `Task.Delay`. Use `TimeProvider` with `FakeTimeProvider.Advance`; tests must not wait on real time.
- Never skip or delete tests. The executor has no Docker: `OmnichannelMessageActionStoreIntegrationTests` must compile (`dotnet build`) but may not be runnable; say so in the PR.
- Merge `origin/master` into the branch if it moves; never rebase.
- Stay strictly inside `Declared paths`; any required edit outside them (including every prompt-203 file listed above) is a blocker issue, not an ad-hoc change.

## Definition of done

- [ ] `HostWorkers.Start` calls `inboundWorker.Dispose()` and rethrows (`throw;`) when anything after the inbound worker's construction throws; `HostCompositionStructureTests.HostWorkers_Start_DisposesInboundWorkerWhenStartupThrows` passes.
- [ ] `HostCompositionStructureTests.cs` pin for `Composition/HostWorkers.cs` equals `wc -l` of the file exactly (was `165`); every other pin unchanged (`git diff` shows exactly one budget line changed); `HostCompositionFiles_StayWithinBudget` and `PostgresHost_KeepsStartupSideEffectOrder` pass; the PR description states the old/new number and the reason.
- [ ] `ActionDispatch` has 6 members (no `Kind`); `OmnichannelSql.GetActionDispatch` selects 6 columns and still contains `j.kind = {OutboundJobKindReact}`; `git grep -n "action.Kind\|ActionDispatch(job.Id, OutboundJobKind" -- '*.cs'` returns nothing relevant; no file under `server/Nx.Infrastructure/Migrations/` is modified (`git diff --stat` proof).
- [ ] `ZaloMessageActionTests` and `ZaloOutboundTimeoutTests` pass unchanged in behaviour (same assertions, only the constructor argument removed).
- [ ] `FileSessionTokenVault` has `TimeProvider? timeProvider = null` as the last constructor parameter and `Quarantine()` uses `_time.GetUtcNow()`; `git grep -n "DateTimeOffset.UtcNow" app/Nx.Shell/Platform/FileSessionTokenVault.cs` returns nothing.
- [ ] `FileSessionTokenVaultTests.cs` contains no `Task.Delay`/`Thread.Sleep` (`git grep -n "Task.Delay\|Thread.Sleep" tests/app/Nx.UI.Tests/FileSessionTokenVaultTests.cs` empty); `CorruptPrimary_KeepsAtMostThreeQuarantinedFiles` (3 files kept, round-0 content removed) and `CorruptPrimary_NamesQuarantineFileFromInjectedClock` pass.
- [ ] No file outside `Declared paths` is modified (`git diff --name-only origin/master...HEAD` matches the list).
- [ ] All `Verification` commands exit `0` with `0 Warning(s), 0 Error(s)`.

## Verification

```pwsh
# Run sequentially — never run dotnet build/test in parallel, and target .csproj directly:
dotnet build server/Nx.Host/Nx.Host.csproj -c Release
dotnet build server/Nx.Infrastructure/Nx.Infrastructure.csproj -c Release
dotnet build satellites/Nx.Connector.Zalo/Nx.Connector.Zalo.csproj -c Release
dotnet build app/Nx.Shell/Nx.Shell.csproj -c Release
dotnet build tests/server/Nx.Application.Tests/Nx.Application.Tests.csproj -c Release
dotnet test tests/satellites/Nx.Connector.Zalo.Tests/Nx.Connector.Zalo.Tests.csproj -c Release --verbosity minimal
dotnet test tests/app/Nx.UI.Tests/Nx.UI.Tests.csproj -c Release --filter "FullyQualifiedName~FileSessionTokenVaultTests" --verbosity minimal
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
dotnet test tests/server/Nx.Host.Tests/Nx.Host.Tests.csproj -c Release --filter "FullyQualifiedName~DataSubjectWebSocketIntegrationTests.Composition" --verbosity minimal   # structural test only; the rest of this project needs Docker
```

(If the last filter name does not match, run `dotnet build tests/server/Nx.Host.Tests/Nx.Host.Tests.csproj -c Release` instead and state that Docker-dependent tests were not run.)

## Out of scope

- Any change to `PostgresHost.cs`, `Program.cs`, `Startup.cs`, worker start order, or cancellation semantics of the workers.
- Removing `OutboundJobKind`, `OutboundJobRecord.Kind`, the `kind` DB column, migrations, wire contracts or the wire manifest.
- Other `Task.Delay`/real-clock use anywhere else (prompt 203 owns the remaining client/wasm tests); `Thread.Sleep` default of the vault retry delay.
- New TimeProvider seams in any other class.
