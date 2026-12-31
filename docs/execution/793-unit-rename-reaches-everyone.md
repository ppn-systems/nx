# 793 — A renamed unit reaches every member

> **Type:** fix
> **Scope:** server identity
> **Depends on:** none. 784 (#1031) does the same in `RoomModerationService`; 787 shortens server tests beside this one
> **Declared paths:**
> - `server/Nx.Application/Identity/OrganizationUnitService.cs`
> - `tests/server/Nx.Application.Tests/OrganizationUnit*Tests.cs`

Read the `chat-rules`, `csharp-conventions` and `testing` skills first.

## Finding (review of #1031, read at `3309fa4f`)

`OrganizationUnitService` (118-131, rename of a unit) publishes after the commit, in a loop over the members, with the caller's token through `SafeAsync` (364), which does not catch a cancellation. A connection that drops then leaves the remaining members with the old name of the room until their next sync.

## Tasks

1. After the commit the loop uses `CancellationToken.None`.
2. Look through the file for any other publish after a commit that takes the caller's token, and change it the same way. A cancellation before the commit still stops the work.

## Definition of done

- [ ] One short test for the rename, which fails without the change
- [ ] The existing tests of the service pass unedited
- [ ] Every command below exits `0`

## Verification

Build and test `tests/server/Nx.Application.Tests` and `tests/architecture/Nx.Architecture.Tests`.

## Out of scope

- One event for all members instead of one each; other services.
