# 239 — Move the reply-bearing chat handlers onto PacketReplies.ExecuteAuthenticatedReplyAsync and delete their hand-written Unauthorized/error reply helpers

> **Type:** refactor
> **Scope:** `server/handlers` (chat packet handlers)
> **Depends on:** 237 (merged, `e289f01a`; adds `PacketReplies.ExecuteAuthenticatedReplyAsync`)
> **Declared paths:**
> - `server/Nx.Handlers/Chat/ChatContactHandlers.cs`
> - `server/Nx.Handlers/Chat/ChatHandlers.cs`
> - `server/Nx.Handlers/Chat/ChatLabelHandlers.cs`
> - `server/Nx.Handlers/Chat/ChatManagementHandlers.cs`
> - `server/Nx.Handlers/Chat/ChatOverseeHandlers.cs`
> - `server/Nx.Handlers/Chat/ChatPresenceHandlers.cs`
> - `server/Nx.Handlers/Chat/ChatRoomHandlers.cs`
> - `tests/architecture/Nx.Architecture.Tests/ChatHandlerReplyStructureTests.cs`
> - `tests/server/Nx.Host.Tests/ChatHandlerUnauthorizedReplyTests.cs`

## Context

Prompt 237 added `PacketReplies.ExecuteAuthenticatedReplyAsync` and moved the 14 omnichannel reply-bearing handlers onto it, explicitly leaving the chat handlers out because `ChatManagementHandlers.cs` was owned by an open PR. That PR (222) is merged and none of the chat handler files is claimed by an open PR now, so the same cleanup can be applied to chat. Today 18 chat handlers hand-copy "`_registry.TryBuildRequestContext` fails -> call a private `Send*ErrorAsync` -> return" plus a second private `Send*Reply*Async` or an inline `PacketFactory<T>.Acquire()` lease block for the success reply. This prompt moves all 18 onto the existing helper (no new helper is needed, see Findings), deletes the private reply helpers that become dead, and locks the result with structural tests and a behaviour test that pins every Unauthorized reply (`nalix-core`, `do-not-do`). Wire shape, opcodes and packet attributes do not change.

## Findings

- Verified: the helper to reuse is `PacketReplies.ExecuteAuthenticatedReplyAsync<TRequest, TReply, TState, TResult>(context, registry, state, Func<RequestContext, TState, CancellationToken, Task<TResult>> action, Action<TReply, TResult> fillReply, Action<TReply, TState> fillUnauthorized)` — `server/Nx.Handlers/Internal/PacketReplies.cs:38-56`. On auth failure it replies via `fillUnauthorized(reply, state)`; the `state` tuple is how request fields (room id, peer id, client message id) are echoed.
- Verified: exactly 18 inline `_registry.TryBuildRequestContext` sites exist in `server/Nx.Handlers/Chat/` (grep `TryBuildRequestContext`): `ChatContactHandlers.cs:54` (SyncContacts), `:94` (SendFriendRequest); `ChatHandlers.cs:67` (SendMessage), `:130` (SyncRooms), `:172` (SyncRoom), `:211` (GetRoomHistory); `ChatLabelHandlers.cs:54` (SyncConversationLabels), `:93` (UpsertConversationLabel); `ChatManagementHandlers.cs:66` (ListRoomMembers), `:315` (SearchRoomMessages), `:355` (ListMutualGroups), `:386` (ListRoomBoardItems), `:421` (UpsertRoomBoardItem); `ChatOverseeHandlers.cs:61` (ListOverseeRooms), `:106` (ReadOverseeRoomHistory); `ChatPresenceHandlers.cs:79` (GetRoomReadStates); `ChatRoomHandlers.cs:59` (OpenDirectRoom), `:85` (CreateChannel). `ChatMessageActionHandlers.cs` and `ChatReactionHandlers.cs` have none (mutation helper only) and are not touched.
- Verified: the shape differs from omnichannel in three ways, none of which needs a new helper:
  1. Unauthorized fills live in per-handler private statics (`SendSyncContactsErrorAsync` `ChatContactHandlers.cs:233`, `SendFriendRequestErrorAsync :248`, `SendMessageErrorAsync` `ChatHandlers.cs:234`, `SendSyncRoomsErrorAsync :254`, `SendSyncRoomErrorAsync :265`, `SendHistoryErrorAsync :278`, `SendSyncLabelsErrorAsync` / `SendUpsertLabelErrorAsync` `ChatLabelHandlers.cs:154,165`, `SendListRoomMembersReplyAsync` / `SendSearchReplyAsync` / `SendMutualGroupsReplyAsync` / `SendBoardItemsReplyAsync` / `SendUpsertBoardReplyAsync` `ChatManagementHandlers.cs:464-545`, `SendOverseeRoomsFailureAsync` / `SendOverseeHistoryFailureAsync` / `SendOverseeRoomsAsync` / `SendOverseeHistoryAsync` `ChatOverseeHandlers.cs:125-175`, `SendGetRoomReadStatesReplyAsync` `ChatPresenceHandlers.cs:91`, `SendOpenRoomErrorAsync` / `SendOpenRoomResultAsync` `ChatRoomHandlers.cs:153-180`). Each Unauthorized fill is `Status = Unauthorized` plus echoed ids plus empty arrays/default wire structs (for example `SendMessageReply` echoes `RoomId` and `ClientMessageId` and zeroes `MessageId`/`RoomSeq`/`CreatedAtUnixMs`, `ChatHandlers.cs:234-251`; `OpenRoomReply` sets `RoomId = Guid.Empty`, `Kind = RoomKind.Direct`, `LastSeq = 0`, `ChatRoomHandlers.cs:153-166`).
  2. Two handlers validate input after the auth check and reply `OpStatus.Invalid` with the same reply type: `HandleSearchRoomMessagesAsync` (timestamp parsing, `ChatManagementHandlers.cs:319-327`) and `HandleUpsertRoomBoardItemAsync` (`:427-431`). These fold into the helper's `action` by returning an `Invalid` result tuple from inside the lambda.
  3. The two oversee handlers wrap the service call in `try/catch` and reply `OpStatus.Fault` (`ChatOverseeHandlers.cs:69-80`, `:114-125`); the catch filter `ex is not OperationCanceledException and not OutOfMemoryException` and the method-level `[SuppressMessage("Design","CA1031...")]` must be preserved (the attribute stays on the method, the `try/catch` moves into the `action` lambda, which returns a result with `Status = OpStatus.Fault`).
- Verified: `SendMessage` (`ChatHandlers.cs:72-95`) and `SyncRooms` (`:137-157`) hand-roll `PacketFactory<T>.Acquire()` / `DisposeOnCompletionAsync` lease blocks that duplicate `PacketReplies.ReplyAsync` (`PacketReplies.cs:93-111`); they move onto the helper and the `using Nalix.Codec.Pooling` / `Nalix.Codec.Extensions` imports they needed become unused.
- Verified: `ConnectionRegistry.TryBuildRequestContext` is the single "has a principal" authority (`server/Nx.Handlers/Session/ConnectionRegistry.cs:122-147`); `[RequirePermission]` attributes are separate and unchanged.
- Verified: chat handler constructors are `internal` and `Nx.Host.Tests` has `InternalsVisibleTo` access to `Nx.Handlers` (`server/Nx.Handlers/Nx.Handlers.csproj:4-5`); `ChatManagementHandlers(IRoomModerationService, IRoomPreferenceService, IRoomBoardService, ConnectionRegistry)` is `ChatManagementHandlers.cs:36`. Other handler constructors have the same "services + `ConnectionRegistry`" form; read each before use.
- Verified: the working double pattern for the helper (NSubstitute `IPacketSender`/`IPacketContext<T>`, `RealtimeTestKit.Registry`, anonymous `IConnection` with unregistered `ConnectionId`, projecting the reply inside `sender.When(...).Do(...)` because the pooled reply is disposed after the send) is in `tests/server/Nx.Host.Tests/AuthenticatedReplyHelperTests.cs:21-45,49-72`. Follow it exactly.
- Verified: existing structural precedent for scanning handler source by path: `tests/architecture/Nx.Architecture.Tests/OmnichannelHandlerReplyStructureTests.cs:20-92` and `ChatHandlerStructureTests.cs:15-37` (the latter pins the nine chat handler file names; no file is added or removed here).
- Suspected: some `Result` shapes are tuples with `IReadOnlyList<>` members (for example `(OpStatus, IReadOnlyList<MessageRecord>)`, `ChatManagementHandlers.cs:329`); a `static` lambda capturing the wire mapping in `fillReply` must not capture instance state. Confirm by compiling; if a mapper needs `this`, it does not (all `ChatWireMapper.*` calls used today are static).

## Tasks

1. Before editing, run `git grep -n -E "^\s*\[(Packet[A-Za-z]*|RequirePermission|SuppressMessage)" -- server/Nx.Handlers/Chat > <scratch>/chat-attrs-before.txt` (paths exclude line numbers only if you strip them: use `git grep -h -E ...` so the dump compares by content and order). After the change run the same command and `diff` — it must be empty. Put "attribute dump unchanged" in the PR description. Do not modify `PacketReplies.cs`; if the helper truly cannot express a site, open a blocker issue instead of editing it.
2. Rewrite the 18 sites to `return PacketReplies.ExecuteAuthenticatedReplyAsync<TRequest, TReply, TState, TResult>(context, _registry, state, static async-or-sync action lambda, fillReply, fillUnauthorized);`. Rules for every rewrite:
   - Keep method names, XML docs and all `[Packet*]` / `[RequirePermission]` / `[SuppressMessage]` attributes byte-for-byte. Only the body and the `async` modifier change; each handler becomes a non-`async` method returning the helper's `ValueTask` (`ArgumentNullException.ThrowIfNull(context);` stays first).
   - Read request fields from `context.Packet` into locals BEFORE the call and pass them through the `TState` tuple (the packet is pooled; static lambdas must not touch `context`). Services travel in the tuple (`state._labels` style, as the mutation handlers already do) so every lambda is `static`.
   - `fillUnauthorized` reproduces today's unauthorized reply exactly, field for field: same echoed ids (SendMessage echoes `RoomId`/`ClientMessageId`; SyncRoom/GetRoomHistory/ListRoomMembers/Search/ReadOverseeRoomHistory/ListRoomBoardItems/GetRoomReadStates echo the room id; ListMutualGroups echoes `PeerMemberId`), same empty arrays (`[]`) and defaults (`RoomBoardItemWire.Create()`, `ConversationLabelWire.Create()`, `AllowStrangerMessages = true` for SyncContacts, `HasMore = false`, `OpenRoomReply.Kind = RoomKind.Direct`, `GetRoomReadStatesReply` with the same defaults `SendGetRoomReadStatesReplyAsync` produced for `default` states).
   - `fillReply` carries today's success-reply mapping verbatim, including every `Status == OpStatus.Ok ? ChatWireMapper.ToWire...(...) : []` conditional and `ChatWireMapper` call; the wire conversion moves from the handler body into `fillReply` (the lambda receives the domain result as `TResult`). Do not move these conditionals into `PacketReplies`.
   - Search and UpsertRoomBoardItem: parse the optional timestamps inside `action`; on failure return the same result shape with `OpStatus.Invalid` and empty payload (the reply today is `Invalid` + `[]` / `RoomBoardItemWire.Create()`).
   - Oversee: put the `try { ... } catch (Exception ex) when (ex is not OperationCanceledException and not OutOfMemoryException)` inside `action` and return `new OverseeRoomsResult { Status = OpStatus.Fault }` / the `OverseeHistoryResult` equivalent (read `server/Nx.Abstractions/Chat/OverseeHistoryResult.cs` for required members). `fillReply` already yields `HasMore = false` and `[]` for non-Ok statuses (`ChatOverseeHandlers.cs:152-175`).
   - Share identical fills as `private static void FillXxx(TReply reply, TResult result)` method groups where two handlers use the same one (the `OpenDirectRoom`/`CreateChannel` pair shares `FillOpenRoomReply`; `SyncRoom` and `GetRoomHistory` have different reply types, do not merge them).
   - Delete every private static `Send*ErrorAsync` / `Send*ReplyAsync` / `Send*FailureAsync` / `SendOverseeRoomsAsync` / `SendOverseeHistoryAsync` / `SendOpenRoomResultAsync` helper listed in Findings once unused, and remove `using`s and locals (`connection`, `sender`) that become unused (warnings are errors).
3. Add `tests/architecture/Nx.Architecture.Tests/ChatHandlerReplyStructureTests.cs` (namespace `Nx.Architecture.Tests`, `public sealed class ChatHandlerReplyStructureTests`) scanning every `*.cs` under `server/Nx.Handlers/Chat/` via `RepositoryLayout.Root` (same style as `OmnichannelHandlerReplyStructureTests`). Facts, each of which must FAIL on current master and pass after Task 2:
   - `ChatHandlers_DoNotCallTryBuildRequestContextDirectly`: no file contains `TryBuildRequestContext`.
   - `ChatHandlers_DoNotHandBuildReplies`: no line contains `ReplyAsync<` or `PacketFactory<` (replies go only through `PacketReplies` helpers; the helper call itself spells `ExecuteAuthenticated...`, which does not match).
   - `ChatHandlers_HaveNoPrivateSendReplyHelpers`: no file matches the regex `private static ValueTask Send\w*(Error|Reply|Failure|Result)\w*Async`.
   - `ChatHandlers_DelegateEveryHandlerToPacketReplies`: no file contains the text `async ValueTask Handle`.
   - `ChatHandlers_UseTheAuthenticatedReplyHelper`: each of `ChatContactHandlers.cs`, `ChatHandlers.cs`, `ChatLabelHandlers.cs`, `ChatManagementHandlers.cs`, `ChatOverseeHandlers.cs`, `ChatPresenceHandlers.cs`, `ChatRoomHandlers.cs` contains `ExecuteAuthenticatedReplyAsync`.
   Do not add any line-count or file-size assertion (owner decision, prompt 215).
4. Add `tests/server/Nx.Host.Tests/ChatHandlerUnauthorizedReplyTests.cs` (namespace `Nx.Host.Tests`, `public sealed class ChatHandlerUnauthorizedReplyTests`). For each of the 18 handlers one fact `Handle<Name>_NoPrincipal_RepliesUnauthorizedWithoutCallingService`: construct the real handler class with `Substitute.For<>` service interfaces and `new RealtimeTestKit().Registry`, call the public `Handle...Async` with a substituted `IPacketContext<TRequest>` whose `Connection` is an anonymous `IConnection` (as in `AuthenticatedReplyHelperTests`) and a request packet with distinctive ids, project the reply in `sender.When(...).Do(...)`, then assert (a) `Status == OpStatus.Unauthorized`, (b) the echoed ids equal the request ids where Findings say the reply echoes them, (c) array/collection members are empty and default wire members are the defaults listed in Task 2, (d) `Assert.Empty(service.ReceivedCalls())` for every substituted service. Share one private generic helper in the file to build the context/capture so the facts stay short. These values are today's behaviour, so the file must also be run against the pre-change tree mentally: every expectation must come from reading the old `Send*ErrorAsync` bodies, not from the new lambdas.
   - If a request packet cannot be constructed with `new TRequest { ... }`, read the contract in `contracts/Nx.Contracts.Chat/C2S/` for the property setters; do not add constructors or edit contracts.

## Constraints

- `csharp-aot`: 2-line PPN Systems Apache-2.0 header on new files, explicit types (no `var`), `this.` on instance members where the file already uses it, keep lambdas `static` and pass request fields via the `TState` tuple so nothing captures; no reflection; no new allocations beyond the existing `PacketFactory` lease.
- `nalix-core` / `do-not-do`: no change to any packet attribute, opcode, contract type or golden manifest (`tests/contracts/Nx.Contracts.Tests/wire-manifest.v1.txt`, `wire-dto-manifest.v1.txt`); `WireProtocol.Version` stays `1`; no new packets; no `System.Security.Cryptography`.
- Plausible wrong fixes: (1) adding a status-reply interface to contracts to shorten `fillUnauthorized` (edits contracts and manifests for a one-line gain; the delegate is the deliberate seam); (2) editing `PacketReplies.cs` or adding a second helper for the "validate then reply Invalid" and "try/catch Fault" cases (both fold into `action`; a second helper recreates the drift this prompt removes); (3) changing what the Unauthorized reply contains (echoed ids, `AllowStrangerMessages = true`, `Kind = Direct`, empty arrays) while "simplifying" - clients and the existing WebSocket tests depend on it, which is why Task 4 pins it; (4) moving the `Status == Ok ? ... : []` conditionals into `PacketReplies`.
- Do not touch `ChatWireMapper.cs`, `ChatMessageActionHandlers.cs`, `ChatReactionHandlers.cs`, any omnichannel/identity/storage handler, `Nx.Application`, or `ChatHandlerStructureTests.cs`; none needs a change.
- No per-file line-count assertions anywhere; enforce design only with the structural facts above.
- Executors have no Docker: the WebSocket integration tests (`ChatWebSocketIntegrationTests`, `ChatOverseeWebSocketIntegrationTests`, `ChatPresenceWebSocketIntegrationTests`, `ChatSharingBlockedWebSocketIntegrationTests`, `ChatMentionWebSocketIntegrationTests`) run in CI only; keep them compiling and unchanged. Never skip or weaken a test.
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue, not an ad-hoc change.

## Definition of done

- [ ] `rg TryBuildRequestContext server/Nx.Handlers/Chat` returns no matches; `rg "ReplyAsync<|PacketFactory<" server/Nx.Handlers/Chat` returns no matches; `rg "async ValueTask Handle" server/Nx.Handlers/Chat` returns no matches.
- [ ] The 18 handlers listed in Findings call `PacketReplies.ExecuteAuthenticatedReplyAsync`; every private `Send*ErrorAsync`/`Send*ReplyAsync`/`Send*FailureAsync` helper in `server/Nx.Handlers/Chat` is deleted.
- [ ] The attribute dump of `server/Nx.Handlers/Chat` before and after is identical (Task 1).
- [ ] `ChatHandlerReplyStructureTests` (five facts in Task 3) fail on current master and pass after the change.
- [ ] `ChatHandlerUnauthorizedReplyTests` (18 facts): each asserts `Status == OpStatus.Unauthorized`, the echoed request ids and empty/default payload exactly as the pre-change `Send*ErrorAsync` bodies produced them, and no service call; all pass.
- [ ] `SendMessage` (`0x2010`) with no principal still replies `Status = Unauthorized`, `RoomId` and `ClientMessageId` echoed, `MessageId = Guid.Empty`, `RoomSeq = 0`, `CreatedAtUnixMs = 0`.
- [ ] `ListOverseeRooms` / `ReadOverseeRoomHistory` still reply `OpStatus.Fault` with `HasMore = false` and empty payload when the service throws a non-cancellation, non-OOM exception (read the code path; the existing `ChatOverseeWebSocketIntegrationTests` covers it in CI), and `[SuppressMessage("Design","CA1031...")]` is still on both methods.
- [ ] `WireHandlerParityTests`, `ChatHandlerStructureTests`, `DeadCodeGuardTests` and `OmnichannelHandlerReplyStructureTests` pass; the golden wire manifests are unchanged.
- [ ] All Verification commands exit `0` with `0 Warning(s), 0 Error(s)`.

## Verification

```pwsh
# Run sequentially - never run dotnet build/test in parallel, and target .csproj directly:
dotnet build server/Nx.Handlers/Nx.Handlers.csproj -c Release
dotnet build server/Nx.Host/Nx.Host.csproj -c Release
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
dotnet test tests/server/Nx.Host.Tests/Nx.Host.Tests.csproj -c Release --verbosity minimal --filter "FullyQualifiedName~ChatHandlerUnauthorizedReplyTests|FullyQualifiedName~AuthenticatedReplyHelperTests|FullyQualifiedName~WireHandlerParityTests|FullyQualifiedName~WireInputValidationHandlerTests"
dotnet test tests/contracts/Nx.Contracts.Tests/Nx.Contracts.Tests.csproj -c Release --verbosity minimal
```

## Out of scope

- `PacketReplies.cs`, any contract or golden-manifest change, new packets, packet attribute changes, Native AOT publish changes.
- `ChatMessageActionHandlers.cs` and `ChatReactionHandlers.cs` (already mutation-only), and the omnichannel, identity, storage and push handlers.
- Any `Nx.Application` service or store change, and any change to which statuses the services return.
- Changing `ChatWireMapper.cs` or de-duplicating its mappers.
