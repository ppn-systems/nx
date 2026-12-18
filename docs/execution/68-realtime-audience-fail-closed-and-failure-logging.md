# 68 — Realtime: fail closed when no audience resolver is configured, log (throttled, ids only) every swallowed push failure, and isolate per-connection failures

> **Type:** fix
> **Scope:** `server/realtime`: `server/Nx.Handlers/Realtime` plus the central `server/Nx.Handlers/Internal/Logging.cs`, one line of `server/Nx.Host/Startup.cs`, Host tests under `tests/server/Nx.Host.Tests/Realtime`, one mechanical edit to one Host WebSocket integration test, and the architecture caps test. Follow-up to prompt 66 (PR #102). No wire, SQL, contract or public-facade change.
> **Depends on:** 66 (merged as PR #102). `origin/master` tip read: `8197c26`.
> **Sequencing with prompts running in parallel:** prompt 67 is `ui/` only (`refactor/67-split-workspace-viewmodel-step-2`); no shared path. Before the final push run `git fetch origin master && git merge origin/master` and re-run `Verification`.
> **Branch:** `fix/68-realtime-audience-fail-closed-and-failure-logging`
> **Declared paths:**
> - `server/Nx.Handlers/Internal/Logging.cs` (add three `[LoggerMessage]` members, EventIds `1101`–`1103`)
> - `server/Nx.Handlers/Realtime/RealtimeFailureLog.cs` (new; throttled failure reporter + `RealtimeOperation` enum)
> - `server/Nx.Handlers/Realtime/ManagersOnlyAudienceResolver.cs` (new; fail-closed stand-in resolver)
> - `server/Nx.Handlers/Realtime/ConversationAudienceFanOut.cs`
> - `server/Nx.Handlers/Realtime/OmnichannelRealtimeNotifier.cs`
> - `server/Nx.Handlers/Realtime/ChatRealtimeNotifier.cs`
> - `server/Nx.Handlers/Realtime/RoomTimelineDispatch.cs`
> - `server/Nx.Handlers/Realtime/SessionRealtimeControl.cs`
> - `server/Nx.Handlers/Realtime/RealtimeCollaborators.cs`
> - `server/Nx.Host/Startup.cs` (line 71 only)
> - `tests/server/Nx.Host.Tests/Realtime/**` (new tests, a recording logger, an "everyone" resolver double; small additions to `RealtimeTestKit.cs`)
> - `tests/server/Nx.Host.Tests/OmnichannelWebSocketIntegrationTests.cs` (mechanical: pass `omniAudienceResolver:` at the `Startup.BuildHost` call, ~line 683–709)
> - `tests/architecture/Nx.Architecture.Tests/RealtimeStructureTests.cs` (cap values only)
> - `docs/execution/68-realtime-audience-fail-closed-and-failure-logging.md`
>
> **Not edited (verify with `git diff --stat`):** `RealtimePublisher.cs` (facade, public constructor unchanged), `ConnectionGroupMembership.cs`, `RealtimeGroupNames.cs`, `RoomSerialDispatcher.cs`, `Program.cs`, `HostRuntime.cs`, every `Nx.Abstractions`/`Nx.Application` file, every contract, `Directory.Packages.props`, every `.csproj`.

## Context

Prompt 66 split `RealtimePublisher` into collaborators and deliberately preserved two behaviours that the reviewer flagged for follow-up. First, `ConversationAudienceFanOut.ResolveAudienceAsync` returns `Audience.Everyone` when no `IAudienceResolver` was composed, while a resolver that throws narrows to `AssignedOnly` with no assignees (managers only). The two cases disagree on fail-open versus fail-closed. Second, the realtime types have no logger, so every failed push (about 17 swallow sites) is silent, and a connection that keeps failing is invisible to operators. While verifying both, a third defect surfaced: `FanOutAsync` does not isolate failures per connection, so one dead assignee connection stops delivery to the remaining assignees. This prompt fixes the three together because they all live in the same six files and the logging design is what makes the isolation observable. Tenancy (`organization_id` in every group name), best-effort delivery and "clients converge through the sync operations" stay exactly as they are (`AGENTS.md` locked decisions; `omnichannel`, `chat-domain`, `nalix-core`, `csharp-aot` skills).

## Findings

All facts read from `origin/master` at `8197c26` (contains the squash-merge of PR #102; all eight `Realtime/` files exist).

### Item 1 — resolver optionality

- Verified: the resolver is optional at every layer: `IAudienceResolver? omniAudienceResolver = null` in `server/Nx.Host/Startup.cs:47`, passed at `Startup.cs:71` (`new(connectionHub, connectionHub, groupStore, registry, omniAudienceResolver)`) into `RealtimePublisher(..., IAudienceResolver? audienceResolver = null)` (`RealtimePublisher.cs:39`) → `RealtimeCollaborators.Create(..., IAudienceResolver? audienceResolver)` (`RealtimeCollaborators.cs:27`, forwarded at `:35`) → `ConversationAudienceFanOut(..., IAudienceResolver? audienceResolver)` (`ConversationAudienceFanOut.cs:25,31`).
- Verified: the null path is `ConversationAudienceFanOut.cs:44-47` (`return Audience.Everyone;`). The throw path is `:51-58` (`new Audience(VisibilityMode.AssignedOnly, [])`, comment "Fail closed"). Cancellation propagates (`:55` filter), and is then swallowed by the caller's catch (`OmnichannelRealtimeNotifier.cs:66`, `:90`, `:275`, `:314`).
- Verified: **production always supplies a resolver whenever omnichannel is composed.** `server/Nx.Host/Program.cs:126` builds `AudienceResolver omniAudienceResolver = OmnichannelComposition.CreateAudienceResolver(...)` (`server/Nx.Host/Composition/OmnichannelComposition.cs:214-218`, returns `new AudienceResolver(stores.Conversations, routing.Settings)`), and `Program.cs:217` passes `omniAudienceResolver: omniAudienceResolver` to `Startup.BuildHost` (call at `Program.cs:161`). The only other production `BuildHost` call is `Program.cs:85` (no PostgreSQL connection string, developer host): it passes no factories, so `Startup.cs:196-219` registers no omnichannel handlers and nothing publishes omnichannel events. The inbound worker takes `runtime.RealtimePublisher as IOmnichannelRealtimeNotifier` at `Program.cs:255`, inside the PostgreSQL branch that has the resolver. **Production is not affected today**: the null path is unreachable there.
- Verified: what "Everyone" means: `Audience.Everyone = new(VisibilityMode.All, [])` (`server/Nx.Domain/Omnichannel/Routing/RoutingRecords.cs:130-133`). `FanOutAsync` (`ConversationAudienceFanOut.cs:65-73`) treats `All` as "multicast to `RealtimeGroupNames.Omnichannel(organizationId)`" = `"omni:" + organizationId`(`RealtimeGroupNames.cs:13-14`). Connections join that group only if the authenticated principal holds `Permissions.OmnichannelConversationRead` (`ConnectionGroupMembership.cs:49-53`, kept in sync at `:135-142`). So Everyone = every connection of **that organization** that holds omnichannel read; tenant scoping already holds because the organization id is in the group name. The existing test `OmnichannelRealtimeNotifierTests` (cross-org reader at `:127-128`) already proves the other organization receives nothing.
- Verified: visibility modes are real, not hypothetical: `RoutingSettings.Visibility` defaults to `All` (`RoutingRecords.cs:29`) but an organization can set `AssignedOnly` or `AssignedAndUnassigned` (`OmnichannelRoutingWebSocketIntegrationTests.cs:270,355`); `VisibilityPolicy.CanSee` (`server/Nx.Domain/Omnichannel/Routing/VisibilityPolicy.cs:17-33`) restricts non-managers in those modes; `AudienceResolver.ResolveAsync` returns `new Audience(settings.Visibility, conversation.AssigneeMemberIds)` (`server/Nx.Application/Omnichannel/Routing/AudienceResolver.cs:44`).
- Verified: tests/hosts that rely on the null path:
  - `tests/server/Nx.Host.Tests/Realtime/ConversationAudienceFanOutTests.cs:26-27` (helper), `:30-35` (`ResolveAudience_NoResolver_ReturnsEveryone`), `:67` and `:89` (`this.Create(null)`).
  - `tests/server/Nx.Host.Tests/Realtime/OmnichannelRealtimeNotifierTests.cs:24` (`new ConversationAudienceFanOut(_kit.Broadcaster, _kit.Groups, _kit.Registry, null)`). That file's tests at `:41`, `:62`, `:77`, `:94`, `:113` (empty conversation list = managers only), `:130` do not depend on the resolver result.
  - `tests/server/Nx.Host.Tests/Realtime/RealtimePublisherFacadeTests.cs:20` (`new(_kit.Hub, _kit.Broadcaster, _kit.Groups, _kit.Registry)`): no audience assertion; unaffected.
  - `tests/server/Nx.Host.Tests/OmnichannelWebSocketIntegrationTests.cs` class `OmnichannelHandlersWebSocketTests`: `Startup.BuildHost` at `:683` has `omnichannelFactory:` and **no** `omniAudienceResolver:`; `InboundMessage_IsPushedToConversationReadersOfThatOrganizationOnly` (`:787-835`) expects the `omni-agent` member (`:657`, a reader without `assign`, see the forbidden `SetConversationAssignees` at `:1018`) to receive `ChannelMessageEvent` and `ConversationChangedEvent` through the null path. With a fail-closed default this test would stop receiving; it is the one mechanical integration-test change.
  - `OmnichannelRoutingWebSocketIntegrationTests.cs:141,176` passes a real `AudienceResolver`; unaffected. `OmnichannelTagsWebSocketIntegrationTests.cs:115-160` composes omnichannel without a resolver but has no `Subscribe<...>` of audience-filtered events (grep: none); it must still pass unmodified.
- Verified decision: the owner's access model is "whoever holds omnichannel permission sees everything; no per-account restriction", which is exactly what `VisibilityMode.All` encodes, so Everyone-with-permission is correct **when the organization's setting is `All` and the resolver says so**. It is wrong as an *absence* default, because an absent resolver cannot know the organization's visibility mode and would show previews to agents outside `AssignedOnly`/`AssignedAndUnassigned`. That makes the null path a latent fail-open, inconsistent with the resolver-throws branch two lines below it. It is latent only (production always composes the resolver), so the fix must be small and must not change any composed behaviour.
- Verified (out of scope, flag only): `AudienceResolver.cs:36-39` returns `Audience.Everyone` when the conversation no longer exists (documented at `IAudienceResolver.cs:15`). Leave as is.

### Item 2 — silent failures

- Verified: no realtime type holds an `ILogger`. `server/Nx.Handlers/Realtime/*` contains no `ILogger`; every `catch` is `catch (Exception ex) when (ex is not OutOfMemoryException)` with only a comment. Consequently **`OperationCanceledException` is also swallowed** today (it is not excluded by the filter) and must keep being swallowed, but never reported as a failure.
- Verified swallow sites (all best-effort, `CA1031` suppressed with a `Justification`; swallowing is right because delivery is a hint and clients converge through the named sync operation, and a push failure after a committed write must not fail the caller):

  | # | File:line | Operation | Swallowed | Converges via |
  |---|---|---|---|---|
  | 1 | `ChatRealtimeNotifier.cs:86` | `PublishRoomListChangedAsync` (multicast `m:` group) | broadcaster/packet failure | `SyncRooms` |
  | 2 | `ChatRealtimeNotifier.cs:129` | `PublishConversationLabelsChangedAsync` (per connection, loop continues) | one connection send | `SyncConversationLabels` |
  | 3 | `ChatRealtimeNotifier.cs:158` | `PublishContactsChangedAsync` (multicast) | broadcaster/packet failure | `SyncContacts` |
  | 4 | `RoomTimelineDispatch.cs:92` | `DispatchRoomTimelineAsync` (multicast `r:` group; token is `CancellationToken.None`) | broadcaster failure, so `RoomSerialDispatcher.cs:63` never sees it | `SyncRoom` |
  | 5 | `SessionRealtimeControl.cs:91` | `NotifyMemberPermissionsChangedAsync` (per connection: group sync + send, loop continues) | one connection | next request is re-checked against the updated principal |
  | 6 | `SessionRealtimeControl.cs:125` | `NotifyAndDisconnectAsync` (per connection; `Disconnect("session revoked")` at `:130` still runs) | `SessionRevoked` send | the connection is closed anyway |
  | 7 | `OmnichannelRealtimeNotifier.cs:66` | `PublishChannelMessageAsync` (resolve + fan-out) | resolver cancel, wire mapping, fan-out | `SyncConversation` |
  | 8 | `:90` | `PublishConversationChangedAsync` | same | `SyncConversations` |
  | 9 | `:113` | `PublishRoutingSettingsChangedAsync` | multicast | `GetRoutingSettings` |
  | 10 | `:136` | `PublishAgentAvailabilityChangedAsync` | multicast | `ListAgentAvailability` |
  | 11 | `:175` | `PublishChannelAccountStatusChangedAsync` (two multicasts; the second, manager-only, is skipped if the first throws) | multicast | `ListChannelAccounts` |
  | 12 | `:215` | `PublishZaloQrLoginUpdatedAsync` (per connection, loop continues) | one connection | requester restarts the login |
  | 13 | `:241` | `PublishTagsChangedAsync` | multicast | `ListTags` |
  | 14 | `:275` | `PublishConversationTagsChangedAsync` | resolve + fan-out | `SyncConversations` |
  | 15 | `:314` | `PublishChannelContactChangedAsync` | resolve + fan-out | `GetContact`, `SyncConversations` |
  | 16 | `:357` | `PublishQuickRepliesChangedAsync` (organization multicast, or personal per-connection loop) | multicast / send | `ListQuickReplies` |
  | 17 | `ConversationAudienceFanOut.cs:55-58` | `ResolveAudienceAsync` resolver failure, narrows to managers-only | resolver exception | `SyncConversations` |

  `ConnectionGroupMembership.cs` has no `catch` (failures propagate to the caller by design) and `RoomSerialDispatcher.cs:63` only forwards the exception to the caller's `TaskCompletionSource`; neither is a swallow site and neither is edited.
- Verified: **one failing connection is not fully isolated today.** Per-connection `try/catch` exists in sites 2, 5, 6, 12 (the loop continues). It is missing in two places: (a) `ConversationAudienceFanOut.cs:95` (`await connection.SendAsync(packet, true, ct)` inside the assignee loop `:79-97`) and the manager multicast at `:75-77` are unguarded, so one dead assignee connection (or a failing manager multicast) throws out of `FanOutAsync` and every remaining assignee is skipped; (b) `OmnichannelRealtimeNotifier.cs:349-355` (personal quick replies loop) has a single `try` around the whole loop, so one failing connection skips the owner's remaining connections. No test covers either (`git grep -n "Throw\|Fails\|Failure" -- tests/server/Nx.Host.Tests/Realtime` finds only `ChatRealtimeNotifierTests.cs:142`, `PublishRoomListChanged_BroadcasterThrows_IsSwallowed`, and `RealtimeTestKit.cs:108,157`, `RecordingBroadcaster.ThrowOnMulticast`).
- Verified: logging conventions. `[LoggerMessage]` may live **only** in `<Project>/Internal/Logging.cs` as `internal static partial class Logging` with explicit, globally unique EventIds (`tests/architecture/Nx.Architecture.Tests/LayerDependencyTests.cs:670-740`); `server/Nx.Handlers/Internal/Logging.cs:14-41` holds `1001`–`1004` with extension-method style `this ILogger logger`. EventIds in use across the repo: `1`–`11` (`Nx.Host/Internal/Logging.cs`), `1001`–`1004` (`Nx.Handlers`), `2001`, `2101`–`2102`, `2201`–`2233` (`Nx.Application`), `3101`–`3104` (`Nx.Host/Omnichannel`), `5100`–`5314` (satellites). **`1100`–`1199` is free** and sits under the `Nx.Handlers` `1xxx` block: use `1101`–`1103` and document the block in the `Logging.cs` header comment. `Microsoft.Extensions.Logging.Abstractions` is already referenced by `server/Nx.Handlers/Nx.Handlers.csproj`; the Host test project already references `Microsoft.Extensions.TimeProvider.Testing` (`FakeTimeProvider`) and `NSubstitute`. No package changes.
- Verified: constructor/caller map. Callers of the facade's public constructor: `Startup.cs:71` (production and every WebSocket integration test through `Startup.BuildHost`), `RealtimePublisherFacadeTests.cs:20`. `HostRuntime.cs:27,32` only holds `IRealtimePublisher` and disposes it; `Program.cs` never constructs the publisher. The facade has an `internal RealtimePublisher(RealtimeCollaborators)` constructor (`RealtimePublisher.cs:44`) and `server/Nx.Handlers/Nx.Handlers.csproj` grants `InternalsVisibleTo` to `Nx.Host`. `RealtimeStructureTests.cs:34-43` forbids the text `ILogger` and any `try`/`catch` in `RealtimePublisher.cs`, so the facade must stay logger-free.
- Verified: size caps. `RealtimeStructureTests.cs:22-32` caps are the measured size rounded up to the next ten (and to 100 for 97/99): `ConnectionGroupMembership` 164→170, `ChatRealtimeNotifier` 165→170, `RoomTimelineDispatch` 97→100, `SessionRealtimeControl` 133→140, `ConversationAudienceFanOut` 99→100, `RealtimeCollaborators` 42→50, `OmnichannelRealtimeNotifier` 362→370, facade 203→210. `RealtimeGroupNames.cs` measures **29** lines but is capped at **40** (`:29`).
- Suspected (confirm, do not assume): whether Nalix 14.4.3 `IConnectionBroadcaster.MulticastAsync` isolates a failing member connection internally (the package source is not in the repo, so the real behaviour cannot be read here). Check with the real `ConnectionHub` if a test can build one cheaply; otherwise record "multicast failure is reported as one failure for the whole group" in the PR description. This prompt does not change any `Multicast*` call.
- Suspected: `NSubstitute` `transport.When(t => t.SendAsyncCore(...)).Do(...)` (`RealtimeTestKit.cs:328-333`) can throw from the `Do` callback and the exception surfaces from `connection.SendAsync` (sync throw or faulted task). Confirm in the first failing-connection test; either way `try { await ... }` catches it.

## Tasks

### Item 1 — remove the null path (fail closed)

1. New file `server/Nx.Handlers/Realtime/ManagersOnlyAudienceResolver.cs`: `internal sealed class ManagersOnlyAudienceResolver : IAudienceResolver` with a constructor taking `RealtimeFailureLog failures`. `ResolveAsync(OrganizationId, Guid, CancellationToken)` calls `failures.ReportResolverMissing(organizationId)` (throttled, task 4) and returns `Task.FromResult(new Audience(VisibilityMode.AssignedOnly, []))`. Doc comment: "Used when no resolver is composed; the audience cannot be known, so only managers receive the push."
2. `server/Nx.Handlers/Realtime/ConversationAudienceFanOut.cs`: change the constructor and field to non-nullable `IAudienceResolver audienceResolver` with `ArgumentNullException.ThrowIfNull`; delete the `if (_audienceResolver is null) return Audience.Everyone;` block (`:44-47`); keep the throw branch (now logged, task 4) and keep `OperationCanceledException` propagating. Add a `RealtimeFailureLog` constructor parameter (task 4).
3. `server/Nx.Handlers/Realtime/RealtimeCollaborators.cs`: keep the parameter `IAudienceResolver? audienceResolver` on `Create` (so the facade's public constructor and `Startup.BuildHost`'s optional parameter stay unchanged) and resolve it once: `IAudienceResolver resolver = audienceResolver ?? new ManagersOnlyAudienceResolver(failures);`. Pass `resolver` to `ConversationAudienceFanOut`. Production behaviour is unchanged because production always passes the real `AudienceResolver` (Findings, `Program.cs:126,217`).

### Item 2 — failure logging and per-connection isolation

4. New file `server/Nx.Handlers/Realtime/RealtimeFailureLog.cs` with (a) `internal enum RealtimeOperation` with one member per row of the swallow table plus `AudienceResolution`, `AudienceFanOutManagers`, `AudienceFanOutAssignee`, `AudienceResolverMissing`; (b) `internal sealed class RealtimeFailureLog` with constructor `(ILogger logger, TimeProvider time, TimeSpan window)`, a static `RealtimeFailureLog.Disabled` (uses `NullLogger.Instance`, `TimeProvider.System`), and:
   - `void Report(RealtimeOperation operation, OrganizationId organizationId, Exception exception)`: returns immediately (no log) when `exception is OperationCanceledException` (operational shutdown is not a failure). Otherwise throttles **per operation**: the first failure in a window is logged; later failures inside the window only increment an `Interlocked` suppressed counter; the first failure after the window logs again carrying the suppressed count and resets it. Use a fixed `long[]` of last-logged timestamps and `int[]` of suppressed counts indexed by `(int)operation`, `time.GetTimestamp()` / `time.GetElapsedTime(...)`, no allocations on the suppressed path, no lock held while logging. Default window `TimeSpan.FromSeconds(30)`.
   - `void ReportAudienceResolutionFailed(OrganizationId, Guid conversationId, Exception)` (same cancel rule and throttling, key `AudienceResolution`).
   - `void ReportResolverMissing(OrganizationId)` (throttled, key `AudienceResolverMissing`).
5. `server/Nx.Handlers/Internal/Logging.cs`: add, with a header comment documenting "realtime block `1101`–`1199`":
   - `EventId = 1101`, `LogLevel.Warning`, `"Realtime push failed Operation={Operation}, OrganizationId={OrganizationId}, ExceptionType={ExceptionType}, SuppressedSinceLast={Suppressed}."` → `RealtimePushFailed(this ILogger logger, string operation, Guid organizationId, string exceptionType, int suppressed)`.
   - `EventId = 1102`, `LogLevel.Warning`, `"Realtime audience resolution failed (managers-only fallback) OrganizationId={OrganizationId}, ConversationId={ConversationId}, ExceptionType={ExceptionType}, SuppressedSinceLast={Suppressed}."` → `RealtimeAudienceResolutionFailed(...)`.
   - `EventId = 1103`, `LogLevel.Warning`, `"No audience resolver is configured; omnichannel pushes are limited to managers. OrganizationId={OrganizationId}, SuppressedSinceLast={Suppressed}."` → `RealtimeAudienceResolverMissing(...)`.
   The state carries ids, the operation name, `exception.GetType().Name` and counts **only**. Do not pass the `Exception` object (its message/stack could embed text), and never log message bodies, display names, phone numbers, labels, tag names, QR images or packet bytes. Use a `static readonly string[]` of operation names (no `Enum.ToString()` on the hot path).
6. Inject the logger **without changing the facade's public constructor**: add an optional trailing `RealtimeFailureLog? failures = null` parameter (defaulting to `RealtimeFailureLog.Disabled`) to the constructors of `ChatRealtimeNotifier`, `OmnichannelRealtimeNotifier`, `SessionRealtimeControl`, `RoomTimelineDispatch`, `ConversationAudienceFanOut` (required there, see task 2; all test call sites already pass a resolver after task 10) and add optional trailing `ILogger? logger = null, TimeProvider? time = null` to `RealtimeCollaborators.Create`, which builds one `RealtimeFailureLog` and hands it to every collaborator and to `ManagersOnlyAudienceResolver`. Existing 4-argument test constructions such as `ChatRealtimeNotifierTests.cs:21`, `SessionRealtimeControlTests.cs:22` and `RealtimePublisherFacadeTests.cs:20` therefore compile unchanged. `ChatRealtimeNotifier` forwards `failures` into its `RoomTimelineDispatch` (`ChatRealtimeNotifier.cs:44`).
7. `server/Nx.Host/Startup.cs:71` (the only production call-site edit): replace `RealtimePublisher realtimePublisher = new(connectionHub, connectionHub, groupStore, registry, omniAudienceResolver);` with `RealtimePublisher realtimePublisher = new(RealtimeCollaborators.Create(connectionHub, connectionHub, groupStore, registry, omniAudienceResolver, logger));`. `logger` is already the `ILogger` parameter of `BuildHost` (`Startup.cs:40`) and `using Nx.Handlers.Realtime;` is already present (`:25`). This uses the existing `internal RealtimePublisher(RealtimeCollaborators)` constructor, so `RealtimePublisher.cs`, `HostRuntime.cs`, `Program.cs` and every test that calls `Startup.BuildHost` or the public constructor need no edit. (Alternative the owner may prefer: an optional `ILogger? logger = null` on the facade's public constructor would also work, but `RealtimeStructureTests.cs:36` forbids the text `ILogger` in the facade file, so that route needs an extra architecture-test change.)
8. Replace each of the 17 swallow comments with a report call, keeping `[SuppressMessage("...CA1031...")]` and the existing filter `when (ex is not OutOfMemoryException)`:
   - sites 1–16: `catch (Exception ex) when (ex is not OutOfMemoryException) { _failures.Report(RealtimeOperation.<Name>, organizationId, ex); }`. No site starts rethrowing; best-effort semantics and the swallowing of `OperationCanceledException` are unchanged (the report call itself ignores cancellation).
   - site 17 (`ConversationAudienceFanOut.cs:55`): `_failures.ReportAudienceResolutionFailed(organizationId, conversationId, ex);` then return the managers-only audience as today.
9. Close the two isolation gaps:
   - `ConversationAudienceFanOut.FanOutAsync`: wrap the manager `MulticastAsync` (`:75-77`) in its own `try/catch (Exception ex) when (ex is not (OperationCanceledException or OutOfMemoryException))` reporting `AudienceFanOutManagers`, and wrap each `connection.SendAsync` (`:95`) in the same kind of `try/catch` reporting `AudienceFanOutAssignee`, so a failure never skips the remaining assignees. Cancellation is **not** caught here; it still propagates to the notifier's outer catch (site 7/8/14/15), which swallows it as today.
   - `OmnichannelRealtimeNotifier.PublishQuickRepliesChangedAsync` personal loop (`:349-355`): move the `try/catch` inside the loop around each `SendAsync`, reporting `QuickRepliesChanged`, with the same `OperationCanceledException` exclusion; keep the outer catch for the organization-scoped multicast.

### Tests (reuse `RealtimeTestKit`; ids and opcodes only, no message text)

10. Mechanical test updates (the full list for item 1):
    - `ConversationAudienceFanOutTests.cs:26-27`: `Create(IAudienceResolver resolver)` (non-nullable); `:67` and `:89`: pass `new EveryoneAudienceResolver()` (new helper, below) instead of `null`; replace `:30-35` `ResolveAudience_NoResolver_ReturnsEveryone` with the two tests named in task 11. Keep `:38-57` unchanged.
    - `OmnichannelRealtimeNotifierTests.cs:24`: pass `new ManagersOnlyAudienceResolver(RealtimeFailureLog.Disabled)` as the fourth argument.
    - `OmnichannelWebSocketIntegrationTests.cs` (`Startup.BuildHost` at `:683-709`): add `omniAudienceResolver: new EveryoneAudienceResolver()` after the `omnichannelFactory:` argument. No other line of that file changes.
    - New `tests/server/Nx.Host.Tests/Realtime/EveryoneAudienceResolver.cs`: `internal sealed class EveryoneAudienceResolver : IAudienceResolver` returning `Audience.Everyone` (documents the intent "organization setting is `All`").
    - New `tests/server/Nx.Host.Tests/Realtime/RecordingLogger.cs`: `internal sealed class RecordingLogger : ILogger` capturing `(EventId, LogLevel, string RenderedMessage, Exception? Exception)`; `IsEnabled` true; `BeginScope` returns null.
    - `RealtimeTestKit.cs`: add `public volatile bool ThrowOnSend` on `TestConnection` and make the `SendAsyncCore` callback (`:328-333`) throw `new IOException("send failed")` when set (before `Deliver`). No other kit change.
11. New `tests/server/Nx.Host.Tests/Realtime/RealtimeAudienceFailClosedTests.cs`:
    - `ManagersOnlyAudienceResolver_ReturnsAssignedOnlyWithNoAssignees`.
    - `Publisher_NoResolver_ChannelMessage_ReachesManagersAndNotPlainReaders` (public facade constructor with no resolver; a manager in `omni-mgr:` receives `ChannelMessageEvent`, a read-only member in `omni:` does not).
    - `Publisher_NoResolver_LogsResolverMissingOnce` (event `1103`, `LogLevel.Warning`, ids only; a second publish inside the window adds no entry).
    - `Publisher_EveryoneResolver_ChannelMessage_ReachesAllReadersOfThatOrganizationOnly` (reader of org A receives; reader of org B in its own `omni:` group receives nothing).
    - `Publisher_AssignedOnlyResolver_ChannelMessage_ReachesManagersAndAssigneesOnly` (cross-organization member with the same member id receives nothing).
12. New `tests/server/Nx.Host.Tests/Realtime/RealtimeFailureIsolationTests.cs`:
    - `FanOut_OneAssigneeConnectionFails_OtherAssigneesStillReceive` (three assignees; the middle one has `ThrowOnSend`; the other two each receive exactly one packet; the call does not throw).
    - `FanOut_ManagerMulticastFails_AssigneesStillReceive` (`RecordingBroadcaster.ThrowOnMulticast = true`).
    - `QuickRepliesPersonal_OneConnectionFails_OtherOwnerConnectionsStillReceive`.
    - `Labels_OneConnectionFails_OtherConnectionsStillReceive` and `Permissions_OneConnectionFails_OtherConnectionsStillReceive` (lock in the already-isolated sites).
    - `SessionRevoke_SendFails_ConnectionIsStillDisconnected`.
    - `CrossOrganization_FailureInOrgA_DoesNotAffectOrgBDelivery`.
13. New `tests/server/Nx.Host.Tests/Realtime/RealtimeFailureLoggingTests.cs`:
    - one test per swallow-table family proving a Warning with event `1101` (or `1102`) and the right operation name: `RoomListChanged_BroadcasterThrows_LogsWarning`, `Timeline_BroadcasterThrows_LogsWarning` (site 4), `ConversationChanged_FanOutFails_LogsWarning`, `AudienceResolverThrows_LogsAudienceResolutionFailed` (`1102`, managers-only still applied).
    - `Failure_LogContainsOnlyIdsAndCounts`: throw `new InvalidOperationException("secret-body-text")` from the broadcaster; assert the rendered message contains the organization id and the exception type name and does **not** contain `secret-body-text`, and that the captured `Exception` is `null`.
    - `Cancellation_IsNotLogged_AndNotThrown`: broadcaster throws `OperationCanceledException`; assert zero log entries and the publish task completes without an exception.
    - `RepeatedFailures_AreThrottled`: with a `FakeTimeProvider` and a `RealtimeFailureLog` window of 30 s, 100 failures of one operation produce exactly one entry; after `time.Advance(TimeSpan.FromSeconds(31))` the next failure produces a second entry whose rendered text contains `SuppressedSinceLast=99`; a failure of a different operation inside the first window still logs once.
    - `BestEffort_FailureNeverThrowsToCaller` for each of the notifier families.

### Item 3 — cap nit

14. `tests/architecture/Nx.Architecture.Tests/RealtimeStructureTests.cs:29`: change `("RealtimeGroupNames.cs", 40)` to `("RealtimeGroupNames.cs", 30)` (measured 29, rounded up to the next ten, as every other row). Because tasks 2–9 add lines, re-measure `ConversationAudienceFanOut.cs`, `OmnichannelRealtimeNotifier.cs`, `ChatRealtimeNotifier.cs`, `RoomTimelineDispatch.cs`, `SessionRealtimeControl.cs`, `RealtimeCollaborators.cs` with `(Get-Content <file>).Count` after the last edit and set each cap to the measured size rounded up to the next ten (to the next hundred only if the measured size is 91–99, as done for `RoomTimelineDispatch.cs` and `ConversationAudienceFanOut.cs` today). If any file would exceed its old cap by more than ~25 lines, move the new code to the new files rather than inflating the cap. Add the two new files to `s_collaboratorCaps` (`RealtimeFailureLog.cs`, `ManagersOnlyAudienceResolver.cs`) with measured-rounded caps. Do not raise the facade cap (`RealtimePublisher.cs` is untouched).

## Constraints

- **Skills:** `do-not-do`, `csharp-aot`, `nalix-core`, `omnichannel`, `chat-domain`, `testing`, `identity-and-deployment` (tenant isolation), `review-gates`.
- **Wrong fix 1:** keeping the null path and merely logging it. A missing resolver would still show previews to agents outside `AssignedOnly`; the point is to fail closed like the throw branch.
- **Wrong fix 2:** making `Startup.BuildHost`'s `omniAudienceResolver` required. Hosts with no omnichannel composition (`Program.cs:85`, chat/identity test hosts) legitimately have none, so a required parameter would force dummy resolvers into ~15 call sites and edit `Program.cs`, `HostRuntime`-adjacent files and every integration test. Substitute the fail-closed resolver inside `RealtimeCollaborators.Create` instead.
- **Wrong fix 3:** "fixing" fail-open by changing `AudienceResolver` (`Nx.Application`) or `IAudienceResolver`. Out of scope; the conversation-no-longer-exists case is a documented decision.
- **Wrong fix 4:** logging with `logger.LogWarning(...)` or `LoggerMessage.Define` delegates in the Realtime files, or logging the `Exception` object. `LayerDependencyTests.cs:670-740` allows `[LoggerMessage]` only in `Internal/Logging.cs`, CA1848 is a warning-as-error, and the privacy rule is ids and counts only.
- **Wrong fix 5:** rethrowing or logging `OperationCanceledException`. Cancellation on shutdown must stay swallowed and unlogged (never an error).
- **Wrong fix 6:** putting `ILogger` or a `try`/`catch` into `RealtimePublisher.cs` (breaks `RealtimePublisher_IsAThinFacade`).
- **Wrong fix 7:** logging every failure unthrottled. A broken connection on a busy organization would flood the log; the per-operation window is mandatory.
- Tenancy stays fail-closed: every group name still embeds `organization_id` (`RealtimeGroupNames.cs`); no new delivery path may bypass it. No wire change, no new packet, no opcode, no `WireProtocol.Version` bump, no SQL, no new package, no `System.Security.Cryptography` in `server/`.
- C# 14 / Native AOT: 2-line PPN Systems Apache-2.0 header on new files, explicit types (no `var`), `this.` on instance members where the neighbouring file uses it, no `Nx`/`Nalix`/`Avalonia` type prefixes, source-generated logging only, no reflection (`Enum.ToString`/`nameof` tables are fine). Keep the `CA1031` suppressions with their existing justifications.
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue, not an ad-hoc change.

## Definition of done

- [ ] `ConversationAudienceFanOut` has no `Audience.Everyone` return and no nullable resolver: `git grep -n "Audience.Everyone" server/Nx.Handlers` prints nothing and the constructor parameter is `IAudienceResolver` (non-nullable).
- [ ] A `RealtimePublisher` built through the unchanged public constructor with no resolver delivers `ChannelMessageEvent` (opcode of `ChannelMessageEvent.StaticOpCode`) to a connection in `omni-mgr:<org>` and **not** to a read-only connection in `omni:<org>`; `RealtimeAudienceFailClosedTests.Publisher_NoResolver_ChannelMessage_ReachesManagersAndNotPlainReaders` passes.
- [ ] With a resolver returning `Audience.Everyone`, the reader of the same organization receives the event and a reader of another organization receives nothing: `Publisher_EveryoneResolver_ChannelMessage_ReachesAllReadersOfThatOrganizationOnly` passes.
- [ ] `OmnichannelHandlersWebSocketTests.InboundMessage_IsPushedToConversationReadersOfThatOrganizationOnly` passes with the single mechanical `omniAudienceResolver:` argument; `OmnichannelRoutingWebSocketIntegrationTests`, `OmnichannelTagsWebSocketIntegrationTests`, `ChatWebSocketIntegrationTests` and every other existing WebSocket integration test pass with no edit.
- [ ] Every one of the 17 swallow sites calls `RealtimeFailureLog`; `git grep -n "// Best-effort" server/Nx.Handlers/Realtime` shows no comment-only catch body left (`RealtimeFailureLoggingTests` families pass).
- [ ] A failing publish logs exactly one `LogLevel.Warning` entry with `EventId` `1101` containing `OrganizationId=<guid>`, the operation name and the exception **type name**, never the exception message or any payload; `Failure_LogContainsOnlyIdsAndCounts` passes (`secret-body-text` absent, captured exception `null`).
- [ ] `OperationCanceledException` from a broadcaster or connection produces zero log entries and no exception at the caller (`Cancellation_IsNotLogged_AndNotThrown`).
- [ ] 100 same-operation failures inside 30 s produce one entry; the next after 31 s carries `SuppressedSinceLast=99` (`RepeatedFailures_AreThrottled`).
- [ ] One connection with `ThrowOnSend` does not prevent delivery to the other assignees, the other owner connections, the other labels/permissions recipients, or the `Disconnect("session revoked")` of the failing connection itself; a failing manager multicast does not skip assignee sends (`RealtimeFailureIsolationTests` pass).
- [ ] The public constructor of `RealtimePublisher` is byte-identical to `origin/master` (`git diff origin/master -- server/Nx.Handlers/Realtime/RealtimePublisher.cs` is empty) and the only production call-site edit is `server/Nx.Host/Startup.cs:71`.
- [ ] `EventId`s `1101`–`1103` exist exactly once in `server/Nx.Handlers/Internal/Logging.cs`; `LayerDependencyTests.AllLoggerMessageDeclarations_LiveStrictlyInCentralizedInternalLoggingFiles` passes (no duplicate EventId).
- [ ] `RealtimeStructureTests.cs:29` reads `("RealtimeGroupNames.cs", 30)` and every other collaborator cap equals the post-change measured line count rounded up to the next ten; all `RealtimeStructureTests` pass.
- [ ] `git diff --stat origin/master` lists only the Declared paths.
- [ ] All `Verification` commands exit `0` with `0 Warning(s), 0 Error(s)`; CI: both legs green with **all 11 test projects printing `Passed!`**, and the five Native AOT publish jobs green.

## Verification

```pwsh
# Run sequentially — never run dotnet build/test in parallel, and target .csproj directly:
dotnet build server/Nx.Handlers/Nx.Handlers.csproj -c Release
dotnet build server/Nx.Host/Nx.Host.csproj -c Release
dotnet test tests/server/Nx.Host.Tests/Nx.Host.Tests.csproj -c Release --verbosity minimal --filter "FullyQualifiedName~Nx.Host.Tests.Realtime"
dotnet test tests/server/Nx.Host.Tests/Nx.Host.Tests.csproj -c Release --verbosity minimal
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
# Native AOT sanity for the server (CI runs all five publish jobs):
dotnet publish server/Nx.Host/Nx.Host.csproj -c Release
```

## Out of scope

- `ConnectionGroupMembership` error handling (it intentionally propagates), `RoomSerialDispatcher`, group-name formats, the four collaborator interfaces and the facade surface.
- `AudienceResolver` / `IAudienceResolver` semantics (including the conversation-missing fail-open), visibility-mode rules, routing, and any per-account access restriction (the owner's model is "omnichannel permission sees everything").
- Making `Startup.BuildHost`'s `omniAudienceResolver` required, changing `Program.cs`, `HostRuntime.cs`, `OmnichannelComposition.cs` or any `Nx.Application` service.
- Retry, queueing or persistence of failed pushes; metrics/counters; changing what Nalix `MulticastAsync` does for individual member failures.
- Any wire packet, opcode, contract, SQL migration, package or `.csproj` change.
