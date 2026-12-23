# 488 — "New members may see history: off" holds for every way into a room, from the first moment

> **Type:** fix
> **Scope:** chat
> **Depends on:** none (487 and 489 run in parallel; 487 also edits `server/Nx.Infrastructure/Persistence/Chat/**` and `InMemoryChatStore*`, in other files and members: keep your hunks small)
> **Declared paths:**
> - `server/Nx.Application/Chat/{RoomMembershipService,RoomInvitationService}.cs`
> - `server/Nx.Abstractions/Persistence/Chat/{IRoomStore,IRoomPreferenceStore,RoomInvitationAcceptResult}.cs`
> - `server/Nx.Domain/Chat/RoomMemberRecord.cs`
> - `server/Nx.Infrastructure/Persistence/Chat/{RoomMembershipSql,RoomInvitationSql,RoomPreferenceSql,ChatSessionQueries,PostgresRoomStore,PostgresRoomInvitationStore,PostgresRoomPreferenceStore}.cs`
> - `server/Nx.Infrastructure/Persistence/OrganizationUnits/**`
> - `tests/server/**`

Read the `chat-rules`, `postgres-and-tenancy` and `testing` skills first.

## Findings

Read in the code of `origin/master`, not reproduced. Confirm each with a failing test first.

1. **Automatic groups ignore the setting.** `OrganizationUnitSql.ReconcileInsertRoomMembers` adds a member to the group of a class, campus or team without `cleared_before_seq`, which defaults to 0. With "new members may see history" off, somebody assigned later reads the whole past. The decision that introduced these groups (prompt 164, D8) says the room's rule applies as for any new member.
2. **Joining a public channel ignores it too** (`PostgresRoomStore.JoinPublicChannelAsync`).
3. **Adding members and accepting an invitation apply it too late.** `RoomMembershipService.AddRoomMembersAsync` reads the room, commits the new members, and then clears their history in a second transaction up to the sequence it read at the start. A message sent in between stays visible to them. If the second transaction fails or the caller goes away, they see everything, for good: repeating the call adds nobody, so nothing is cleared. `RoomInvitationService.RespondRoomInvitationAsync` has the same second transaction.

## Tasks

1. The statement that inserts a `room_member` row for an existing room also sets `cleared_before_seq`: the room's `last_seq` when the room does not allow history for new members, otherwise 0. Both values come from the room row locked in the same transaction. Apply it to adding members, joining a public channel, accepting an invitation and the reconcile of a unit's group.
2. A member who is already in the room keeps their own `cleared_before_seq` (`ON CONFLICT DO NOTHING` stays).
3. Remove what this replaces: the second transaction in both services, `ClearRoomHistoryForMembersAsync` with its SQL and double if nothing else calls it, and fields of the accept result that nobody reads any more.
4. Check the other writers of `room_member` (creating a channel, a direct room, a unit's group): a room that starts empty needs no change; say so in the PR for each.
5. Check what reads `cleared_before_seq` together with this setting (retention purge, unread count, room list preview) and add a test where the new rows change its result. A member who joins an automatic group with history off must not start with an unread count for messages they cannot see.

## Constraints

- No migration, no wire change, no client change. Members who joined before this change keep what they see now: do not rewrite existing rows.
- No additional round trip or lock: the room row is already locked on each of these paths. If one of them does not lock it, take the values inside the insert statement in a way that cannot miss a concurrent send, and say how.
- Every query carries `organization_id`.

## Definition of done

- [ ] Integration tests for all four ways in, with the setting off and on: with it off the new member syncs none of the earlier messages and all of the later ones; with it on they sync all.
- [ ] A race test: a message committed while members are being added is either before the join and hidden, or after it and visible. It fails on the old code.
- [ ] A test that a repeated add or a repeated unit assignment does not change the `cleared_before_seq` of a member who is already in.
- [ ] `Nx.Application.Tests` and `Nx.Architecture.Tests` pass. Tests that pinned the second transaction are changed to pin the outcome, or removed when nothing is left to assert.

## Verification

Build each changed `.csproj` and run the two test projects above, one `dotnet` command at a time, with the flags in `AGENTS.md`. Without Docker, run the integration tests you add against a local PostgreSQL if you can, and say what only CI ran.

## Out of scope

- The push of changed messages to members who may not see them (487).
- Any change to who may set the option, or to its default.
