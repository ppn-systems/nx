# 356 — Extract attachment resolution out of `RoomMessagingService.SendMessageAsync`

> **Type:** refactor
> **Scope:** `server/chat`, application layer only. No behaviour, SQL, contract or wire change.
> **Depends on:** none
> **Declared paths:**
> - `server/Nx.Application/Chat/RoomMessagingService.cs`
> - `server/Nx.Application/Chat/MessageAttachmentResolver.cs`
> - `tests/architecture/Nx.Architecture.Tests/AttachmentForwardStructureTests.cs`
> - `tests/architecture/Nx.Architecture.Tests/MessageSendPipelineStructureTests.cs`

## Context

`SendMessageAsync` validates the command, authorizes the sender, validates mentions, resolves an attachment (including cross-room forward authorization and object cloning), appends the message and fans it out. Attachment resolution is a separate responsibility with its own port (`IStorageObjectStore`), its own domain policy and its own reasons to change. This prompt moves it to one collaborator, so the send method reads as a sequence of steps. Behaviour stays identical.

## Findings

- Verified: the attachment block starts at `StorageObjectRecord? attachmentObj = null;` and ends before `string effectiveBody` in `server/Nx.Application/Chat/RoomMessagingService.cs`. It is the only user of `_storageStore` in that file.
- Verified: the block reads `_roomAccessStore.GetRoomWithMembershipAsync` for the source room, evaluates `AttachmentForwardPolicy.Evaluate`, and uses `ClientMessageId` as the clone id so a retry reuses the clone row.
- Verified: `RoomMessagingService` is constructed by `server/Nx.Host/Composition/ChatComposition.cs:62` and by several test helpers with `IStorageObjectStore?` as a parameter. `TypingHotPathStructureTests` pins that composition line.
- Verified: `AttachmentForwardStructureTests.ForwardPath_IsNotTextOnlyAndServiceUsesPolicy` requires `AttachmentForwardPolicy.Evaluate` in `RoomMessagingService.cs`; it must follow the code to the new file.
- Verified: `RoomAccessSingleLookupStructureTests` and `TypingHotPathStructureTests` also read `RoomMessagingService.cs`; both must keep passing unchanged.
- Suspected: none.

## Tasks

1. Create `server/Nx.Application/Chat/MessageAttachmentResolver.cs` with `internal sealed class MessageAttachmentResolver`:
   - constructor `(IRoomAccessStore roomAccessStore, IStorageObjectStore? storageStore, TimeProvider time)`, null-checked except the store;
   - `internal readonly record struct MessageAttachmentResolution(OpStatus Status, StorageObjectRecord? Attachment)` in the same file;
   - `Task<MessageAttachmentResolution> ResolveAsync(RequestContext context, SendMessageCommand command, CancellationToken ct)`. No attachment on the command returns `Ok` with `null`, without a store call.
   - Split the body into private methods: the forward branch (authorize, clone, verify the clone) and the mapping of `AttachmentForwardDecision` to `OpStatus`. Move the existing comments with their code.
2. In `RoomMessagingService`, keep the public constructor signature. Build the resolver in the constructor, drop the `_storageStore` field, and replace the block with one `ResolveAsync` call that returns early when `Status` is not `Ok`.
3. In the same file, extract the `ChatStoreAppendStatus` to `OpStatus` switch into a private static method, keeping the `IDE0072` suppression and its comment.
4. In `AttachmentForwardStructureTests`, point the `AttachmentForwardPolicy.Evaluate` assertion at `MessageAttachmentResolver.cs`.
5. Add `MessageSendPipelineStructureTests` with `RoomMessagingService_DelegatesAttachmentResolution`: `RoomMessagingService.cs` contains `ResolveAsync(` and contains none of `CloneCommittedObjectAsync(`, `IsObjectReferencedByMessageAsync(`, `AttachmentForwardPolicy`; the resolver contains no `IRoomTimelineStore` and no `IChatRealtimeNotifier`.

## Constraints

- `chat-domain`: the order of checks and every returned `OpStatus` stay identical. Attachment resolution still runs after mention validation and before the append. A missing object and another organization's object stay indistinguishable (`NotFound`).
- The already-sent check must still run before any clone, so a retry of a committed send writes nothing.
- Plausible wrong fix: injecting the resolver through the constructor. That changes the composition root and every test helper for no gain; the resolver is an implementation detail.
- Do not merge, reorder or remove store calls. That is a behaviour change for a different prompt.
- `csharp-aot`, `do-not-do`: licence header, explicit types, `this.` on methods, no `Nx` type prefix, no line-count pins.
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue.

## Definition of done

- [ ] `MessageSendPipelineStructureTests.RoomMessagingService_DelegatesAttachmentResolution` passes.
- [ ] Every existing test in `Nx.Application.Tests` passes without editing any file under `tests/server`.
- [ ] `RoomAccessSingleLookupStructureTests` and `TypingHotPathStructureTests` pass unchanged.
- [ ] Every `Verification` command exits `0` with `0 Warning(s), 0 Error(s)`.

## Verification

```bash
dotnet build server/Nx.Application/Nx.Application.csproj -c Release
dotnet build server/Nx.Host/Nx.Host.csproj -c Release
dotnet test tests/server/Nx.Application.Tests/Nx.Application.Tests.csproj -c Release --verbosity minimal
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
```

## Out of scope

- `MarkRoomReadAsync`, read receipts, `PostgresRoomTimelineStore`, and combining the storage lookups into one round trip.
