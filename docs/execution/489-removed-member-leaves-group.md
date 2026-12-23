# 489 — A member removed while their app connects or syncs stops receiving the room

> **Type:** fix
> **Scope:** chat
> **Depends on:** none (487 and 488 run in parallel; 487 also edits `server/Nx.Handlers/Realtime/**`, in the timeline and notifier files: keep your hunks small)
> **Declared paths:**
> - `server/Nx.Application/Chat/{RoomSyncService,ConnectionRoomBinder,RoomMembershipService,RoomInvitationService,RoomModerationService}.cs`, and new files beside them
> - `server/Nx.Application/Identity/OrganizationUnitService.cs`
> - `server/Nx.Abstractions/Realtime/IRealtimeGroupManager.cs`, `server/Nx.Abstractions/Chat/IConnectionRoomBinder.cs`
> - `server/Nx.Handlers/Realtime/{ConnectionGroupMembership,RealtimePublisher}.cs`, and new files beside them
> - `server/Nx.Host/Composition/**`
> - `tests/server/**`

Read the `chat-rules`, `wire-and-handlers`, `identity-and-privacy` and `testing` skills first.

## Finding

Read in the code of `origin/master`, not reproduced. Confirm it with a failing test first.

A connection joins the realtime groups of its member's rooms from a list that was read earlier:

1. `RoomSyncService.SyncRoomsAsync`, and `ConnectionRoomBinder.BindConnectionRoomsAsync` at sign-in, read the member's rooms from PostgreSQL.
2. Now the member is removed from a private room, or leaves it on another device, or is dropped from a unit. That commits, and `RemoveMemberFromRoomGroupAsync` takes the member's connections out of the room's group.
3. The first call continues with its old list and `JoinRoomGroupsAsync` puts the connection back into the group.

Nothing checks again, and `RoomTimelineDispatch` sends to the group without looking at membership. The removed member keeps receiving the full text of new messages of that room until the connection closes. The window is short, but the result is a disclosure that does not heal.

`AddMemberToRoomGroupAsync` after an add or a join has the same shape when the member is removed again at once.

## Tasks

1. After joining, a connection is a member of exactly the groups whose rooms the member still belongs to, whatever ran in between. Either read the membership again after the join and leave what is gone, or record removals where the join can see them (one organization lives on one node, D8). Choose the one that costs less on a reconnect storm and give the reason in the PR. If you read again, use one small query for ids, not a second room list, and only when something was joined.
2. Prove the order: a removal that commits before your check is seen by it, and one that commits later takes the connection out by itself, because its group removal runs after its commit. Check that every path that removes a member (kick, leave, unit reconcile, room dissolved or archived, member disabled or erased) removes from the group after the commit, and that `FindConnectionsByMember` already finds a connection that is being signed in at that point.
3. Close the same gap for `AddMemberToRoomGroupAsync` if the check in task 1 can serve it without a query per member; otherwise state it in the PR as a remaining limit.
4. A room added in the window must not be lost either: a member added while the connection signs in ends up in the group.

## Constraints

- No wire change, no migration, no lock held across a send or a query.
- The joins stay idempotent, and a cancelled or failed check never leaves the connection in a group it had to leave: on doubt, leave it.
- D9: groups carry the organization, as today.

## Definition of done

- [ ] Tests with a store held between its read and its return: for sync and for sign-in, a member removed meanwhile receives nothing sent afterwards. They fail on the old code.
- [ ] The opposite test: a member added meanwhile does receive.
- [ ] A test for each removal path of task 2 that was not already covered.
- [ ] `Nx.Application.Tests`, `Nx.Host.Tests` and `Nx.Architecture.Tests` pass. The PR states the queries added per sign-in and per sync.

## Verification

Build each changed `.csproj` and run the three test projects above, one `dotnet` command at a time, with the flags in `AGENTS.md`. Say what only CI ran.

## Out of scope

- Omnichannel groups, which follow permissions (prompt 481).
- Who receives a changed message (487) and what a new member may read (488).
