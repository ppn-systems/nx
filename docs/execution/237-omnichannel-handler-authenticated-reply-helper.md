# 237 — Collapse the omnichannel handlers' duplicated "authenticate, call service, build reply" boilerplate into one PacketReplies helper

> **Type:** refactor
> **Scope:** `server/handlers` (omnichannel packet handlers)
> **Depends on:** none
> **Declared paths:**
> - `server/Nx.Handlers/Internal/PacketReplies.cs`
> - `server/Nx.Handlers/Omnichannel/OmnichannelHandlers.cs`
> - `server/Nx.Handlers/Omnichannel/OmnichannelInboxHandlers.cs`
> - `server/Nx.Handlers/Omnichannel/OmnichannelQuickReplyHandlers.cs`
> - `server/Nx.Handlers/Omnichannel/OmnichannelRoutingHandlers.cs`
> - `server/Nx.Handlers/Omnichannel/OmnichannelTagHandlers.cs`
> - `tests/architecture/Nx.Architecture.Tests/OmnichannelHandlerReplyStructureTests.cs`
> - `tests/server/Nx.Host.Tests/AuthenticatedReplyHelperTests.cs`

## Context

Every omnichannel handler that returns data (not just an `OpStatus`) repeats the same ~12-line preamble: take `context.Sender` and `context.CancellationToken`, call `_registry.TryBuildRequestContext`, and on failure hand-build an `Unauthorized` reply and return. The mutation-only handlers already collapsed this into `PacketReplies.ExecuteAuthenticatedMutationAsync`; the reply-bearing ones did not, so the "authenticated or Unauthorized" rule exists as 14 hand-copied blocks that can drift (for example one forgetting to echo an id, or `AddInternalNote` and `SendChannelMessage` already using an inverted `if`). This prompt adds the missing sibling helper and moves all 14 sites onto it, with no change to wire shape or packet attributes (`nalix-core`, `do-not-do`). `server/Nx.Handlers/Chat/ChatManagementHandlers.cs` and `server/Nx.Handlers/Internal/ChatWireMapper.cs` are owned by an open PR and are not touched; the chat and storage handlers have different (error-reply-per-handler) shapes and are out of scope.

## Findings

- Verified: the mutation helper is the model to follow: `PacketReplies.ExecuteAuthenticatedMutationAsync<TRequest, TState>` takes `(context, registry, state, Func<RequestContext, TState, CancellationToken, Task<OpStatus>>)` and does the `TryBuildRequestContext` check — `server/Nx.Handlers/Internal/PacketReplies.cs:18-36`. `PacketReplies.ReplyAsync<TPacket, TState>` (pooled packet lease) is the only reply primitive — `PacketReplies.cs:51-72`.
- Verified: exactly 14 inline `_registry.TryBuildRequestContext` call sites exist in `server/Nx.Handlers/Omnichannel/`: `OmnichannelHandlers.cs` lines 54, 107, 221, 262, 309, 347; `OmnichannelInboxHandlers.cs:54`; `OmnichannelQuickReplyHandlers.cs` 54, 92; `OmnichannelRoutingHandlers.cs` 53, 109; `OmnichannelTagHandlers.cs` 54, 89, 164 (grep `TryBuildRequestContext` in that folder). `OmnichannelMessageActionHandlers.cs` has none (already on the mutation helper, `:36-51`).
- Verified: 12 of the 14 follow the identical shape "unauthorized -> `ReplyAsync<TReply, OpStatus>(sender, OpStatus.Unauthorized, static (reply, status) => reply.Status = status, ct)`; return; else call service; `ReplyAsync<TReply, TResult>` with a fill lambda" (for example `OmnichannelTagHandlers.cs:54-77`, `OmnichannelRoutingHandlers.cs:53-76`).
- Verified: two variants differ only in the unauthorized fill: `HandleSyncConversationAsync` echoes `ConversationId` in the unauthorized reply (`OmnichannelHandlers.cs:262-274`), and `HandleSendChannelMessageAsync` / `HandleAddInternalNoteAsync` build `new AppendMessageResult(OpStatus.Unauthorized, Guid.Empty, 0, 0)` then share an identical four-field fill lambda copied twice (`OmnichannelHandlers.cs:309-331` and `:347-369`).
- Verified: `ConnectionRegistry.TryBuildRequestContext` is the single authority for "caller has a principal" (`server/Nx.Handlers/Session/ConnectionRegistry.cs:122-147`); the handlers keep their `[RequirePermission]` attributes, which are separate from this check.
- Verified: `Nx.Host.Tests` has `InternalsVisibleTo` access to `Nx.Handlers` internals (`server/Nx.Handlers/Nx.Handlers.csproj:4-5`), so `PacketReplies` can be unit-tested directly.
- Verified: existing architecture tests parse handler sources by path under `RepositoryLayout.Root` (`tests/architecture/Nx.Architecture.Tests/ChatHandlerStructureTests.cs:26-28`, `IdentityHandlerStructureTests.cs:30-31`); follow the same style.
- Suspected: `IPacketContext<T>` / `IPacketSender` (Nalix) may be too wide to fake by hand for `AuthenticatedReplyHelperTests`. Confirm by reading the interfaces (`WireHandlerParityTests.cs:56` only reflects on them; no test fakes them today). The fallback is spelled out in Task 4.

## Tasks

1. In `server/Nx.Handlers/Internal/PacketReplies.cs` add, next to `ExecuteAuthenticatedMutationAsync`:
   ```csharp
   internal static async ValueTask ExecuteAuthenticatedReplyAsync<TRequest, [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] TReply, TState, TResult>(
       IPacketContext<TRequest> context,
       ConnectionRegistry registry,
       TState state,
       Func<RequestContext, TState, CancellationToken, Task<TResult>> action,
       Action<TReply, TResult> fillReply,
       Action<TReply, TState> fillUnauthorized)
       where TRequest : IPacket
       where TReply : PacketBase<TReply>, IPacketStaticOpcode, new()
   ```
   Behaviour: if `registry.TryBuildRequestContext(context.Connection, ct, out RequestContext rc)` fails, `ReplyAsync<TReply, TState>(context.Sender, state, fillUnauthorized, ct)` and return; otherwise `TResult result = await action(rc, state, ct)` then `ReplyAsync<TReply, TResult>(context.Sender, result, fillReply, ct)`. Keep `ConfigureAwait(false)` and the same `ct = context.CancellationToken`. If the existing service methods return `ValueTask<T>` rather than `Task<T>`, make `action` return `ValueTask<TResult>` or adapt with `.AsTask()` at the call site; do not change any service interface (those are outside `Declared paths`).
2. Rewrite the 14 sites listed in Findings to call the helper. Rules for each rewrite:
   - Keep the method name, `[PacketOpcode]`, `[PacketPermission]`, `[PacketEncryption]`, `[PacketRateLimit]`, `[PacketTimeout]`, `[RequirePermission]` attributes and XML doc byte-for-byte; only the method body and (`async` -> non-`async`, returning the helper's `ValueTask`) signature modifier may change.
   - Capture request fields from `context.Packet` into locals before the call exactly as the mutation handlers do (the packet is pooled; do not read it inside the static lambdas).
   - `fillUnauthorized` for status-only replies is `static (reply, _) => reply.Status = OpStatus.Unauthorized`. For `SyncConversation` it also sets `reply.ConversationId = state.conversationId`. For `SendChannelMessage` / `AddInternalNote` it sets only `Status = OpStatus.Unauthorized` (all other `SendChannelMessageReply` fields default to `Guid.Empty`/`0`, identical to the removed `new AppendMessageResult(OpStatus.Unauthorized, Guid.Empty, 0, 0)` outcome; verify against `contracts/Nx.Contracts.Omnichannel/S2C/SendChannelMessageReply.cs`).
   - Replace the two identical `AppendMessageResult` -> `SendChannelMessageReply` fill lambdas with one `private static void FillAppendReply(SendChannelMessageReply reply, AppendMessageResult result)` in `OmnichannelHandlers`, passed as a method group.
   - Do not move any `OmnichannelWireMapper` call or any `state.Status == OpStatus.Ok ? ... : []` conditional; those fill lambdas move verbatim into `fillReply`.
3. Add `tests/architecture/Nx.Architecture.Tests/OmnichannelHandlerReplyStructureTests.cs` (namespace `Nx.Architecture.Tests`, `public sealed class OmnichannelHandlerReplyStructureTests`) with source-scan facts over every `*.cs` under `server/Nx.Handlers/Omnichannel/` using `RepositoryLayout.Root`:
   - `OmnichannelHandlers_DoNotCallTryBuildRequestContextDirectly`: no file in that folder contains `TryBuildRequestContext`.
   - `OmnichannelHandlers_DoNotHandBuildUnauthorizedReplies`: no file in that folder contains `OpStatus.Unauthorized` outside a `fillUnauthorized` lambda, expressed as: the literal may appear only on lines that also contain `static (reply, `. (Keep the rule simple; if the executor's lambda layout makes that brittle, assert instead that no line in the folder matches `ReplyAsync<` , because direct `PacketReplies.ReplyAsync` calls are what the helper replaced.)
   - `PacketReplies_ExposesTheAuthenticatedReplyHelper`: `PacketReplies.cs` declares both `ExecuteAuthenticatedMutationAsync` and `ExecuteAuthenticatedReplyAsync`, and `ExecuteAuthenticatedReplyAsync` is referenced from at least `OmnichannelHandlers.cs`, `OmnichannelInboxHandlers.cs`, `OmnichannelQuickReplyHandlers.cs`, `OmnichannelRoutingHandlers.cs` and `OmnichannelTagHandlers.cs`.
   - `OmnichannelHandlers_AppendReplyFillIsShared`: `OmnichannelHandlers.cs` contains exactly one `reply.CreatedAtUnixMs =` assignment.
   - These assertions must fail on current master (they encode the duplication) and pass after Task 2. Do not add any line-count or file-size assertion (owner decision, prompt 215).
4. Add `tests/server/Nx.Host.Tests/AuthenticatedReplyHelperTests.cs` covering the helper's two branches against a real `ConnectionRegistry` and a recording `IPacketSender`/`IPacketContext<TRequest>` hand-written test double: (a) `ExecuteAuthenticatedReplyAsync_NoPrincipal_RepliesUnauthorizedAndNeverCallsAction` (action counter stays `0`, reply `Status == OpStatus.Unauthorized`), (b) `ExecuteAuthenticatedReplyAsync_WithPrincipal_PassesRequestContextAndFillsReply` (action called once with the principal's `OrganizationId`; reply carries the filled value), (c) `ExecuteAuthenticatedReplyAsync_UnauthorizedFill_CanEchoRequestState` (the `SyncConversation` echo case). If, after reading the Nalix interfaces, `IPacketContext<T>`/`IPacketSender` cannot be implemented in roughly 60 lines, do NOT skip silently and do NOT weaken: instead delete this file from your change set, record in the PR description which interface members blocked it, and rely on the existing WebSocket integration tests named in Definition of Done (they run in CI).

## Constraints

- `csharp-aot`: 2-line PPN Systems Apache-2.0 header on new files, explicit types (no `var`), `this.` on instance members, no reflection, no new allocations on the hot path beyond the existing `PacketFactory` lease; keep lambdas `static` and pass request fields through the `TState` tuple (the existing pattern) so nothing captures.
- `nalix-core` / `do-not-do`: do not change any packet attribute, opcode, contract type, or the golden wire manifests; `WireProtocol.Version` stays `1`; no new packets.
- Plausible wrong fix: giving reply packets a shared `IStatusReply` interface to shorten the unauthorized lambda. That edits `contracts/Nx.Contracts.*` and the golden manifests for a one-line gain; the `fillUnauthorized` delegate is the deliberate seam. Second wrong fix: moving the `Status == Ok ? ToWire(...) : []` conditionals into the helper; they are per-reply business shaping and must stay in the handler fill lambdas.
- Do not touch `ChatManagementHandlers.cs`, `ChatWireMapper.cs`, any chat/storage/identity handler, or `Nx.Application`; each is either owned by an open PR or has a different reply shape.
- Before editing, dump every handler method's `[Packet*]`/`[RequirePermission]` attribute lines in the five omnichannel files (`git grep -n "^\s*\[Packet\|^\s*\[RequirePermission" -- server/Nx.Handlers/Omnichannel`), save the output, and diff it after the change; the diff must be empty. Paste "attribute dump unchanged" in the PR description.
- No per-file line-count assertions anywhere; enforce design only with the structural tests above.
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue, not an ad-hoc change.

## Definition of done

- [ ] `rg TryBuildRequestContext server/Nx.Handlers/Omnichannel` returns no matches, and `rg "OpStatus.Unauthorized" server/Nx.Handlers/Omnichannel` matches only `fillUnauthorized` lambdas.
- [ ] `PacketReplies.ExecuteAuthenticatedReplyAsync` exists with the signature in Task 1 and is used by all 14 former call sites.
- [ ] The attribute dump of the five omnichannel handler files before and after is byte-identical.
- [ ] `OmnichannelHandlerReplyStructureTests` (four facts above) fail on master and pass after the change.
- [ ] `AuthenticatedReplyHelperTests` (three facts) pass, or the PR description documents precisely why the doubles were infeasible (Task 4 fallback).
- [ ] Existing WebSocket integration tests `OmnichannelWebSocketIntegrationTests`, `OmnichannelTagsWebSocketIntegrationTests`, `OmnichannelRoutingWebSocketIntegrationTests` still compile and are unchanged (they run in CI; executors have no Docker).
- [ ] `WireHandlerParityTests` and `DeadCodeGuardTests` pass; no new unused member (the removed lambdas leave nothing behind).
- [ ] All Verification commands exit `0` with `0 Warning(s), 0 Error(s)`.

## Verification

```pwsh
# Run sequentially — never run dotnet build/test in parallel, and target .csproj directly:
dotnet build server/Nx.Handlers/Nx.Handlers.csproj -c Release
dotnet build server/Nx.Host/Nx.Host.csproj -c Release
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
dotnet test tests/server/Nx.Host.Tests/Nx.Host.Tests.csproj -c Release --verbosity minimal --filter "FullyQualifiedName~AuthenticatedReplyHelperTests|FullyQualifiedName~WireHandlerParityTests|FullyQualifiedName~WireInputValidationHandlerTests"
```

## Out of scope

- Chat handlers (`ChatManagementHandlers.cs` is owned by an open PR), storage handlers, identity handlers, and `Nx.Application` services.
- Any wire mapper change (`ChatWireMapper.cs` is in flight; `OmnichannelWireMapper.cs` has no verified finding here).
- Adding a status-reply interface to contracts, new packets, packet attribute changes, or Native AOT publish changes.
- Converting the Chat error-reply-per-handler pattern (`SendXxxErrorAsync`) to a shared helper; that is a separate prompt once the in-flight chat PR merges.
