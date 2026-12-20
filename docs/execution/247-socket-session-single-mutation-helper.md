# 247 — Route the hand-inlined MutationResult requests in SocketSession through SendMutationAsync

> **Type:** refactor
> **Scope:** `client/socket` (`SocketSession` request plumbing) + architecture guard
> **Depends on:** none (master 85ebe373; the PRs that owned `SocketSession.ChatManagement.cs` and `SocketSession.Tags.cs` have merged)
> **Declared paths:**
> - `client/Nx.Socket/Session/SocketSession.cs`
> - `client/Nx.Socket/Session/SocketSession.Chat.cs`
> - `client/Nx.Socket/Session/SocketSession.ChatManagement.cs`
> - `client/Nx.Socket/Session/SocketSession.Presence.cs`
> - `client/Nx.Socket/Session/SocketSession.Identity.cs`
> - `tests/client/Nx.Socket.Tests/SocketSessionRequestOptionsTests.cs`
> - `tests/architecture/Nx.Architecture.Tests/SocketSessionRequestPlumbingStructureTests.cs` (new)

## Context

`SocketSession` already has one helper for "build packet, send, return `MutationResult.Status`": the private `SendMutationAsync<TRequest>(Action<TRequest>, CancellationToken)`, which 30+ call sites use. Twelve public methods in four partial files still repeat the same 10-line body by hand (disposed check, `PacketFactory<T>.Acquire()`, populate, `RequestAsync<MutationResult>`, `using`, `return reply.Status`). That is duplicated request/reply plumbing: a future change to mutation handling (timeout, retry mode, observer, rate-limit signalling) has to be made in twelve extra places and is easy to miss. This prompt removes the duplication and locks it with a structural test plus a behaviour test, without changing wire contracts, schema or observable behaviour.

## Findings

- Verified: the shared helper exists, is private, fixes the timeout at `DefaultRequestTimeoutMs` (10 000 ms) and the retry mode at `None` (via `RequestAsync`) — `client/Nx.Socket/Session/SocketSession.cs:265-282`; constants at `SocketSession.cs:29-31`.
- Verified: hand-inlined copies of that exact body (all `RequestAsync<MutationResult>(lease.Value, DefaultRequestTimeoutMs, ct)` except sign-out):
  - `SocketSession.Chat.cs:71-83` `JoinPublicChannelAsync` (sets `RoomId`)
  - `SocketSession.Chat.cs:85-102` `AddRoomMembersAsync` (`RoomId`, `MemberIds = memberIds ?? []`)
  - `SocketSession.Chat.cs:105-117` `LeaveRoomAsync` (`RoomId`)
  - `SocketSession.Chat.cs:155-172` `MarkRoomReadAsync` (`RoomId`, `UpToRoomSeq`)
  - `SocketSession.Chat.cs:323-335` `DeleteConversationLabelAsync` (`LabelId`)
  - `SocketSession.Chat.cs:337-354` `SetRoomConversationLabelsAsync` (`RoomId`, `LabelIds = labelIds ?? []`)
  - `SocketSession.Presence.cs:19-31` `SetTypingAsync` (uses `PopulateSetTyping`, line 53-56)
  - `SocketSession.Identity.cs:130-142` `SignOutSessionAsync` — same body but with `SignOutTimeoutMs` (3 000 ms, `SocketSession.cs:31`) instead of the default
  - `SocketSession.Identity.cs:185-204` `ChangeOwnPasswordAsync` (`CurrentPassword`/`NewPassword` coalesced to `string.Empty`, `RevokeOtherSessions`)
  - `SocketSession.Identity.cs:227-240` `AcknowledgePrivacyNoticeAsync` (`Version`)
- Verified (master 85ebe373): two more copies in `SocketSession.ChatManagement.cs:53-70` `RemoveRoomMemberAsync` (`RoomId`, `TargetMemberId`) and `:72-91` `SetRoomMemberRoleAsync` (`RoomId`, `TargetMemberId`, `Role`); same `DefaultRequestTimeoutMs` body.
- Verified: an existing test already captures the `RequestOptions` of real calls through `SocketSessionOptions.RequestOptionsObserver` and asserts fail-fast/no-retry for `JoinPublicChannelAsync`, `LeaveRoomAsync`, `MarkRoomReadAsync`, `SetRoomConversationLabelsAsync` — `tests/client/Nx.Socket.Tests/SocketSessionRequestOptionsTests.cs:66-87` (helper `CaptureAsync` at `:89-110`). That test covers the retry mode but not the timeout, and not `AddRoomMembersAsync`, `DeleteConversationLabelAsync`, `SetTypingAsync`, `SignOutSessionAsync`, `ChangeOwnPasswordAsync`, `AcknowledgePrivacyNoticeAsync`.
- Verified: `SendMutationAsync` already guards `ObjectDisposedException.ThrowIf(_disposed, this)` first (`SocketSession.cs:270`), so the inlined guard is redundant after conversion. Existing disposed-session test: `tests/client/Nx.Socket.Tests/SocketSessionIdentityTests.cs:108-117`.
- Verified: structural tests read production source with `File.ReadAllText` under `RepositoryLayout.Root` (example `tests/architecture/Nx.Architecture.Tests/OmnichannelHandlerReplyStructureTests.cs:14-60`).
- Suspected: none. (The converted call sites use capturing lambdas exactly like the 30+ existing `SendMutationAsync` callers, so no new allocation class is introduced; do not claim an allocation improvement.)

## Tasks

1. In `client/Nx.Socket/Session/SocketSession.cs`, extend the private helper with an optional timeout, keeping all existing callers source-compatible:
   `private async Task<OpStatus> SendMutationAsync<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] TRequest>(Action<TRequest> populate, CancellationToken ct, int timeoutMs = DefaultRequestTimeoutMs)` and pass `timeoutMs` to `this.RequestAsync<MutationResult>(lease.Value, timeoutMs, ct)`. No other change to its body.
2. Convert the twelve methods listed in Findings so each becomes an expression-bodied or two-line `Task<OpStatus>` method (drop `async`, drop the manual `ObjectDisposedException.ThrowIf`, `PacketFactory`, `using MutationResult`), preserving public signatures, XML docs / `<inheritdoc />`, argument null-coalescing and field assignments exactly:
   - `JoinPublicChannelAsync` → `this.SendMutationAsync<JoinPublicChannel>(p => p.RoomId = roomId, ct)`
   - `AddRoomMembersAsync` → populate `RoomId` and `MemberIds = memberIds ?? []`
   - `LeaveRoomAsync` → `RoomId`
   - `MarkRoomReadAsync` → `RoomId`, `UpToRoomSeq`
   - `DeleteConversationLabelAsync` → `LabelId`
   - `SetRoomConversationLabelsAsync` → `RoomId`, `LabelIds = labelIds ?? []`
   - `SetTypingAsync` → `this.SendMutationAsync<SetTyping>(p => PopulateSetTyping(p, roomId, isTyping), ct)` (keep `PopulateSetTyping`; the existing test uses it)
   - `SignOutSessionAsync` → `this.SendMutationAsync<SignOutSession>(p => PopulateSignOutSession(p, allDevices), ct, SignOutTimeoutMs)` (keep the 3 000 ms timeout; keep `PopulateSignOutSession`)
   - `RemoveRoomMemberAsync` → `RoomId`, `TargetMemberId`; `SetRoomMemberRoleAsync` → `RoomId`, `TargetMemberId`, `Role` (in `SocketSession.ChatManagement.cs`)
   - `ChangeOwnPasswordAsync` → same three assignments, `?? string.Empty` preserved
XX   Remove `using` directives that become unused (e.g. `Nalix.Codec.Pooling` only where no `PacketFactory` remains in that file; `Chat.cs` and `Identity.cs` still use it for reply-bearing calls, `Presence.cs` still uses it only if `GetRoomReadStatesAsync` needs it — it does not, so check and remove). Build is warnings-as-errors, so unused usings must go.
3. Extend `tests/client/Nx.Socket.Tests/SocketSessionRequestOptionsTests.cs` (behaviour lock, reusing `CaptureAsync`):
   - Add `s => s.AddRoomMembersAsync(id, [Guid.CreateVersion7()])`, `s => s.DeleteConversationLabelAsync(id)`, `s => s.SetTypingAsync(id, true)`, `s => s.SignOutSessionAsync()`, `s => s.ChangeOwnPasswordAsync("a", "b")`, `s => s.AcknowledgePrivacyNoticeAsync(1)`, `s => s.RemoveRoomMemberAsync(id, Guid.CreateVersion7())`, `s => s.SetRoomMemberRoleAsync(id, Guid.CreateVersion7(), role)` (use any valid `RoomMemberRole` value) to the array in `NonIdempotentCalls_FailFastButNeverRetry` (fail-fast, no retry, observer reached).
   - New `[Fact] MutationCalls_UseDefaultTimeoutExceptSignOut`: for the calls above except sign-out assert `RequestOptions.TimeoutMs == 10_000`; for `SignOutSessionAsync` assert `TimeoutMs == 3_000`. (`CaptureAsync` returns the captured `RequestOptions`; `TimeoutMs` is already asserted at `:21`.)
   - New `[Fact] ConvertedMutationCalls_OnDisposedSession_ThrowObjectDisposed`: dispose a `SocketSession` built like `CaptureAsync` does, then assert each converted call throws `ObjectDisposedException` via `Assert.ThrowsAsync<ObjectDisposedException>` (proves removing the inline guard lost nothing).
4. Create `tests/architecture/Nx.Architecture.Tests/SocketSessionRequestPlumbingStructureTests.cs` (namespace `Nx.Architecture.Tests`, 2-line header, style of `OmnichannelHandlerReplyStructureTests`) scanning `client/Nx.Socket/Session/SocketSession*.cs`:
   - `SocketSessionPartials_DoNotHandInlineMutationRequests`: for every file except `SocketSession.cs` (no allow-list), fail if the text contains `RequestAsync<MutationResult>` or `using MutationResult`; message names file and line.
   - `SocketSession_SingleMutationHelperOwnsTheMutationResultRequest`: `SocketSession.cs` contains `RequestAsync<MutationResult>` exactly once (helper) and declares `SendMutationAsync` with a `timeoutMs` parameter.
   These fail if any of the twelve inlined bodies (or a new one) comes back.

## Constraints

- Skills: `csharp-aot` (explicit types, no `var`, `this.` on instance members, 2-line PPN header, Native AOT/trim-safe: keep the `[DynamicallyAccessedMembers]` annotation on `TRequest`), `testing`, `do-not-do`, `review-gates`, `nalix-core`.
- Behaviour must be byte-for-byte identical on the wire: same opcodes, same timeouts (10 000 ms; 3 000 ms for sign-out), `RequestRetryMode.None`. The plausible wrong fix is routing sign-out through the default timeout (a hung server would then block logout 10 s) or switching any of these to `RequestIdempotentAsync` (retrying non-idempotent mutations such as `AddRoomMembers`/`ChangeOwnPassword` is unsafe).
- Do not edit `SocketSession.Tags.cs` or interfaces in `client/Nx.Socket/Abstractions/`.
- Owner decision: do NOT add any per-file line-count pin or cap, and no test asserting a file's size; the guard is structural (forbidden pattern + required single helper) only.
- No wire contract, manifest, schema or migration change; `WireProtocol.Version` stays 1. Logout behaviour is unchanged (this does not touch local data).
- No new partial files on `SocketSession`; no new types in `client/`.
- Executors have no Docker; only the unit/architecture tests below run locally. Never skip or weaken a test.
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue, not an ad-hoc change.

## Definition of done

- [ ] `grep -c "RequestAsync<MutationResult>"` over `client/Nx.Socket/Session/SocketSession.Chat.cs`, `SocketSession.Presence.cs`, `SocketSession.Identity.cs` is 0 each, and `SocketSession.cs` contains it exactly once.
- [ ] `SendMutationAsync` has the signature `(Action<TRequest> populate, CancellationToken ct, int timeoutMs = DefaultRequestTimeoutMs)`; `SignOutSessionAsync` passes `SignOutTimeoutMs`.
- [ ] `SocketSessionRequestOptionsTests.MutationCalls_UseDefaultTimeoutExceptSignOut` passes: `TimeoutMs == 10_000` for the eleven default-timeout calls and `== 3_000` for `SignOutSessionAsync`.
- [ ] `SocketSessionRequestOptionsTests.NonIdempotentCalls_FailFastButNeverRetry` passes with the eight added calls (`FailOnDirective == true`, `RetryOnRejection == false`, `RetryCount == 0`).
- [ ] `SocketSessionRequestOptionsTests.ConvertedMutationCalls_OnDisposedSession_ThrowObjectDisposed` passes.
- [ ] `SocketSessionRequestPlumbingStructureTests` (two facts above) pass, and temporarily re-adding `using MutationResult reply = await this.RequestAsync<MutationResult>(...)` to `SocketSession.Presence.cs` makes `SocketSessionPartials_DoNotHandInlineMutationRequests` fail (verify once locally, then revert).
- [ ] All existing `tests/client/Nx.Socket.Tests` pass unchanged (including `SocketSessionPresenceTests`, `SocketSessionIdentityTests`).
- [ ] All Verification commands exit `0` with `0 Warning(s), 0 Error(s)`.

## Verification

```pwsh
# Run sequentially — never run dotnet build/test in parallel, and target .csproj directly:
dotnet build client/Nx.Socket/Nx.Socket.csproj -c Release
dotnet test tests/client/Nx.Socket.Tests/Nx.Socket.Tests.csproj -c Release --verbosity minimal
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
```

## Out of scope

- Reply-bearing requests (`RequestPooledAsync` conversions of `using XReply reply = await this.SendAsync/RequestAsync`), `PushDeviceSocketClient`, and the `ISocketSession`/`IRateLimitSignal` surfaces.
- Allocation work (capturing-lambda removal / `TState` overloads), reconnect logic in `client/Nx.Client.Sessions`, any wire contract, golden manifest, migration or UI change.
