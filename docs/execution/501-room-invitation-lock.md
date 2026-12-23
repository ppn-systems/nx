# 501 — A room invitation is written under the room lock

> **Type:** fix
> **Scope:** server chat, room invitations
> **Depends on:** nothing open
> **Declared paths:**
> - `server/Nx.Infrastructure/Persistence/Chat/RoomInvitationSql.cs`, `server/Nx.Infrastructure/Persistence/Chat/PostgresRoomInvitationStore.cs`
> - `server/Nx.Abstractions/Persistence/Chat/IRoomInvitationStore.cs`
> - `server/Nx.Application/Chat/RoomInvitationService.cs`
> - `tests/server/Nx.Application.Tests/**` (invitation tests only), `tests/server/Nx.Server.TestDoubles/InMemoryChatStore.Contacts.cs`, `tests/server/Nx.Host.Tests/Realtime/RoomJoinRaceTests.cs`

Read the `chat-rules`, `postgres-and-tenancy` and `testing` skills first.

## Findings

Read in the code on `master`; confirm each with a failing test before the fix.

1. `RoomInvitationService.SendRoomInvitationAsync` reads "is the invitee already a member" and the state of the room first, and `RoomInvitationSql.InsertRoomInvitation` writes later in a transaction of its own that looks at neither.
2. Every join settles the pending invitations of the joining member under the room row lock (`SettleRoomInvitationsOfJoiningMembers`). A join that commits between the read and the insert of finding 1 finds nothing to settle, and the invitation is then written for somebody who is already in the room. It stays pending in their list.
3. The same gap lets an invitation be written for a room that was archived in between.

## Tasks

1. The insert runs in a transaction that first takes the room row lock, in the lock order the other membership writers use (room, invitation, room_member). Under it the store writes nothing when the room is missing or archived, or the invitee is a member.
2. The store's answer lets the service tell these cases and "already invited" apart. The service returns the same `OpStatus` as its own checks give for that case today, and sends no push when nothing was written.
3. Keep the checks before the write only where they decide something the store does not. Do not read the same fact twice without a reason; say in the PR what you removed.
4. The in-memory double behaves the same.

## Constraints

- No wire, contract, client or schema change. Prefer one round trip more to a clever statement, and say in the PR how many round trips a send costs before and after.
- Who may invite does not change, and neither does what happens to an invitation when its sender leaves or loses the right.

## Definition of done

- [ ] An integration test with two connections: the join holds the room lock while the invitation is sent; after both finish the invitee is a member and has no pending invitation. It fails on `master`
- [ ] The same for a room archived in between
- [ ] Tests for already a member, already invited, archived and another organization's room, against the double and PostgreSQL
- [ ] A test that no push is sent when nothing was written
- [ ] The PR lists which new tests fail on `master`
- [ ] Every command below exits `0`, or the PR names what this environment cannot run

## Verification

Build and test `tests/server/Nx.Application.Tests`, `tests/server/Nx.Host.Tests` and `tests/architecture/Nx.Architecture.Tests` as `AGENTS.md` describes. PostgreSQL 16 binaries may be in `/usr/lib/postgresql/16/bin`; use them to run the integration tests locally when there is no Docker.

## Out of scope

- Unread counts and other chat SQL (PR 658 is open there); limits on how many invitations one member sends.
