# 367 — Split chat management handlers by service

> **Type:** refactor
> **Scope:** `server/handlers`
> **Depends on:** none
> **Declared paths:**
> - `server/Nx.Handlers/Chat/ChatManagementHandlers.cs`
> - `server/Nx.Handlers/Chat/ChatModerationHandlers.cs`
> - `server/Nx.Handlers/Chat/ChatPreferenceHandlers.cs`
> - `server/Nx.Handlers/Chat/ChatBoardHandlers.cs`
> - `server/Nx.Host/Composition/HandlerRegistration.cs`
> - `tests/server/Nx.Host.Tests/ChatHandlerUnauthorizedReplyTests.cs`
> - `tests/architecture/Nx.Architecture.Tests/ChatHandlerReplyStructureTests.cs`
> - `tests/architecture/Nx.Architecture.Tests/ChatHandlerStructureTests.cs`
> - `tests/architecture/Nx.Architecture.Tests/HideMessageForMeStructureTests.cs`
> - `tests/architecture/Nx.Architecture.Tests/RoomSharingBlockedStructureTests.cs`

## Context

`ChatManagementHandlers` is one packet controller over three services (`IRoomModerationService`, `IRoomPreferenceService`, `IRoomBoardService`). Every handler uses exactly one of them, so the class is three controllers in one file.

## Findings

- Verified: the class has 17 packet handlers, each declared with opcode, permission, encryption, rate limit and timeout attributes.
- Verified: it is registered once in `HandlerRegistration.cs` through `MapHandlers`.
- Verified: `ChatHandlerUnauthorizedReplyTests` constructs it in five places, and four architecture test files read it by file name.
- Suspected: the `[PacketHandler]` name must be unique per class. Follow the naming of the other chat handler classes.

## Tasks

1. Create `ChatModerationHandlers`, `ChatPreferenceHandlers` and `ChatBoardHandlers`; each takes one service and the connection registry. Move every handler to the class of the service it calls, with attributes and documentation unchanged. Delete `ChatManagementHandlers.cs`.
2. Register the three classes in `HandlerRegistration.cs` in place of the old one.
3. Update `ChatHandlerUnauthorizedReplyTests` to construct the matching class.
4. In the four architecture files keep rules that cover all handler classes and update their file lists. Delete tests that only pin the text of one handler when a behaviour test covers it, and list them in the PR.

## Constraints

- `nalix-core`, `chat-domain`, `testing`, `do-not-do`.
- Opcodes, permissions, rate limits, timeouts, reply shapes and the unauthorized replies do not change. No packet or manifest file changes.
- Plausible wrong fixes: partial classes of one controller; a common base class.
- Before opening the PR, fetch `origin/master`; if it moved, merge it into the branch (no rebase) and verify again.
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue, not an ad-hoc change.

## Definition of done

- [ ] `git grep -n "ChatManagementHandlers" -- server tests` prints nothing.
- [ ] The PR lists the 17 opcodes with their attributes before and after, with no difference.
- [ ] Each new class has exactly one service dependency besides the registry.
- [ ] Every `Verification` command exits `0` with `0 Warning(s), 0 Error(s)`.

## Verification

```pwsh
dotnet build server/Nx.Host/Nx.Host.csproj -c Release
dotnet test tests/server/Nx.Host.Tests/Nx.Host.Tests.csproj -c Release --verbosity minimal
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
```

## Out of scope

- The services, the other handler classes, and any change of behaviour.
