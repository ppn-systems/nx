# 244 — Fold the portal's latest-wins list-load boilerplate into one `LoadSequence.RunAsync` helper and gate `SessionsScreen`

> **Coordinator decisions (binding):**
> - Nx is in the dev phase; this prompt changes no wire contract, no schema, no localization resource. `WireProtocol.Version` stays 1.
> - Never rebase: merge `origin/master` into the branch. Branch name: `refactor/244-portal-load-sequence-run-helper`.
> - Never add a per-file line-count pin or cap (owner decision, prompt 215); lock the design with structural tests only.
> - Never skip or weaken a test. Never write the abbreviation "Org" (write "Organization"). No `Nx` prefix on new C# type names. No new partial files on `WorkspaceViewModel` or `SocketWorkspaceSession`.
> - The executor has no Docker; none of the projects below need it.

> **Type:** refactor
> **Scope:** `wasm/Nx.Web.ViewModels` screens, `tests/wasm`, `tests/architecture`
> **Depends on:** none
> **Declared paths:**
> - `wasm/Nx.Web.ViewModels/Screens/LoadSequence.cs`
> - `wasm/Nx.Web.ViewModels/Screens/DataRequestsScreen.cs`
> - `wasm/Nx.Web.ViewModels/Screens/MembersScreen.cs`
> - `wasm/Nx.Web.ViewModels/Screens/OrganizationSettingsScreen.cs`
> - `wasm/Nx.Web.ViewModels/Screens/OrganizationUnitMembersScreen.cs`
> - `wasm/Nx.Web.ViewModels/Screens/OrganizationUnitsScreen.cs`
> - `wasm/Nx.Web.ViewModels/Screens/RolesScreen.cs`
> - `wasm/Nx.Web.ViewModels/Screens/SessionsScreen.cs`
> - `tests/wasm/Nx.Web.Tests/LoadSequenceTests.cs`
> - `tests/wasm/Nx.Web.Tests/SessionsScreenTests.cs`
> - `tests/architecture/Nx.Architecture.Tests/PortalLoadStructureTests.cs`
>
> Not declared: every `wasm/Nx.Web/**` file (the pages call `LoadAsync` unchanged), `wasm/Nx.Web.ViewModels/Nx.Web.ViewModels.cs` (owned by an open PR), `AuditLogScreen.cs`, `ChannelAccountsScreen.cs`, `RoutingScreen.cs`. Any other edit is a blocker issue.

## Context

Prompt 94 introduced `LoadSequence` so overlapping list loads in the portal apply only the newest response. Six screens now repeat the same 25-line skeleton by hand: take a ticket, set `IsLoading`, clear the error key, run the request, drop a superseded response, map a transport failure to `ScreenErrors.Network` only if still current, and clear `IsLoading` only if still current. Seven copies of that skeleton exist (`DataRequestsScreen` has two). `SessionsScreen.LoadAsync` is the one list screen that never adopted it, so a slow first load that finishes after a Retry overwrites newer rows and clears `IsLoading` while the newer load is still running. This prompt moves the skeleton into one helper on `LoadSequence`, converts all seven copies, gates `SessionsScreen`, and locks both with tests.

## Findings

- Verified: `LoadSequence` is `internal sealed`, exposes only `Latest`, `Begin()` and `IsCurrent(long)` — `wasm/Nx.Web.ViewModels/Screens/LoadSequence.cs:10-22`. `InternalsVisibleTo Include="Nx.Web.Tests"` is set — `wasm/Nx.Web.ViewModels/Nx.Web.ViewModels.csproj:4`.
- Verified: the skeleton is repeated in `DataRequestsScreen.LoadAsync` (`:78-125`, error key `ErrorKey`) and `DataRequestsScreen.LoadMoreAsync` (`:127-172`, `ErrorKey`; it first returns early when the client is null, the list is empty or `IsLoading` is true, before taking its ticket), `MembersScreen.LoadAsync` (`:130-215`, `ListErrorKey`), `OrganizationSettingsScreen.LoadAsync` (`:58-100`, `LoadErrorKey`), `OrganizationUnitMembersScreen.LoadAsync` (`:93-147`, `ListErrorKey`), `OrganizationUnitsScreen.LoadAsync` (`:81-127`, `ListErrorKey`), `RolesScreen.LoadAsync` (`:77-120`, `ListErrorKey`). In each the `catch (Exception ex) when (ScreenErrors.IsTransport(ex))` sets the key to `ScreenErrors.Network` only under `if (_loads.IsCurrent(ticket))`, and `finally` clears `IsLoading` only under the same check.
- Verified: `_loads` is also read outside the skeleton in `DataRequestsScreen.LoadNamesAsync` (`:210-218`, `_loads.IsCurrent(ticket)` before applying names); that use stays.
- Verified: `SessionsScreen.LoadAsync` has no `LoadSequence`: it sets `IsLoading = true`, assigns `Rows` and clears `IsLoading` unconditionally — `wasm/Nx.Web.ViewModels/Screens/SessionsScreen.cs:49-76`. `Sessions.razor` calls it from `OnInitializedAsync` and from the Retry button (`wasm/Nx.Web/Pages/Sessions.razor:64-80`), so two loads can overlap.
- Verified: `LoadSequenceTests` only covers `Begin` and `IsCurrent` — `tests/wasm/Nx.Web.Tests/LoadSequenceTests.cs:10-31`. `SessionsScreenTests` has no overlapping-load test (`tests/wasm/Nx.Web.Tests/SessionsScreenTests.cs:17-60`).
- Verified: `AuditLogScreen`, `RoutingScreen` and `ChannelAccountsScreen` use their own busy-flag / explicit-load designs (`AuditLogScreen.cs:165-170` rejects a second fetch while `IsLoading`; `ChannelAccountsScreen.cs:197-201` shares one request). They are not part of this skeleton and stay untouched.
- Suspected: none. If a converted screen's existing test changes behaviour, that is a bug in the conversion, not in the test.

## Tasks

1. In `LoadSequence.cs` add the helper below (keep `Latest`, `Begin`, `IsCurrent` unchanged; add `using System;`, `using System.Threading.Tasks;` as needed; explicit types, `this.` on instance members, 2-line header kept):
   ```csharp
   /// <summary>
   /// Runs one list load under the latest-wins gate: takes a ticket, sets the loading flag and clears the error, awaits
   /// <paramref name="body"/> (which returns early once <see cref="IsCurrent"/> is false for its ticket), maps a transport
   /// failure to <see cref="ScreenErrors.Network"/> and clears the loading flag, both only while the ticket is still the newest.
   /// </summary>
   public async Task RunAsync(Action<bool> setLoading, Action<string?> setError, Func<long, Task> body)
   ```
   Behaviour, exactly the existing skeleton: `long ticket = this.Begin(); setLoading(true); setError(null); try { await body(ticket).ConfigureAwait(false); } catch (Exception ex) when (ScreenErrors.IsTransport(ex)) { if (this.IsCurrent(ticket)) { setError(ScreenErrors.Network); } } finally { if (this.IsCurrent(ticket)) { setLoading(false); } }`. Use `ArgumentNullException.ThrowIfNull` on the three delegates.
2. Convert the seven copies to `await _loads.RunAsync(v => this.IsLoading = v, k => this.<ErrorKeyProperty> = k, async ticket => { ... });`. Keep the client-null early return and every pre-ticket guard (`LoadMoreAsync`'s `_items.Count == 0 || this.IsLoading`) before the call, and keep the body statements as they are (a `return` inside the lambda replaces the old `return` inside `try`; stale checks stay `if (!_loads.IsCurrent(ticket)) { return; }`). Delete each screen's hand-written `catch`/`finally`. Pass `ct` into the body from the outer method as before. Error key property per screen is in the Findings list.
3. In `SessionsScreen.cs` add `private readonly LoadSequence _loads = new();` and convert `LoadAsync` the same way (`ErrorKey` is the error property); apply `this.Rows = sessions` and set `ErrorKey` from a non-Ok status only after the `IsCurrent(ticket)` check. `RevokeAsync` and its `IsBusy` handling are unchanged.
4. In `tests/wasm/Nx.Web.Tests/LoadSequenceTests.cs` add (use `TaskCompletionSource` / `await tcs.Task` signals, no `Task.Delay`, no polling):
   - `RunAsync_SetsLoadingAndClearsErrorBeforeBodyRuns`: capture `loading` and `error` in locals; the body asserts `loading == true` and `error == null` (start with `error = "x"`), then after `RunAsync` completes `loading == false`.
   - `RunAsync_TransportFailure_SetsNetworkOnlyForNewestTicket`: body throws `new InvalidOperationException()` -> `error == ScreenErrors.Network` and `loading == false`.
   - `RunAsync_SupersededTransportFailure_IsDropped`: start run A whose body awaits a TCS then throws; start run B (completes normally); release A; assert `error` stays `null` and `loading` is `false` only after B finished (not after A).
   - `RunAsync_Cancellation_Propagates`: body throws `OperationCanceledException` -> `RunAsync` rethrows it and `error` stays `null` (`IsTransport` excludes it, `ScreenErrors.cs:52-54`).
5. In `tests/wasm/Nx.Web.Tests/SessionsScreenTests.cs` add `Load_Overlapping_NewestResponseWins`: an `IIdentitySocketClient` substitute whose first `ListMemberDeviceSessionsAsync` call returns a pending `TaskCompletionSource<(OpStatus, IReadOnlyList<DeviceSessionSnapshot>)>` and whose second call returns `Task.FromResult` of `[laptop]`; start load 1, start load 2 and await it; assert `Rows` is `[laptop]` and `IsLoading` is `false`... then complete load 1 with `[phone]` and await it; assert `Rows` is still `[laptop]` (stale response dropped) and `IsLoading` is still `false`. Add a second test `Load_SupersededLoad_DoesNotClearLoadingOfNewest`: with load 2 still pending, completing load 1 leaves `IsLoading == true`.
6. Create `tests/architecture/Nx.Architecture.Tests/PortalLoadStructureTests.cs` (`public sealed class PortalLoadStructureTests`, namespace `Nx.Architecture.Tests`, header, uses `RepositoryLayout.Root` like `PortalViewModelStructureTests.cs:62`). Structural assertions over every `*.cs` under `wasm/Nx.Web.ViewModels/Screens` (skip `obj`/`bin`), reading text:
   - `LoadSequenceCalls_AreOnlyInsideTheHelper`: no file other than `LoadSequence.cs` contains `.Begin()`; `LoadSequence.cs` contains `RunAsync`.
   - `ScreensWithALoadSequence_RunLoadsThroughTheHelper`: every file containing `new LoadSequence()` also contains `_loads.RunAsync(`, and contains no `catch (Exception ex) when (ScreenErrors.IsTransport(ex))` block that mentions `_loads.IsCurrent` (that skeleton must not come back).
   - `SessionsScreen_UsesTheLoadSequence`: `SessionsScreen.cs` contains `new LoadSequence()` and `_loads.RunAsync(`.
   Confirm each assertion fails on the pre-change tree (run the test project before step 2 or reason from the Findings line numbers) and passes after; state which in the PR body.

## Constraints

- Skills: `csharp-aot`, `testing`, `do-not-do`, `review-gates`. Wasm view models stay free of browser storage, `IJSRuntime`, logging and `System.Security.Cryptography`; the helper adds none (`PortalViewModelStructureTests` still passes).
- Plausible wrong fix: making `RunAsync` also swallow `OperationCanceledException`, or clearing `IsLoading` unconditionally in `finally`. Both change behaviour (a cancelled caller must see its cancellation; a superseded load must not clear the newest load's flag). The helper must be a verbatim move of the existing skeleton.
- Do not make `LoadSequence` public, do not add a second helper type, do not route `AuditLogScreen`, `RoutingScreen` or `ChannelAccountsScreen` through it, and do not change any page (`.razor`) or `ScreenErrors`.
- No behaviour change on any converted screen beyond the `SessionsScreen` gating; existing tests for those screens must pass unmodified.
- Stay strictly inside `Declared paths`.

## Definition of done

- [ ] `LoadSequence.RunAsync(Action<bool>, Action<string?>, Func<long, Task>)` exists; `grep -rn "\.Begin()" wasm/Nx.Web.ViewModels/Screens` matches only inside `LoadSequence.cs`.
- [ ] After `LoadAsync` on a stub returning `ListMemberDeviceSessionsAsync` for load 1 (pending) then load 2 (`[laptop]`), completing load 1 with `[phone]` leaves `SessionsScreen.Rows == [laptop]` (`SessionsScreenTests.Load_Overlapping_NewestResponseWins`).
- [ ] While load 2 is pending, completing load 1 leaves `SessionsScreen.IsLoading == true` (`SessionsScreenTests.Load_SupersededLoad_DoesNotClearLoadingOfNewest`).
- [ ] `LoadSequenceTests.RunAsync_SupersededTransportFailure_IsDropped`, `RunAsync_TransportFailure_SetsNetworkOnlyForNewestTicket`, `RunAsync_SetsLoadingAndClearsErrorBeforeBodyRuns`, `RunAsync_Cancellation_Propagates` pass.
- [ ] `PortalLoadStructureTests.LoadSequenceCalls_AreOnlyInsideTheHelper`, `ScreensWithALoadSequence_RunLoadsThroughTheHelper`, `SessionsScreen_UsesTheLoadSequence` pass, and fail if a hand-written `Begin()` / catch-finally skeleton is reintroduced in any screen.
- [ ] All pre-existing `tests/wasm/Nx.Web.Tests` tests pass without edits other than the two declared files.
- [ ] All verification commands exit `0` with `0 Warning(s), 0 Error(s)`.

## Verification

```pwsh
# Run sequentially, never in parallel, never against Nx.sln:
dotnet build wasm/Nx.Web.ViewModels/Nx.Web.ViewModels.csproj -c Release
dotnet build wasm/Nx.Web/Nx.Web.csproj -c Release
dotnet test tests/wasm/Nx.Web.Tests/Nx.Web.Tests.csproj -c Release --verbosity minimal
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
```

## Out of scope

- `AuditLogScreen`, `RoutingScreen`, `ChannelAccountsScreen`, `ZaloLoginFlow`, `FacebookPageConnectFlow` load logic.
- Any `.razor` page, localization resource, wire contract, or `Nx.Web.ViewModels.cs`.
- Debouncing or caching list loads, and any change to when pages call `LoadAsync`.
