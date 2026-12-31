# 784 — A saved room change reaches every member

> **Type:** fix
> **Scope:** server chat
> **Depends on:** none. 778, 779, 780, 781, 782, 783 run beside this one and share no file with it; 751, 762, 764, 765, 772, 774 and 777 are in flight
> **Declared paths:**
> - `server/Nx.Application/Chat/RoomModerationService.cs`
> - a new test class beside the named ones, if a new test fits none of them

Read the `chat-rules`, `wire-and-handlers`, `csharp-conventions` and `testing` skills first.

Part of the refactoring and performance work the owner asked for on 2026-12-31. The numbers were measured on a throwaway PostgreSQL 16 with 100,000 conversations and 930,000 chat messages, or counted in the code; check them before you build on them.

## Findings (read at `d49a80e6`)

- **Where:** server/Nx.Application/Chat/RoomModerationService.cs:448-464 (callers at about 250, 301, 345); server/Nx.Application/Chat/RoomAdministrationService.cs:306-319; server/Nx.Application/Identity/OrganizationUnitService.cs:118-131
- **What:** NotifyRoomMembersMetadataUpdatedAsync reads every member row with ListRoomMembersAsync and then awaits PublishRoomListChangedAsync per member, each renting, serializing and multicasting the same RoomListChangedEvent to that member's group. RoomAdministrationService.PublishAsync repeats the loop, and OrganizationUnitService loops over the affected members it already has. A room group exists and ChatRealtimeNotifier.PublishRoomMembersChangedAsync (line 108) already sends one packet to it. RoomModerationService also passes the request token into the loop after the commit, so a cancelled request leaves the remaining members without the event.
- **Checked by a second reader:** Low value; a simplification plus one small correctness fix. Per room setting change it saves one member read and N-1 serializations and queued sends, but not the N client room syncs, which cost more. Add PublishRoomMetadataChangedAsync to the room group and use it with CancellationToken.None in the three places; keep the per-member calls for Joined, Left, RoomDeleted and the personal notify level. Production about -35/+30. The new method on IChatRealtimeNotifier must also be added to about nine hand-written test doubles, and RoomSharingBlockedServiceTests, RoomAdministrationServiceTests.EveryMemberHearsOfAChange and OrganizationUnitServiceTests change. Cheaper alternative with most of the benefit: only replace the request token by CancellationToken.None in RoomModerationService. The section Change below decides where the two differ.

## Goal

once a room change is saved, every member is told, even if the admin's request is cancelled.

## Change

`NotifyRoomMembersMetadataUpdatedAsync` reads and publishes with `CancellationToken.None`, as other notices after a commit do.

## Definition of done

- [ ] Measured before and after, in the PR: nothing; this is a correctness fix.
- [ ] These tests pass unchanged: RoomSharingBlockedServiceTests, RoomActorGuardTests.
- [ ] New tests, each of which fails without the change: cancel right after the save; all members still get the event.
- [ ] No test asserts milliseconds. Few and short tests: no case that another test already proves, no test of a constant or of its own set-up
- [ ] No migration, no change of a packet, a permission, a retention period or an owner decision. If one is needed, open a `blocked` issue
- [ ] Every command below exits `0`

## Verification

Build and test `tests/server/Nx.Application.Tests`, and `tests/architecture/Nx.Architecture.Tests`. A script that fills a database for the measurement stays outside the repository; its SQL goes into the PR. PostgreSQL 18 is what the servers run; say which version you measured on.

## Out of scope

- Other findings you meet on the way: name them in the PR in one line each.
