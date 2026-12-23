# 495 — An old invitation never brings a removed member back into a group

> **Type:** fix
> **Scope:** chat
> **Depends on:** 488, 489 (on `master`)
> **Declared paths:**
> - `server/Nx.Infrastructure/Persistence/Chat/**`, `server/Nx.Infrastructure/Persistence/OrganizationUnits/**`, `server/Nx.Infrastructure/Persistence/SqlEnumValues.cs`
> - `server/Nx.Abstractions/Persistence/Chat/**`, `server/Nx.Abstractions/Persistence/OrganizationUnits/**`
> - `server/Nx.Domain/Chat/RoomInvitation*.cs`
> - `server/Nx.Application/Chat/{RoomMembershipService,RoomInvitationService,RoomModerationService}.cs`, `server/Nx.Application/Identity/OrganizationUnitService.cs`
> - `tests/server/**`, `.agents/skills/chat-rules/SKILL.md`

Read the `chat-rules`, `postgres-and-tenancy` and `testing` skills first.

## Finding

Read in the code of `origin/master`, not reproduced. Confirm it with a failing test first.

`room_invitation` rows are written in two places only: when an invitation is sent, and when the invited person answers it. No membership change touches them. So:

1. A moderator invites member B to a private group. B does not answer.
2. Another moderator adds B directly (`AddRoomMembersAsync`). The invitation stays pending, and B's list of invitations still shows a group B is already in.
3. B is removed from the group (`RemoveRoomMemberAsync`).
4. B accepts the old invitation. `AcceptRoomInvitationAsync` checks that it is pending and that the room is not archived, and inserts B as a member again.

Nobody who manages the group agreed to that, and the group's messages reach B again. The same holds for a group filled from an organization unit (`ReconcileInsertRoomMembers` / `ReconcileDeleteRoomMembers`), if an invitation to such a room can exist: check it.

## Tasks

1. Removing a member from a room cancels that member's pending invitation to that room, in the same transaction and under the room row lock that the removal already takes. This holds for every statement that deletes a `room_member` row while the room lives on: removed by a moderator, left by oneself, and the unit reconciliation. This is the guarantee; it must also hold when the invitation was written after the member had joined.
2. Becoming a member in another way (added, joined a public channel, unit reconciliation) settles the member's pending invitation to that room as accepted, in the same transaction.
3. An open list of invitations of that member drops the settled or cancelled entry without a reload by hand. Use the push that answering an invitation already uses, and only when a row really changed.
4. An invitation sent after the removal works as today.
5. Keep the lock order of the other membership writers (room row, then invitation, then `room_member`) and say in the PR how you checked that accept, add and remove cannot deadlock.
6. Add one line on this rule to the `chat-rules` skill.

## Constraints

- No migration, no wire change, no client change. Status 4 (cancelled) exists in the schema; use the contract enum's value for it. If the contract has none, stop at that point and say so in the PR instead of adding a wire value.
- No extra round trip for a send. For a membership change, put the statement into an existing batch where there is one; at most one more round trip otherwise, and update a round-trip pin only with a reason in the PR.
- Every statement filters by `organization_id`.
- Do not add a check of the inviter's present rights at accept time: that is a product decision. Mention it as a follow-up.

## Definition of done

- [ ] PostgreSQL tests: invited, added, removed, then accept → not found and no `room_member` row; the same with "left"; an invitation written after the join is cancelled by the removal too; invited then added → no pending invitation is listed; a new invitation after the removal can be accepted; another member's invitation to the same room, the same member's invitation to another room, and a second organization are untouched
- [ ] A concurrency test: accept and remove at the same time end in one of the two valid orders, never with a pending invitation and never with a wrong `member_count`
- [ ] Service tests for the push of task 3, sent only when a row changed
- [ ] The PR lists which new tests fail on `master`
- [ ] Every command below exits `0`

## Verification

```bash
dotnet build tests/server/Nx.Application.Tests/Nx.Application.Tests.csproj -c Release -p:EnableSourceLink=false -p:EnableSourceControlManagerQueries=false
dotnet test tests/server/Nx.Application.Tests/Nx.Application.Tests.csproj -c Release --no-build --verbosity minimal --filter "Category!=Integration"
```

Then `tests/server/Nx.Host.Tests` and `tests/architecture/Nx.Architecture.Tests` the same way. Tests that need PostgreSQL run in CI; run them against a local PostgreSQL as well if one is available, and say which ran.

## Out of scope

- A ban list, taking back an invitation by hand, an expiry date for invitations.
- What happens to an invitation when its sender leaves the group or is disabled.
