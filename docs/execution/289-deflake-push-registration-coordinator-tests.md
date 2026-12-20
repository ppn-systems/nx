# 289 — Deflake PushRegistrationCoordinatorTests and drop a vacuous architecture assertion

> **Type:** test
> **Scope:** `tests/app` (push registration coordinator tests), `tests/architecture` (omnichannel permissions structure test)
> **Depends on:** none
> **Declared paths:**
> - `tests/app/Nx.UI.Tests/PushRegistrationCoordinatorTests.cs`
> - `tests/architecture/Nx.Architecture.Tests/OmnichannelPermissionsChangedOnlyStructureTests.cs`

## Context

CI run 50633561580 (PR #379, branch `perf/287-pin-unpin-round-trips`) failed on attempt 1 in job `Test (light)` (job id 156237676302) with a single failure out of 1737 tests in `Nx.UI.Tests`; attempt 2 passed with no code change, so it is a flake in the test, not in PR #379. The failing test is `PushRegistrationCoordinatorTests.ReRegistersOnTokenChange_AndUnregistersTheRotatedDevice`. The cause is a wrong wait point in the test's fake client: it signals "registered" and "unregistered" from inside the fake call, while the coordinator persists the new device id only after that call returns. The test then reads the store too early. Separately, `IOmnichannelWorkspaceSession_EventIsAbstract` ends with a vacuous `Assert.NotNull(tail)` on a `string` that can never be null. Fix both without retries, sleeps, skips or wider timeouts (`testing`: deterministic tests, no fixed `Task.Delay` waits; `do-not-do`).

## Findings

- Verified (CI log): attempt 1 of run 50633561580, job `Test (light)`: `Nx.UI.Tests.PushRegistrationCoordinatorTests.ReRegistersOnTokenChange_AndUnregistersTheRotatedDevice [FAIL]` after 20 ms, `Assert.Equal() Failure: Values differ`, `Expected: f206bf4d-75c9-4c39-a5f8-8503284f9ab0`, `Actual:   9938c630-8e69-42d3-afda-47adfa6c1be3`, stack frame `PushRegistrationCoordinatorTests.cs:line 74`; summary `Failed: 1, Passed: 1736, Total: 1737`. Retrieve with `gh api repos/ppn-systems/nx/actions/jobs/156237676302/logs` and grep `PushRegistration`.
- Verified: line 74 is `Assert.Equal(_client.NextDeviceId, await _ids.LoadAsync(Scope));` — `tests/app/Nx.UI.Tests/PushRegistrationCoordinatorTests.cs:74`. Expected is the rotated (second) device id; actual is the first device id, i.e. the store still held the old id.
- Verified: the test waits on `_client.WaitForUnregistrationsAsync(1)` (`PushRegistrationCoordinatorTests.cs:72`), and `FakeClient.UnregisterPushDeviceAsync` increments `_unregisteredSignal` inside the call (`:326`), before returning to the coordinator.
- Verified: in the coordinator, `PersistDeviceIdAsync` loads the previous id, calls `UnregisterPushDeviceAsync(old)` and only afterwards `_store.SaveAsync(_scopeKey, deviceId)` — `app/Nx.Shell/Push/PushRegistrationCoordinator.cs:260-273`. The registration runs on a `Task.Run` background task (`:157`) and the test never awaits it. So the signal fires between the unregister (`:265`) and the save (`:273`); the test thread can read the store in that window. Same shape for `WaitForRegistrationsAsync` (signal at `PushRegistrationCoordinatorTests.cs:309` precedes the persist at `PushRegistrationCoordinator.cs:243`), but only line 74 asserts store content after such a wait.
- Verified: a second latent race in the same fake: `RegisterPushDeviceAsync` increments the registered signal at `:309`, then re-reads `this.NextDeviceId` at `:311` for the return value. The test sets `_client.NextDeviceId = Guid.NewGuid()` right after `WaitForRegistrationsAsync(1)` (`:67`), so the first registration can return the new id instead of the one stored in `LastDeviceId` (`:306`). That would show up as a hang/timeout in `WaitForUnregistrationsAsync` rather than the observed failure.
- Verified: the coordinator is not at fault. `PersistDeviceIdAsync` runs while `_gate` is held (`PushRegistrationCoordinator.cs:208-253`) and `SignOutAsync` takes the same gate (`:88`), so tests that call `RegisterNowAsync()` or `SignOutAsync()` observe a fully persisted state; only the `Start()` + signal-wait path is racy. No production change is needed.
- Verified: `SignOut_UnregistersAndClearsTheStoredDeviceId` (`:78-98`) waits on `WaitForRegistrationsAsync(1)` and then calls `SignOutAsync`, which blocks on `_gate` until the in-flight persist finishes, so it is not racy. `Start_RegistersInBackground` (`:47-56`) asserts only the registered token, which is added before the signal (`:305-309`).
- Verified (scan, same test project `tests/app/Nx.UI.Tests`): the only other users of `CountSignal` / `SignalingTimeProvider` are `RoomMuteCoordinatorTests.cs` and `RoomListPushServiceTests.cs`. In both, the awaited signal is raised after the state the test then asserts (`FakeStore.Expire` is incremented after `RemoveAll` at `RoomMuteCoordinatorTests.cs:123-124`; `RoomListPushService.PreferencesChanged` precedes `Idle`, `app/Nx.Shell/Services/RoomListPushService.cs:127,159`; timers are signalled after creation). `AvatarHydrationTests.cs` memoizes before invoking callbacks (`ui/Nx.UI.ViewModels/Workspace/AvatarBytesHydrator.cs:148-152` before the callback loop at `:160`). No file other than `PushRegistrationCoordinatorTests.cs` has the "fake signals mid-call, test then asserts state the SUT writes after the call returns" pattern, so nothing else is edited.
- Verified: the architecture test ends with `string tail = port[(index + Member.Length)..];` (`tests/architecture/Nx.Architecture.Tests/OmnichannelPermissionsChangedOnlyStructureTests.cs:37`) and `Assert.NotNull(tail);` (`:40`); `tail` is used nowhere else, and `index` stays used by the preceding `Assert.True(index >= 0)` (`:36`).
- Suspected: none.

## Tasks

1. In `tests/app/Nx.UI.Tests/PushRegistrationCoordinatorTests.cs`, add `using Nx.Shell.Push.Abstractions;` and a private nested `sealed class SignalingDeviceIdStore : IPushDeviceIdStore` that wraps an `InMemoryPushDeviceIdStore`. `LoadAsync` delegates. `SaveAsync` awaits the inner save and only then calls `Saved.Increment()` (a `CountSignal`, defined in `RoomMuteCoordinatorTests.cs:43`), so the signal means "the id is now readable". Expose `Task WaitForSavesAsync(int count) => Saved.WaitAsync(count)`. Add an optional gate for the new regression test: expose `public TaskCompletionSource? BlockSave { get; set; }` that, when non-null, `SaveAsync` awaits (`await this.BlockSave.Task.ConfigureAwait(false)`) before the inner save. Use explicit types, `this.`, 2-line file header unchanged (`csharp-aot`).
2. Change the field `_ids` to `SignalingDeviceIdStore` (still passed to `PushRegistrationCoordinator` as the store in `Create()`).
3. Fix the fake's id race: in `FakeClient.RegisterPushDeviceAsync`, capture `Guid issued = this.NextDeviceId;` once inside the `lock (_gate)` block, set `this.LastDeviceId = issued;` there, and `return Task.FromResult((OpStatus.Ok, issued));` after the signal. Keep every other behaviour of the fake.
4. Fix `ReRegistersOnTokenChange_AndUnregistersTheRotatedDevice`: keep the `:64-73` structure and assertions (`["fcm-1","fcm-2"]` tokens, `Assert.Contains(first, unregistered)`, store equals `NextDeviceId`), but replace the unregistration wait with the persisted-state wait. After `await _client.WaitForRegistrationsAsync(2);` add `await _ids.WaitForSavesAsync(2);` (first and second `SaveAsync`) and keep `await _client.WaitForUnregistrationsAsync(1);`. Only then assert the store. Capture the expected second id in a local (`Guid second = Guid.NewGuid(); _client.NextDeviceId = second;`) and assert `Assert.Equal(second, await _ids.LoadAsync(Scope))`.
5. Add regression test `TokenRotation_StoresNewDeviceIdOnlyAfterRotatedDeviceIsUnregistered` in the same class: register `fcm-1`, wait for registration 1 and save 1; set `_ids.BlockSave = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously)`; set a new `NextDeviceId`; `_source.Raise("fcm-2")`; `await _client.WaitForUnregistrationsAsync(1)`. While the save is blocked assert `Assert.Equal(first, await _ids.LoadAsync(Scope))` (still the old id) and `Assert.Contains(first, _client.UnregisteredSnapshot())`; then `_ids.BlockSave.SetResult()`, `await _ids.WaitForSavesAsync(2)` and assert the store holds the new id. This pins the ordering the old wait point ignored, deterministically, with no sleeps. `SignalingDeviceIdStore.SaveAsync` for the blocked call must still increment `Saved` after the inner save.
6. In `tests/architecture/Nx.Architecture.Tests/OmnichannelPermissionsChangedOnlyStructureTests.cs`, in `IOmnichannelWorkspaceSession_EventIsAbstract` delete the line `string tail = port[(index + Member.Length)..];` and the line `Assert.NotNull(tail);`. Keep `Assert.True(index >= 0)` and both `Assert.DoesNotContain` lines unchanged.

## Constraints

- `testing`: no `Thread.Sleep`, no `Task.Delay` waits, no retry attributes, no `Skip`, no wider timeouts; waits are `CountSignal` waits (its 30-second timeout at `RoomMuteCoordinatorTests.cs:95` only guards a hung test and stays as is). Method names `Method_State_Expectation`.
- Plausible wrong fixes, all rejected: wrapping line 74 in a retry/poll loop; adding a delay before the assertion; moving the production signal or changing `PushRegistrationCoordinator.cs` (the coordinator's order unregister-then-save is intended and correct); removing the line-74 assertion.
- Do not add a test that caps or pins any source file's line count.
- `csharp-aot` / `do-not-do`: file header, explicit types (no `var`), `this.` on instance members, no `Nx`-prefixed type names, zero warnings (`-c Release`).
- Stay strictly inside `Declared paths`; any other edit is a blocker issue.

## Definition of done

- [ ] `PushRegistrationCoordinatorTests.ReRegistersOnTokenChange_AndUnregistersTheRotatedDevice` asserts `Assert.Equal(second, await _ids.LoadAsync(Scope))` only after `_ids.WaitForSavesAsync(2)` has completed, and still asserts tokens `["fcm-1","fcm-2"]` and that `first` is in `UnregisteredSnapshot()`.
- [ ] `FakeClient.RegisterPushDeviceAsync` returns the same id it stored in `LastDeviceId` (single read of `NextDeviceId` inside the lock).
- [ ] `PushRegistrationCoordinatorTests.TokenRotation_StoresNewDeviceIdOnlyAfterRotatedDeviceIsUnregistered` passes: with the second save blocked, `LoadAsync(Scope)` equals `first` and `UnregisteredSnapshot()` contains `first`; after release the store equals the new id.
- [ ] `git diff` of `PushRegistrationCoordinatorTests.cs` contains no `Task.Delay`, `Thread.Sleep`, `Skip` or `Retry`, and `app/Nx.Shell/Push/PushRegistrationCoordinator.cs` is unchanged.
- [ ] `OmnichannelPermissionsChangedOnlyStructureTests.IOmnichannelWorkspaceSession_EventIsAbstract` contains neither `tail` nor `Assert.NotNull` and keeps `Assert.True(index >= 0)` plus the two `Assert.DoesNotContain` calls.
- [ ] `dotnet test tests/app/Nx.UI.Tests/Nx.UI.Tests.csproj -c Release --filter "FullyQualifiedName~PushRegistrationCoordinatorTests" --verbosity minimal` passes when run 20 times in a row (loop the command; all 20 exit `0`).
- [ ] All `Verification` commands exit `0` with `0 Warning(s), 0 Error(s)`.

## Verification

```pwsh
# Run sequentially — never run dotnet build/test in parallel, and target .csproj directly:
dotnet test tests/app/Nx.UI.Tests/Nx.UI.Tests.csproj -c Release --filter "FullyQualifiedName~PushRegistrationCoordinatorTests" --verbosity minimal
dotnet test tests/app/Nx.UI.Tests/Nx.UI.Tests.csproj -c Release --verbosity minimal
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
```

## Out of scope

- Any change to `app/Nx.Shell/Push/PushRegistrationCoordinator.cs`, `InMemoryPushDeviceIdStore`, `CountSignal` or `SignalingTimeProvider` (shared with `RoomMuteCoordinatorTests` / `RoomListPushServiceTests`, which were scanned and are not racy).
- Re-running or editing PR #379's branch.
- Adding file-size or line-count tests.
