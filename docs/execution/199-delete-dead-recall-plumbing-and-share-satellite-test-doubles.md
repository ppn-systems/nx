# 199 — Delete the dead agent-recall plumbing, share the duplicated satellite test doubles, and replace polling waits in satellite tests

> **Coordinator decisions (binding):**
> - `tests/satellites/Nx.FCM.Tests/TestSupport.cs` is declared for the Task 3 fallback only (a signal hook on `FakePushStore`). Prompt 198 removes `DueAt` from it: on any conflict keep 198's removal and never reintroduce `DueAt`.
> - Dev phase: wire contracts and database shape need not be preserved, but this prompt deliberately makes no wire, contract or migration change (see Out of scope).
> - Never rebase: bring in `origin/master` with `git merge origin/master`. The executor has no Docker: Testcontainers-based tests (`tests/server/Nx.Application.Tests` integration tests, Zalo `PostgresFixture` tests, SeaweedFS tests) are left to CI; build them, state in the PR body that they were not run.
> - Never skip a test, never raise a timeout, budget or limit, never write the abbreviation "Org" (write "Organization"), never prefix a C# type with `Nx`.
> - Prompt 197 is running: do not touch `server/Nx.Abstractions/Identity/**`, `server/Nx.Application/Identity/**`, `server/Nx.Handlers/Identity/**`, `server/Nx.Host/Startup.cs`, `server/Nx.Host/Program.cs`, `tests/server/Nx.Host.Tests/**`.
> - Prompt 198 is running: do not touch server chat application services or handlers, `server/Nx.Infrastructure/Persistence/Chat/**`, `server/Nx.Infrastructure/Persistence/Push/**`, `tests/server/Nx.Server.TestDoubles/InMemoryChatStore*.cs`, the RoomLifecycle tests or the C2SBounds tests. 198 deletes `NotificationOutboxEntry.DueAt` and its one-line assignment in `tests/satellites/Nx.FCM.Tests/TestSupport.cs`. This prompt edits `TestSupport.cs` only if Task 5 needs it; on a merge conflict in that file **keep 198's `DueAt` removal and never reintroduce `DueAt`**.
> - Never touch `wasm/`, `ui/`, `app/`, `client/`.

> **Type:** refactor
> **Scope:** `server/omnichannel persistence` (dead recall enqueue), `tests/satellites` (shared test doubles, deterministic waits)
> **Depends on:** 186 (merged: retired agent recall and typing). Runs beside 197 and 198 on disjoint files.
> **Declared paths:**
> - `server/Nx.Abstractions/Persistence/Omnichannel/IMessageActionStore.cs`
> - `server/Nx.Abstractions/Persistence/Omnichannel/IMessageStateStore.cs`
> - `server/Nx.Infrastructure/Persistence/Omnichannel/PostgresMessageActionStore.cs`
> - `server/Nx.Infrastructure/Persistence/Omnichannel/PostgresMessageStateStore.cs`
> - `server/Nx.Infrastructure/Persistence/Omnichannel/OmnichannelSql.cs`
> - `server/Nx.Domain/Omnichannel/OutboundActionDispatch.cs`
> - `tests/server/Nx.Server.TestDoubles/InMemoryOmnichannelStore.cs`
> - `tests/server/Nx.Application.Tests/OmnichannelMessageActionStoreIntegrationTests.cs`
> - `tests/server/Nx.Application.Tests/OmnichannelClaimRecoveryStoreIntegrationTests.cs`
> - `tests/server/Nx.Application.Tests/OmnichannelDeferredSessionAdoptionIntegrationTests.cs`
> - `tests/satellites/Nx.Satellites.TestDoubles/Nx.Satellites.TestDoubles.csproj` (new)
> - `tests/satellites/Nx.Satellites.TestDoubles/FakeBlobStore.cs` (new)
> - `tests/satellites/Nx.Satellites.TestDoubles/ScriptedHandler.cs` (new)
> - `tests/satellites/Nx.Satellites.TestDoubles/HangingHandler.cs` (new)
> - `tests/satellites/Nx.Satellites.TestDoubles/MediaBytes.cs` (new)
> - `tests/Nx.Tests.slnx`
> - `tests/satellites/Nx.Connector.Messenger.Tests/Nx.Connector.Messenger.Tests.csproj`
> - `tests/satellites/Nx.Connector.Messenger.Tests/FakeMedia.cs` (delete)
> - `tests/satellites/Nx.Connector.Messenger.Tests/MessengerInboundMediaProcessorTests.cs`
> - `tests/satellites/Nx.Connector.Messenger.Tests/MessengerMediaRehosterTests.cs`
> - `tests/satellites/Nx.Connector.Zalo.Tests/Nx.Connector.Zalo.Tests.csproj`
> - `tests/satellites/Nx.Connector.Zalo.Tests/FakeMedia.cs` (delete)
> - `tests/satellites/Nx.Connector.Zalo.Tests/ZaloMediaGuardTests.cs`
> - `tests/satellites/Nx.Connector.Zalo.Tests/ZaloMediaKindTests.cs`
> - `tests/satellites/Nx.Connector.Zalo.Tests/ZaloMediaPipelineTests.cs`
> - `tests/satellites/Nx.Connector.Zalo.Tests/ZaloMediaSnifferSelectionTests.cs`
> - `tests/satellites/Nx.Connector.Zalo.Tests/ZaloOutboundPartsTests.cs`
> - `tests/satellites/Nx.Connector.Zalo.Tests/ZaloOutboundSenderTests.cs`
> - `tests/satellites/Nx.Connector.Zalo.Tests/ZaloOutboundTimeoutTests.cs`
> - `tests/satellites/Nx.Connector.Zalo.Tests/ZaloMessageActionTests.cs`
> - `tests/satellites/Nx.Satellites.Http.Tests/Nx.Satellites.Http.Tests.csproj`
> - `tests/satellites/Nx.Satellites.Http.Tests/TestHandlers.cs` (delete)
> - `tests/satellites/Nx.Satellites.Http.Tests/GuardedMediaDownloaderTests.cs`
> - `tests/satellites/Nx.FCM.Tests/PushWorkerResilienceTests.cs`
> - `AGENTS.md` (one line: the `tests/` layout entry, line 39)
> - `.agents/skills/testing/SKILL.md` (one line: line 44)
> - `.agents/skills/csharp-aot/reference/build-and-packages.md` (one line: line 18)

## Context

Three leftovers after #268 (prompt 186, retired agent recall and typing), #258 (191), #265 (193). (1) `IMessageActionStore.EnqueueRecallAsync` and `IMessageStateStore.MarkRecalledAsync` have no production caller any more. (2) The satellite test projects each carry their own copy of the same fakes (`FakeBlobStore`, `ScriptedHandler`, `HangingHandler`, `MediaBytes`). (3) Two satellite tests poll with `Task.Delay` or race a timer instead of using a deterministic signal. All three are behaviour-preserving: no production behaviour, wire contract or migration changes.

## Findings

All facts verified on `origin/master` after `git fetch origin master`.

### 1. Dead recall plumbing

- Verified: `EnqueueRecallAsync` is declared at `server/Nx.Abstractions/Persistence/Omnichannel/IMessageActionStore.cs:23`, implemented at `server/Nx.Infrastructure/Persistence/Omnichannel/PostgresMessageActionStore.cs:33` and `tests/server/Nx.Server.TestDoubles/InMemoryOmnichannelStore.cs:805`. `git grep "EnqueueRecallAsync" origin/master -- server satellites` returns only those three files; the other callers are tests: `tests/server/Nx.Application.Tests/OmnichannelMessageActionStoreIntegrationTests.cs:78,162,163,166,193`, `OmnichannelClaimRecoveryStoreIntegrationTests.cs:119`. No handler, service (`server/Nx.Application/Omnichannel/Messaging/MessageActionService.cs` only enqueues reactions and Seen commands) or satellite calls it.
- Verified: its SQL `OmnichannelSql.InsertRecallJob` (`OmnichannelSql.cs:628-639`) and the private `MessageInConversationSql` / `MessageInConversationAsync` helper (`PostgresMessageActionStore.cs:20,115-125`) are used by nothing else (`MessageInConversationAsync` is called only at line 43).
- Verified: `IMessageStateStore.MarkRecalledAsync` (`IMessageStateStore.cs:19`), `PostgresMessageStateStore.cs:30`, `OmnichannelSql.MarkRecalled` (`OmnichannelSql.cs:691`) and `InMemoryOmnichannelStore.cs:774` have no production caller either: `git grep "MarkRecalledAsync(" origin/master -- server satellites app client ui wasm` shows only the declarations/implementations. The remaining references are tests: `OmnichannelMessageActionStoreIntegrationTests.cs:178,179,184`, `OmnichannelDeferredSessionAdoptionIntegrationTests.cs:184` (and `MarkRecalled_*` tests at 173 and 311), and a negative assertion `tests/satellites/Nx.Connector.Zalo.Tests/ZaloMessageActionTests.cs:103`.
- Verified: **not dead, keep:** `MarkRecalledByProviderIdAsync` (called by `server/Nx.Host/Omnichannel/ZaloInboundHandler.cs:81`, a customer undo), `OutboundJobKind.Recall` (`server/Nx.Domain/Omnichannel/OutboundJobKind.cs:13`, still read by `GetActionDispatch`/`CompleteActionJob`/reclaim SQL `OmnichannelSql.cs:562,679,687`, and by the Zalo guard `satellites/Nx.Connector.Zalo/Outbound/ZaloOutboundSender.cs:415` and tests `ZaloMessageActionTests.cs:92-103`, `MessengerOutboundSenderTests.cs:265`), and `SqlEnumValues.OutboundJobKindRecall` (`server/Nx.Infrastructure/Persistence/SqlEnumValues.cs:63`, used by those SQL strings).
- Verified: typing: `git grep -n -i "typing" origin/master -- satellites tests/satellites server/Nx.Domain/Omnichannel server/Nx.Application/Omnichannel server/Nx.Infrastructure/Persistence/Omnichannel contracts/Nx.Contracts.Omnichannel` returns exactly one hit, the stale summary comment `tests/satellites/Nx.Connector.Zalo.Tests/ZaloMessageActionTests.cs:26` ("Quote, recall, reaction, typing and seen"). All other typing code is in chat (`RoomPresenceService`, `IRoomPresenceNotifier`) and is owned by prompt 198, not here.
- Suspected (do not act): the unique index `ux_omni_outbound_job_recall` (`server/Nx.Infrastructure/Migrations/Scripts/0001_baseline.sql:982`) and the `OutboundJobKind.Recall` enum member exist only to serve the removed enqueue path plus a leftover-job guard. Removing them needs a migration/baseline edit and schema-snapshot change, which is a cross-cutting shared file; report as follow-up in the PR body.

### 2. Duplicated satellite test fixtures

- Verified: `FakeBlobStore : IMediaBlobStore` is defined twice. `tests/satellites/Nx.Connector.Messenger.Tests/FakeMedia.cs:18` (has `Fail`, throws `MediaStorageException("bucket down")`) and `tests/satellites/Nx.Connector.Zalo.Tests/FakeMedia.cs:18` (same `Objects`/`Puts`/`PutAsync`/`GetAsync`, no `Fail`). The Zalo copy is the Messenger copy minus `Fail`.
- Verified: `ScriptedHandler : HttpMessageHandler` is defined three times: `tests/satellites/Nx.Connector.Messenger.Tests/FakeMedia.cs:45` (`Requested`, `Requests`), `tests/satellites/Nx.Connector.Zalo.Tests/FakeMedia.cs:38` (`Requested` under a lock, `MaxInFlight`, `Delay`, no `Requests`), `tests/satellites/Nx.Satellites.Http.Tests/TestHandlers.cs:16` (identical to Messenger's). Same `Route(url, Func<HttpResponseMessage>)` API in all three.
- Verified: `HangingHandler` ("never answers until cancelled") is defined twice: `Messenger.Tests/FakeMedia.cs:69` and `Satellites.Http.Tests/TestHandlers.cs:40`, identical bodies.
- Verified: `MediaBytes` (`Jpeg` array plus `Ok`, `Status`, `Redirect` helpers) is defined in `Messenger.Tests/FakeMedia.cs:78`, `Zalo.Tests/FakeMedia.cs:89` and `Http.Tests/TestHandlers.cs:49`; the `Jpeg` literal is byte-identical in all three (`FakeMedia.cs:80`, `FakeMedia.cs:93`, `TestHandlers.cs:51`).
- Verified: consumers (files that mention these names): Messenger `MessengerInboundMediaProcessorTests.cs`, `MessengerMediaRehosterTests.cs`; Zalo `ZaloMediaGuardTests.cs`, `ZaloMediaKindTests.cs`, `ZaloMediaPipelineTests.cs`, `ZaloMediaSnifferSelectionTests.cs`, `ZaloOutboundPartsTests.cs`, `ZaloOutboundSenderTests.cs`, `ZaloOutboundTimeoutTests.cs`; Http `GuardedMediaDownloaderTests.cs`.
- Verified: shared-support precedent: `tests/server/Nx.Server.TestDoubles/Nx.Server.TestDoubles.csproj` is `IsTestProject=false`, `IsPackable=false`, referenced via `<ProjectReference Include="..\..\server\Nx.Server.TestDoubles\Nx.Server.TestDoubles.csproj" />` (`Messenger.Tests` csproj line 22) and listed in `tests/Nx.Tests.slnx:54`. It cannot host these: it references `Nx.Infrastructure`/chat contracts and is a server-side library, while `Nx.Satellites.Http.Tests` references only `satellites/Nx.Satellites.Http` and must not gain the whole server graph. Hence a separate `tests/satellites/Nx.Satellites.TestDoubles` project is justified (it references only `satellites/Nx.Satellites.Media`, for `IMediaBlobStore` and `MediaStorageException`).
- Verified: **not real duplicates, leave alone:** `TestData.cs` (Messenger vs Zalo: different content, only the class name matches), `Zalo.Tests/PostgresFixture.cs` (the only `PostgreSqlBuilder` in `tests/satellites`), `Nx.FCM.Tests/TestSupport.cs:24` `FakeHandler` (records a `CapturedRequest`, different API), `Media.Tests/MediaTestBytes.cs` (a PNG; no copy elsewhere). `tests/satellites/Nx.Sidecar.Tests` has no copy of the fakes above. No duplicated environment-variable helpers exist in `tests/satellites` (`git grep -n "SetEnvironmentVariable\|GetEnvironmentVariable" origin/master -- tests/satellites` returns nothing; connector options tests use an injected lookup function).

### 3. Timing-based waits in satellite tests

`git grep -n "Task.Delay\|WaitAsync(\|Thread.Sleep" origin/master -- tests/satellites` was classified. Verified timing-based waits that decide an outcome by elapsed time:
- `tests/satellites/Nx.Connector.Zalo.Tests/ZaloMediaPipelineTests.cs:210-218` `WaitUntilAsync` polls up to 200 times with `Task.Delay(25)`; its only caller is line 203 (waiting until the substituted `IContactAvatarStore.GetContactAvatarStateAsync` has been called twice, i.e. both enqueued peers were processed).
- `tests/satellites/Nx.FCM.Tests/PushWorkerResilienceTests.cs:197-203` `WaitUntilAsync` polls with `Task.Delay(10, ct)`; callers at lines 72 (`store.NoDevice.Count == 1`) and 98 (`store.ClaimedOrganizations.Count >= 4`).
- `tests/satellites/Nx.FCM.Tests/PushWorkerResilienceTests.cs:163` races `run` against `Task.Delay(TimeSpan.FromSeconds(5), cts.Token)` with `Task.WhenAny`, then asserts `Assert.Same(run, finished)`.
- Verified **bounded signal waits, acceptable, leave and list in the PR body**: `s_wait`/`TimeSpan.FromSeconds(10)` `WaitAsync` on a `TaskCompletionSource` or a task that is completed by the code under test (`ZaloConnectorConcurrencyTests.cs`, `ZaloOutboundTimeoutTests.cs:87-208`, `ZaloOutboundDeadlineMappingTests.cs`, `ZaloRuntimeRegistryTests.cs`, `ZaloAccountRuntimeTests.cs:146`, `Runtime.Tests/AccountPassPumpTests.cs`, `Runtime.Tests/PeriodicSweepTests.cs:38,40`, `Messenger.Tests/*Outbound*Tests.cs:200,205`): the wait ends on the signal and the timeout is only a hang guard. `Task.Delay(Timeout.Infinite|InfiniteTimeSpan, ct)` is a "hang until cancelled" stand-in, not a wait. `Zalo.Tests/FakeMedia.cs:77` `ScriptedHandler.Delay` is an opt-in pause used to force overlap. `Media.Tests/S3MediaBlobStoreIntegrationTests.cs:49` and `Sidecar.Tests/AwsS3ObjectUrlPresignerS3CompatTests.cs:196` are 1 s readiness retries against a real SeaweedFS container (no in-process signal exists; Docker only).

## Tasks

### Task 1: delete the dead recall enqueue and mark-recalled-by-id plumbing

1. `IMessageActionStore.cs`: remove `EnqueueRecallAsync`; change the interface summary from "queued recall and reaction actions" to "queued reaction actions and their connector dispatch" and the `GetActionDispatchAsync`/`CompleteActionJobAsync` summaries from "recall or react job" to "reaction job". Do not change their signatures.
2. `IMessageStateStore.cs`: remove `MarkRecalledAsync` (keep `MarkRecalledByProviderIdAsync`, `SetReactionAsync`, `SetReactionByProviderIdAsync`).
3. `PostgresMessageActionStore.cs`: remove `EnqueueRecallAsync`, the `MessageInConversationSql` constant, `MessageInConversationAsync` and the now-unused `Add(NpgsqlCommand, object?)` overload (keep the `NpgsqlBatchCommand` overload); update the class summary; drop `using` lines that become unused (warnings are errors).
4. `PostgresMessageStateStore.cs`: remove `MarkRecalledAsync`; update the summary comment.
5. `OmnichannelSql.cs`: remove `InsertRecallJob` and `MarkRecalled`; adjust the comment at line 625-627 to "quote, reaction". Keep `GetActionDispatch`, `CompleteActionJob`, reclaim SQL and `MarkRecalledByProviderId` untouched (they still name `OutboundJobKindRecall`, so leftover rows stay handled).
6. `OutboundActionDispatch.cs`: update the doc comments at lines 26 and 36-37 ("recall or react" becomes "react"; the `Created` doc no longer mentions a live recall).
7. `InMemoryOmnichannelStore.cs`: remove `EnqueueRecallAsync` (805) and `MarkRecalledAsync` (774). Simplify the private `EnqueueAction` (about line 1230): drop the `OutboundJobKind kind` parameter (always `React`), the `allowed` recall/outbound check (keep the "not an internal note" check and its `check_violation` exception) and the recall idempotency branch; update the one caller `EnqueueReactionAsync`. Keep `MarkRecalledByProviderIdAsync` (throws `NotSupportedException`, still on the interface).
8. Tests, in `tests/server/Nx.Application.Tests`:
   - `OmnichannelMessageActionStoreIntegrationTests.cs`: in `RecallOrReactJobOnANote_FailsAtTheDatabaseLevel` (line 66) delete only the `EnqueueRecallAsync` assertion at line 78 (the raw `InsertJobAsync` loop over kinds 2 and 3 stays: it proves the database guard); delete `Recall_IsIdempotent_DispatchesTargetIds_AndMarksRecalledOnce` (156-186) after moving its still-relevant assertions into the existing reaction test if one does not already assert them: `GetActionDispatchAsync` returns `Kind == OutboundJobKind.React`, `ProviderMessageId == "prov-out-1"`, `ProviderCliMessageId == "cli-out-1"`, `MessageId == reply.MessageId`, and the send-job lookup (`AppendOutboundMessageAsync` returns `sendJob.Id`) is unaffected by the reaction job; delete `FailedRecallJob_NeverMarksTheTargetMessageFailed` (about 190-205) after converting it to `FailedReactionJob_NeverMarksTheTargetMessageFailed` (use `EnqueueReactionAsync(..., Reaction.Heart, ...)`, same assertions) unless an equivalent reaction test already exists (`git grep -n "FailedReaction" tests/server/Nx.Application.Tests`).
   - `OmnichannelClaimRecoveryStoreIntegrationTests.cs`: rename `StaleStartedRecallAndReaction_AreRequeued_NotFailed` (line 115) to `StaleStartedReaction_IsRequeued_NotFailed`; remove the `recall` job (line 119), claim count becomes 1, and keep every assertion about the reaction job (requeued with the same `Requeued` count semantics; recompute expected counts by reading the rest of the test).
   - `OmnichannelDeferredSessionAdoptionIntegrationTests.cs`: delete `MarkRecalled_DeferredStore_SavesOneRoundTripVersusOpenAsync` (173-185) and `MarkRecalled_OtherOrganization_ReturnsFalse` (311-312). The same two properties stay covered for the kept store method by the existing `MarkRecalledByProviderId`/reaction tests; if no existing deferred-adoption test covers `MarkRecalledByProviderIdAsync`'s organization isolation, add `MarkRecalledByProviderId_OtherOrganization_ReturnsFalse` calling `_stores.MessageStates.MarkRecalledByProviderIdAsync(_organizationB, <seeded account>, <seeded thread id>, <seeded provider message id>, DateTimeOffset.UtcNow)` and asserting `false` (read the fixture seeding in that file for the real ids).
   - `OmnichannelMessageActionStoreIntegrationTests.cs` lines 250-253 (`MarkRecalledByProviderIdAsync`) stay unchanged.
9. `tests/satellites/Nx.Connector.Zalo.Tests/ZaloMessageActionTests.cs`: line 103 `_states.DidNotReceiveWithAnyArgs().MarkRecalledAsync(...)` becomes `_states.DidNotReceiveWithAnyArgs().SetReactionAsync(default, default, default, default, default)` (the leftover recall job must change no message state); update the class summary at line 26 to "Quote, reaction and seen reach the matching Zalo.Net calls".
10. Prove deadness before and after with `git grep` (see Definition of done).

### Task 2: one shared satellite test-doubles project

1. Create `tests/satellites/Nx.Satellites.TestDoubles/Nx.Satellites.TestDoubles.csproj` modelled on `tests/server/Nx.Server.TestDoubles/Nx.Server.TestDoubles.csproj`: `IsTestProject=false`, `IsPackable=false`, one `ProjectReference` to `..\..\..\satellites\Nx.Satellites.Media\Nx.Satellites.Media.csproj`, no `PackageReference` (central package management; `Directory.Build.props` already applies). Namespace `Nx.Satellites.TestDoubles`; files carry the 2-line PPN Systems Apache-2.0 header; types are `public sealed` (the project is a separate assembly, so `internal` would not be visible).
2. `FakeBlobStore.cs`: the Messenger version (with `public bool Fail { get; set; }`).
3. `ScriptedHandler.cs`: the union: `Route`, `Requested` (appended under `lock`), `Requests` (`List<HttpRequestMessage>`, appended under the same lock), `MaxInFlight`, `Delay` (the Zalo in-flight/Delay logic is the base; add the `Requests` recording).
4. `HangingHandler.cs`: the existing body (`await Task.Delay(Timeout.Infinite, cancellationToken)`).
5. `MediaBytes.cs`: `Jpeg`, `Ok`, `Status`, `Redirect` exactly as in `Http.Tests/TestHandlers.cs:49-67`. Keep `#pragma warning disable CA2000` with the existing justification where the originals had it.
6. Delete `tests/satellites/Nx.Connector.Messenger.Tests/FakeMedia.cs`, `tests/satellites/Nx.Connector.Zalo.Tests/FakeMedia.cs`, `tests/satellites/Nx.Satellites.Http.Tests/TestHandlers.cs`.
7. Add `<ProjectReference Include="..\Nx.Satellites.TestDoubles\Nx.Satellites.TestDoubles.csproj" />` to the three test csproj files (`Messenger.Tests`, `Zalo.Tests`, `Http.Tests`). Add `using Nx.Satellites.TestDoubles;` to each consumer file listed in Findings 2 (10 files), keeping using order per `.editorconfig`.
8. Add `<Project Path="satellites/Nx.Satellites.TestDoubles/Nx.Satellites.TestDoubles.csproj" />` to the `/tests/satellites/` folder of `tests/Nx.Tests.slnx` (next to the other satellite test projects). Do not edit `Nx.sln` (production only).
9. Update the three layout lines (`AGENTS.md:39`, `.agents/skills/testing/SKILL.md:44`, `.agents/skills/csharp-aot/reference/build-and-packages.md:18`) by inserting `satellites/Nx.Satellites.TestDoubles` (shared fakes, not a test project) beside `server/Nx.Server.TestDoubles` wording. Change nothing else in those files.
10. If a consumer test relied on a member only one copy had (`Fail`, `MaxInFlight`, `Delay`, `Requests`), the union covers it; if it relied on something else, stop and report a blocker rather than adding ad-hoc members.

### Task 3: replace polling and timer races with deterministic signals

1. `ZaloMediaPipelineTests.cs`: delete `WaitUntilAsync` (210-218). In the test containing line 203, create `TaskCompletionSource bothSeen = new(TaskCreationOptions.RunContinuationsAsynchronously)` and an `int seen`; give the two `_avatars.GetContactAvatarStateAsync(...)` substitutes (peer-1 throwing `FakeDbException`, peer-2 returning the state) a `.AndDoes`/`Returns(call => ...)` callback that does `if (Interlocked.Increment(ref seen) == 2) bothSeen.TrySetResult();` before throwing or returning; then `await bothSeen.Task.WaitAsync(TimeSpan.FromSeconds(10))` (hang guard only, the same pattern the other Zalo tests use), then keep the existing `Assert.False(worker.IsCompleted)` and shutdown. For the throwing substitute use `Returns<Task<ContactAvatarState?>>(_ => { signal(); throw new FakeDbException(); })`.
2. `PushWorkerResilienceTests.cs`: replace both `WaitUntilAsync` uses (lines 72, 98) and delete the helper (197-203). `FakePushStore` lives in `tests/satellites/Nx.FCM.Tests/TestSupport.cs`; do **not** add members there unless unavoidable (198 edits that file; see decision block). Instead wrap the store in the test: create a `TaskCompletionSource` completed by a subclass or by the `ClaimFault`/`ClaimScript` seam already on `FakePushStore`; if `FakePushStore` exposes neither a hook nor a virtual method, add one `public Action? OnChanged { get; set; }` invoked after each recorded `NoDevice`/`ClaimedOrganizations` add, with the smallest possible edit to `TestSupport.cs` (add `tests/satellites/Nx.FCM.Tests/TestSupport.cs` to the PR's touched files, keep 198's `DueAt` removal on conflict). Test 1 awaits a TCS completed when `NoDevice.Count == 1`; test 2 awaits a TCS completed when `ClaimedOrganizations.Count >= 4`; both `WaitAsync(TimeSpan.FromSeconds(10))` as hang guards only (the existing `cts` already is a 10 s guard: `await tcs.Task.WaitAsync(cts.Token)` is equivalent and preferred).
3. `PushWorkerResilienceTests.RunAsync_ListenerEndsUnexpectedly_StopsOtherComponentsAndThrows` (160-168): remove the `Task.WhenAny(run, Task.Delay(5 s))` race and the `Assert.Same`; the listener returns immediately so `run` faults on its own: `_ = await Assert.ThrowsAsync<InvalidOperationException>(() => run.WaitAsync(cts.Token));` (the existing 10 s `cts` stays as the hang guard).
4. List in the PR body every wait left unchanged and why (the bounded signal waits and S3 readiness retries named in Findings 3). Do not touch them.

## Constraints

- Skills: `do-not-do`, `csharp-aot`, `omnichannel`, `testing`, `review-gates`. 2-line PPN Systems Apache-2.0 header on every new file, explicit types (no `var`), `this.` on instance members, no `Nx`/`Nalix`/`Avalonia` type prefix, never abbreviate "Organization" as "Org", Native AOT-safe production code (no reflection, no EF Core, hand-written SQL), `-warnaserror` clean.
- Wrong fix 1: also deleting `OutboundJobKind.Recall`, `SqlEnumValues.OutboundJobKindRecall`, `ux_omni_outbound_job_recall` or `MarkRecalledByProviderIdAsync`. They are still read (leftover jobs, customer undo) or require a baseline migration edit; out of scope.
- Wrong fix 2: putting the satellite fakes into `tests/server/Nx.Server.TestDoubles` (drags the server graph into `Nx.Satellites.Http.Tests`) or making them `internal` in a shared project (not visible across assemblies, would need `InternalsVisibleTo`).
- Wrong fix 3: raising the `s_wait`/10 s guards, replacing `Task.Delay(25)` with a longer delay, adding `[Fact(Skip=...)]`, or deleting a test's assertions together with the dead call. When deleting a recall test, keep the reaction/dispatch coverage it carried (Task 1 step 8).
- Do not duplicate the removed types back into any test project; do not add `InternalsVisibleTo`.
- Stay strictly inside `Declared paths`; any other required edit is a blocker issue, not an ad-hoc change. Do not declare or edit `tests/server/Nx.Server.TestDoubles/InMemoryChatStore*.cs`.

## Definition of done

- [ ] `git grep -n "EnqueueRecallAsync\|InsertRecallJob\|MessageInConversationSql\|MessageInConversationAsync" -- server satellites tests` prints nothing.
- [ ] `git grep -n "MarkRecalledAsync\|OmnichannelSql.MarkRecalled\b" -- server satellites tests` prints nothing, while `git grep -c "MarkRecalledByProviderIdAsync" -- server tests` still shows hits in `ZaloInboundHandler.cs`, `PostgresMessageStateStore.cs`, `IMessageStateStore.cs`, `OmnichannelMessageActionStoreIntegrationTests.cs`, `InboundEventProcessorTests.cs`, `InMemoryOmnichannelStore.cs`.
- [ ] `git grep -n -i "typing" -- tests/satellites/Nx.Connector.Zalo.Tests` prints nothing.
- [ ] `ZaloMessageActionTests.RecallJob_IsFailedPermanently_WithoutCallingZalo` still passes and now asserts `SetReactionAsync` was not called; `ActionDispatch.Kind` for a stored reaction job is asserted `OutboundJobKind.React` in the Postgres store test (Docker: left to CI, built locally).
- [ ] `git grep -n "class FakeBlobStore\|class ScriptedHandler\|class HangingHandler\|class MediaBytes" -- tests` prints exactly four lines, all under `tests/satellites/Nx.Satellites.TestDoubles/`.
- [ ] `tests/satellites/Nx.Connector.Messenger.Tests/FakeMedia.cs`, `tests/satellites/Nx.Connector.Zalo.Tests/FakeMedia.cs` and `tests/satellites/Nx.Satellites.Http.Tests/TestHandlers.cs` no longer exist; `tests/Nx.Tests.slnx` lists `satellites/Nx.Satellites.TestDoubles/Nx.Satellites.TestDoubles.csproj` once.
- [ ] `git grep -n "Task.Delay(25)\|Task.Delay(10, ct)\|Task.Delay(TimeSpan.FromSeconds(5), cts.Token)\|WaitUntilAsync" -- tests/satellites` prints nothing.
- [ ] `ZaloMediaPipelineTests` (the avatar-refresher test containing the old line 203) and `PushWorkerResilienceTests.Consumer_ClaimFaultsWithOperationCanceled_NextOrganizationStillProcessed`, `Consumer_FullBatchOrganization_YieldsToOtherOrganizationBetweenBatches`, `RunAsync_ListenerEndsUnexpectedly_StopsOtherComponentsAndThrows` pass 20 consecutive runs each (`dotnet test ... --filter` repeated 20 times), none skipped.
- [ ] All build and test commands below exit `0` with `0 Warning(s), 0 Error(s)`; Docker-dependent tests are reported as not run locally.

## Verification

```pwsh
# Run sequentially, never in parallel, target .csproj directly, -c Release:
dotnet build tests/satellites/Nx.Satellites.TestDoubles/Nx.Satellites.TestDoubles.csproj -c Release
dotnet build server/Nx.Infrastructure/Nx.Infrastructure.csproj -c Release
dotnet build tests/server/Nx.Server.TestDoubles/Nx.Server.TestDoubles.csproj -c Release
dotnet build tests/server/Nx.Application.Tests/Nx.Application.Tests.csproj -c Release
dotnet test tests/satellites/Nx.Satellites.Http.Tests/Nx.Satellites.Http.Tests.csproj -c Release --verbosity minimal
dotnet test tests/satellites/Nx.Connector.Messenger.Tests/Nx.Connector.Messenger.Tests.csproj -c Release --verbosity minimal
dotnet test tests/satellites/Nx.Connector.Zalo.Tests/Nx.Connector.Zalo.Tests.csproj -c Release --verbosity minimal --filter "FullyQualifiedName!~Integration"
dotnet test tests/satellites/Nx.FCM.Tests/Nx.FCM.Tests.csproj -c Release --verbosity minimal
dotnet test tests/satellites/Nx.Satellites.Runtime.Tests/Nx.Satellites.Runtime.Tests.csproj -c Release --verbosity minimal
dotnet test tests/server/Nx.Application.Tests/Nx.Application.Tests.csproj -c Release --verbosity minimal --filter "FullyQualifiedName~OmnichannelMessageActionServiceTests"
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
```

(No Docker locally: Testcontainers-based classes in `Nx.Application.Tests`, `Zalo.Tests` and `Media.Tests` run in CI; state this in the PR body. Never run `Nx.sln`.)

## Out of scope

- Removing `OutboundJobKind.Recall`, `ux_omni_outbound_job_recall`, `omni_message.recalled_at`, `MarkRecalledByProviderIdAsync`, `ZaloInboundPayload.KindRecall`, `IsRecalled` on `ChannelMessageWire`, or any SQL migration/baseline/schema-snapshot change (follow-up, needs its own migration prompt).
- All chat recall/typing code (`RecallMessage`, `SetTyping`, `RoomPresenceService`, `IRoomPresenceNotifier`): chat is owned by prompt 198.
- The bounded `WaitAsync(s_wait)` hang guards, `Task.Delay(Timeout.Infinite)` stand-ins, `ScriptedHandler.Delay`, and the SeaweedFS readiness retries (Findings 3).
- `Zalo.Tests/PostgresFixture.cs`, both `TestData.cs` files, `FCM.Tests` `FakeHandler`, `Media.Tests/MediaTestBytes.cs` (not real duplicates).
- Identity (197) and chat (198) files, `wasm/`, `ui/`, `app/`, `client/`, `Nx.sln`, deploy and CI files.
