# 193 — Make the no-SynchronizationContext-capture tests deterministic and make the Messenger media rehoster fail closed on unknown types

> **Coordinator decisions (binding):**
> - Also convert the other real-time waits in the two declared test files (the 5 s `WaitAsync` waits and `Task.Delay(100)`) to deterministic signalling where it is straightforward; list any you leave and why in the PR body.
> - No overlap with 190 (it does not declare these test files); run now. Stay out of 187, 188, 189, 190 files.
> - Never skip a test, never just raise a timeout, never raise a budget; never write the abbreviation "Org". Never rebase: merge origin/master.


> **Type:** fix
> **Scope:** `tests/app` (session-service tests) and `satellites/connector-messenger`
> **Depends on:** none (prompts 187–190 are running in parallel and own disjoint files; see Constraints)
> **Declared paths:**
> - `tests/app/Nx.UI.Tests/Session/QuickReplySessionServiceTests.cs`
> - `tests/app/Nx.UI.Tests/Session/QuickReplyBehaviourTests.cs`
> - `satellites/Nx.Connector.Messenger/Media/MessengerMediaRehoster.cs`
> - `tests/satellites/Nx.Connector.Messenger.Tests/MessengerMediaRehosterTests.cs`

## Context

Two small follow-ups after #258 (exec/191). (1) `QuickReplySessionServiceTests.NoSynchronizationContextCapture` failed once on the Windows CI job with a 5 s timeout and passed on rerun. (2) #258 replaced the Messenger rehoster's private `MatchesDeclaredType` (which returned `false` for unknown types) with `FamilyOf`, whose `_ => MediaFamily.Any` accepts everything; the Zalo mapping (`ZaloMediaRehoster.IsKindSatisfiedBy`) throws `ArgumentOutOfRangeException` on an unknown kind. Untrusted provider input must fail closed (`do-not-do`, `omnichannel`). No test may be skipped, and no timeout or production limit may be raised.

## Findings

- Verified: the flaky test starts a dedicated `Thread` only to set a `CountingSynchronizationContext` and call `service.OnChangedHint(...)`, then waits for the thread via `started.Task.WaitAsync(TimeSpan.FromSeconds(5))` — `tests/app/Nx.UI.Tests/Session/QuickReplySessionServiceTests.cs:214-222`.
- Verified: it then completes `gate` (a `TaskCreationOptions.RunContinuationsAsynchronously` TCS, line 207) and waits for the `QuickRepliesChanged` event with a second `WaitAsync(TimeSpan.FromSeconds(5))` (line 225). `RunContinuationsAsynchronously` forces the relist continuation (`ConfigureAwait(false)` in `app/Nx.Shell/Services/QuickReplySessionService.cs:243`) through the thread pool, and `WaitAsync` itself uses a real timer.
- Verified: `OnChangedHint` is synchronous until its first real await (`app/Nx.Shell/Services/QuickReplySessionService.cs:228-247`); the synchronization context is only captured at that point, so the dedicated thread is not needed: the test thread can set the context, call `OnChangedHint`, and restore the previous context in a `finally`.
- Verified: the sibling `tests/app/Nx.UI.Tests/Session/QuickReplyBehaviourTests.cs:103-132` (`Events_DoNotCaptureASynchronizationContext`) uses the identical dedicated-thread, `RunContinuationsAsynchronously` gate, two 5 s `WaitAsync` pattern (lines 112-128). `TagBehaviourTests.TagsPush_RaisesLabelsChangedOnTheCallingThread_WithoutSynchronizationContextPosts` (`TagBehaviourTests.cs:228-257`) is already deterministic (calling thread, context restored in `finally`) and is the model to copy. No other test in `tests/app` uses `CountingSynchronizationContext` (`SessionTestDoubles.cs:30`).
- Verified: other 5 s `WaitAsync` waits exist at `QuickReplySessionServiceTests.cs:168,199` and `QuickReplyBehaviourTests.cs:70` plus a real `Task.Delay(100)` at `QuickReplyBehaviourTests.cs:71`.
- Suspected: root cause is a wait on thread-pool progress under CI load (xUnit runs test classes in parallel; on the Windows job a starved pool delays the new-thread start signal or the relist continuation beyond 5 s). Confirm by reading both tests; the fix removes every pool/thread/timer dependency from the two tests regardless.
- Verified: `satellites/Nx.Connector.Messenger/Media/MessengerMediaRehoster.cs:61-62` `IsDownloadableType` accepts `image|video|audio|file`; `RehostAsync` rejects other types with `MediaDownloadFailure.UnsupportedType` at line 69-72 before the download; `FamilyOf` (lines 131-138) maps every other string to `MediaFamily.Any`, so any future edit that widens `IsDownloadableType` without `FamilyOf` silently accepts any bytes. The only caller of `IsDownloadableType` is `satellites/Nx.Connector.Messenger/Inbound/MessengerInboundMediaProcessor.cs:183`.
- Verified: the existing theory `MessengerMediaRehosterTests` (`[InlineData("location")]`, `"template"`, `"fallback"`, `""`, around line 119) already covers the early `UnsupportedType` rejection; it does not cover `FamilyOf`.

## Tasks

1. In `QuickReplySessionServiceTests.NoSynchronizationContextCapture` remove the `Thread`, the `started` TCS and both `WaitAsync` calls. Make `gate` a plain `TaskCompletionSource<ListQuickRepliesOutcome>` (no `RunContinuationsAsynchronously`) so `SetResult` runs the relist continuation inline on the calling thread. Body: save `SynchronizationContext? previous = SynchronizationContext.Current;` set the `CountingSynchronizationContext`, call `service.OnChangedHint(QuickReplyScope.Organization)`, restore `previous` in a `finally`; then `gate.SetResult(...)`; then `Assert.True(raised.Task.IsCompleted)` and `Assert.Equal(0, context.PostCount)`. The method may become non-`async`. If after the change the event is not raised synchronously in the local run, do not add a timeout: instead raise the event inside a handler that records completion and complete the gate from within the test thread using the same inline mechanism, or report a blocker.
2. Apply the same change to `QuickReplyBehaviourTests.Events_DoNotCaptureASynchronizationContext` (use `h.PushQuickReplies(QuickReplyScope.Organization)` on the test thread under the counting context, restore it in `finally`, inline `gate`, assert `raised.Task.IsCompleted` and `PostCount == 0`). Keep the `SessionHarness` disposal pattern.
3. Do not touch `TagBehaviourTests.cs`. Leave the other `WaitAsync` waits (`QuickReplySessionServiceTests.cs:168,199`, `QuickReplyBehaviourTests.cs:70-71`) alone unless the executor can prove (by reading) they use the same thread-start race; list any left as follow-up in the PR body.
4. In `MessengerMediaRehoster.cs` replace `FamilyOf` with a single mapping used by both checks: `private static bool TryGetFamily(string type, out MediaFamily family)` returning `true` with `Image`/`Video`/`Audio` for `"image"`/`"video"`/`"audio"`, `MediaFamily.Any` only for the explicit `"file"`, and `false` (with `family = default`) for everything else. `IsDownloadableType(type)` becomes `TryGetFamily(type, out _)`; `RehostAsync` calls `TryGetFamily` once at the top and returns `MessengerRehostResult.Fail(MediaDownloadFailure.UnsupportedType, transient: false)` when it returns `false`, then passes the resulting `family` to `MediaSniffer.IsAcceptable(contentType, family)`. There is no `_ => MediaFamily.Any` arm anywhere.
5. Add tests in `MessengerMediaRehosterTests.cs`: `IsDownloadableType_UnknownType_ReturnsFalse` (theory over `"location"`, `"template"`, `"fallback"`, `""`, `"IMAGE"`, `"files"`) and `IsDownloadableType_KnownTypes_ReturnsTrue` (`image|video|audio|file`); and `RehostAsync_UnknownType_DoesNotDownloadAndReturnsUnsupportedType` asserting the fake downloader received no call (extend the existing theory if its fixtures already assert this; reuse existing fakes in the project, do not add new files).

## Constraints

- Follow `testing`, `csharp-aot`, `do-not-do`, `omnichannel`, `review-gates`. 2-line PPN Systems Apache-2.0 header kept, explicit types (no `var`), `this.` on instance members, no `Nx` type prefix, never abbreviate "Organization" as "Org".
- Wrong fix 1: raising the `5` second timeouts, adding `[Fact(Skip=...)]`, or adding retries. Wrong fix 2: keeping the dedicated `Thread` and only swapping `WaitAsync` for `Task.Delay`/polling. The deterministic fix is to run on the calling thread with inline continuations and assert `IsCompleted`.
- Wrong fix for the satellite: leaving `_ => MediaFamily.Any` and relying on the earlier guard, or mapping unknown to `MediaFamily.Image`. Do not change `MediaSniffer`/`MediaFamily` (`satellites/Nx.Satellites.Media`), the Zalo rehoster, `MediaDownloadFailure`, or any limit/budget.
- Must not touch files owned by running prompts: 187 (server dead code, `QuickReplyService`, `TagService`, quick-reply/tag rules, `OrganizationUnitRules`, `SqlEnumValues`, retention providers, `Nx.Handlers`/`Nx.Host` csproj), 188 (data-subject stores/services, `Program.cs`), 189 (`AppShellViewModel` and its split, `AppShellView`, `ClientStoragePaths`, `SecretEnvelope`, `VideoAttachmentTests`), 190 (`SocketWorkspaceSession*`, new Shell session services). No production file under `app/` is edited by this prompt.
- Stay strictly inside `Declared paths`; any other required edit is a blocker issue.

## Definition of done

- [ ] `grep -nE "new Thread|WaitAsync|Task.Delay" ` over the bodies of `QuickReplySessionServiceTests.NoSynchronizationContextCapture` and `QuickReplyBehaviourTests.Events_DoNotCaptureASynchronizationContext` prints nothing.
- [ ] Both tests pass 20 consecutive runs: `dotnet test tests/app/Nx.UI.Tests/Nx.UI.Tests.csproj -c Release --filter "FullyQualifiedName~NoSynchronizationContextCapture|FullyQualifiedName~Events_DoNotCaptureASynchronizationContext"` repeated 20 times, each `Passed: 2`; neither is skipped.
- [ ] Each of the two tests asserts `context.PostCount == 0` and `raised.Task.IsCompleted == true` after `gate.SetResult(...)`.
- [ ] `MessengerMediaRehoster.cs` contains no `MediaFamily.Any` outside the `"file"` arm: `grep -n "MediaFamily.Any" satellites/Nx.Connector.Messenger/Media/MessengerMediaRehoster.cs` prints exactly one line.
- [ ] `IsDownloadableType_UnknownType_ReturnsFalse`, `IsDownloadableType_KnownTypes_ReturnsTrue` and `RehostAsync_UnknownType_DoesNotDownloadAndReturnsUnsupportedType` pass (the Messenger test project has Testcontainers-based tests; if Docker is unavailable run with `--filter "FullyQualifiedName~MessengerMediaRehosterTests"` and state it).
- [ ] All build and test commands below exit `0` with `0 Warning(s), 0 Error(s)`.

## Verification

```pwsh
# Run sequentially, never in parallel, target .csproj directly:
dotnet build satellites/Nx.Connector.Messenger/Nx.Connector.Messenger.csproj -c Release
dotnet test tests/satellites/Nx.Connector.Messenger.Tests/Nx.Connector.Messenger.Tests.csproj -c Release --filter "FullyQualifiedName~MessengerMediaRehosterTests|FullyQualifiedName~MessengerInboundMediaProcessorTests" --verbosity minimal
dotnet test tests/app/Nx.UI.Tests/Nx.UI.Tests.csproj -c Release --filter "FullyQualifiedName~QuickReply|FullyQualifiedName~TagBehaviour" --verbosity minimal
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
```

## Out of scope

- Other `WaitAsync` or `Task.Delay` uses in `tests/` not named above; changing CI parallelism or xUnit configuration.
- Any change to `MediaSniffer`, `MediaFamily`, the Zalo rehoster, Messenger inbound/outbound behaviour, retry policy, size or time limits.
- Production code under `app/`, `server/`, `ui/`, `client/`.
