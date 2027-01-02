# 887 — Files, search and message acts leave the service of the rooms

> **Type:** refactor
> **Scope:** `client`
> **Depends on:** 885 merged. The portal prompts 837-842 run at the same time and edit only `wasm/` and its tests.
> **Declared paths:**
> - `ui/Nx.UI.Core/Rooms/**`, `ui/Nx.UI.Core/Messages/**`, `ui/Nx.UI.Core/Workspace/Abstractions/IWorkspaceSession.cs`
> - `app/Nx.Shell/Services/**`
> - `ui/Nx.UI.ViewModels/**`, `ui/Nx.UI.Components/**`: only what names a moved member or port
> - `tests/app/**`, `tests/architecture/Nx.Architecture.Tests/**`
> - `.agents/skills/{avalonia-client,chat-rules,testing}/**`

**Skills:** `avalonia-client`, `chat-rules`, `testing`, `csharp-conventions`.

## Context

The owner asked on 2027-01-02 for a second round of refactoring: clear names, one place for one thing, a project that is easy to extend. Seven readers went through the repository at `27fb6de8a`, and a second reader checked every proposal in the code. Somebody who looks for "send a file" or "search" finds it in the service that manages rooms, and every change of one of them edits the same class.

## Work

Lines and numbers are those of `27fb6de8a`; find a member by its name. Where "What is wrong" and "Do" differ, "Do" holds. One commit for each part.

### 1. RoomManagementSessionService and its port mix rooms, messages, board and files (CB06)

**What is wrong.** app/Nx.Shell/Services/Rooms/RoomManagementSessionService.cs (358 lines) and ui/Nx.UI.Core/Rooms/Abstractions/IRoomManagementWorkspaceSession.cs (141 lines); the class's own summary lists 'group/DM management, preferences, search, board items, mutual groups, and S3 attachments'. Jobs: (1) members, profile, policies, delete; (2) preferences and clear history; (3) messages: hide, pin, search, page of history; (4) board items; (5) sending attachments; (6) object download (DownloadObjectBytesAsync, IsObjectCachedLocally, TryReadCachedObjectBytesAsync). For 3 and 5 it only builds MessageSearchSessionService and AttachmentSessionService and forwards, so one call passes session, management service and attachment service. A developer who looks for 'send a file' finds it under room management.

**Checked by a second reader.** The mix is real and the service only forwards to two inner services. But the port is already partly split: IRoomBoardWorkspaceSession, IObjectStorageWorkspaceSession and IRoomPreferenceWorkspaceSession exist and IRoomManagementWorkspaceSession inherits them. So IStoredObjectReader would be a second word for an existing port. IMessageHistoryWorkspaceSession would stand beside IRoomHistoryWorkspaceSession, which only announces removals.

**Do.** IRoomManagementWorkspaceSession stops inheriting the three ports; IWorkspaceSession names them directly. Move send, repeat and forward of attachments to a port IAttachmentWorkspaceSession in Messages/Abstractions, implemented by AttachmentSessionService. Move search, LoadRoomHistory and LoadRoomHistoryAround to IMessageSearchWorkspaceSession, implemented by MessageSearchSessionService. Hide and pin go to the existing IChatMessageActionWorkspaceSession. SocketWorkspaceSession owns both services. Keep the hooks TakeHistoryAsync and the member names in the session. The empty events leave with IRoomPreferenceWorkspaceSession, which the session implements itself. Do it before CB01.

**Mind.** Do it together with or directly before CB01, otherwise the same lines move twice. Only 7 files name the port itself; the rest call through the session, hence the estimate.

## Constraints

- Behaviour stays as it is, except where a part says that a fault is repaired. A repaired fault gets a test that fails without the repair.
- No packet, opcode, stored value, text a person reads, environment variable or applied migration changes unless a part says so.
- Wrong: a wrapper, alias or second name that keeps the old form alive beside the new one.
- Wrong: widening a part because more could be improved. Write further ideas in the pull request.
- A part whose evidence no longer holds is left out, and the pull request says why.
- No test is deleted or weakened unless a part says so. Instructions in `.agents/skills` that become wrong are corrected in the same pull request.
- One port for each commit, moved unchanged first and tidied afterwards.
- Sending, sending again and forwarding of files keep their order, their stored unsent rows and their idempotent ids; the tests that hold this are named in the pull request.
- What the session adds to a forward (names of members, taking a page of history into the room) stays and stays where it happens once.
- Each service is made and disposed once, and at the same moment of sign-in, sign-out and closing of the local data as today.
- A view model that needs only one of the new ports still gets the session; narrowing that is a later prompt.
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue, not an ad-hoc change.

## Definition of done

- [ ] Each part is done as written, or the pull request names what was left out and why
- [ ] `RoomManagementSessionService` holds only members, profile, policies, deletion, preferences and clearing of history, or the pull request says what else stays and why
- [ ] No event with an empty `add` and `remove` is left in these services, and a test fails when one comes back in `app/Nx.Shell/Services`
- [ ] The test projects of every changed project and the architecture tests pass on the final code; the pull request names what only CI can run
- [ ] No new member, type or file is unused, and no old name is left: `git grep` for each name that went finds nothing outside `docs/execution/`

## Verification

Build each changed project and run its test project with `-c Release`, one command at a time, then `tests/architecture/Nx.Architecture.Tests`. Without Docker add `--filter "Category!=Integration"` and say so.

## Out of scope

- The other parts of this round; they have prompts of their own. Everything under `wasm/` and `tests/wasm/` unless a part names a file there.
