# 597: two administrators do not undo each other's member changes

**Type:** fix (contracts, server, admin portal)
**Scope:** saving the members of a unit, and editing a member's name and e-mail.
**Depends on:** nothing open. Prompt 596 changes other pages of the portal.
**Declared paths:**
- `contracts/Nx.Contracts.Identity/Units/`, `contracts/Nx.Contracts.Identity/Members/C2S/UpdateMemberByAdmin.cs`
- `server/Nx.Abstractions/`, `server/Nx.Application/Identity/`, `server/Nx.Handlers/Identity/`, `server/Nx.Infrastructure/Persistence/OrganizationUnits/`, `server/Nx.Infrastructure/Persistence/Identity/`
- `socket/Nx.Socket/Abstractions/`, `socket/Nx.Socket/Identity/`
- `wasm/Nx.Web.ViewModels/`, `wasm/Nx.Web/Pages/UnitMembers.razor`, `wasm/Nx.Web/Resources/`
- `tests/contracts/`, `tests/server/`, `tests/socket/`, `tests/wasm/`, `tests/app/Nx.UI.Tests/Composer/ClientGuardCoverageTests.cs`
- `docs/execution/597-administrators-do-not-undo-each-other.md`

## Findings

1. `SetOrganizationUnitMembers` carries the complete list the page was loaded with plus the edits. The store deletes everyone who is not in it and takes them out of the unit's room. Administrator A opens a unit, B adds X and saves, A removes Y and saves: X is out of the class and its room. The other way round, A brings back people B removed. The page says only "removed 2".
2. `MemberEditDialog` always sends name and e-mail as they were when the list was loaded. A changes only the name of X after B corrected the e-mail: the old address is written back, X cannot sign in with the right one, and the audit log says A changed it.
3. A custom role with `organization.unit.manage` alone is offered the unit page, the server lets it read and set the members, but the page also needs the administrator's list of members and shows "no permission" with a "Try again" that can never help.

Prompt 515 solved this for roles and their grants only and left units out.

## Decided

- Units: the command carries members to add and members to remove, not the wanted list. The store applies both under the lock it has. Adding who is in and removing who is not changes nothing and is no error. The same member in both lists is invalid. The cap holds for the resulting set and is judged inside the transaction; the packet bounds stay at 5000 for the two lists together. The answer counts what really changed. After a save the page loads the unit again.
- No old shape stays: there is no released client. Follow the skill for the opcode and the golden files.
- Member edit: the page sends only what the administrator changed; an empty field means "leave as it is". Both empty is invalid. The stored value is read and written so that a change at the same moment to the other field survives: write only the columns that change. The audit row names only the changed fields.
- A field that both changed: the later one wins, as today.
- Unit page without the administrator's list: names come from the member search and the profiles, page by page; a member whose name cannot be read is listed with a neutral text, counts, and is never dropped by a save. A role that may not search members sees the present ones and cannot add.

## Definition of done

- [ ] On PostgreSQL with two administrators: the case of finding 1 in both directions ends with X in and Y out, in the unit and in its room, and the invitations and room events are those of the real change only.
- [ ] The cap at the limit, one above, and with a removal in the same command.
- [ ] The case of finding 2 keeps the corrected e-mail, also when both commands run at once; the audit rows are right.
- [ ] Through a real WebSocket: both commands, a refused role and another organization.
- [ ] The unit page for a role with only `organization.unit.manage`, and with it plus `organization.member.read`: loads, searches, saves, and keeps a member without a name.
- [ ] Every other caller of the two commands is adapted. Each rule fails a test when it is taken out; list the breaks you tried.

## Constraints

- `AGENTS.md` D5, D7, D9, D10, D12. Skills `wire-and-handlers`, `postgres-and-tenancy`, `identity-and-privacy`, `admin-portal`, `testing`.
- Keep the lock order of the store: unit, room, members.

## Verification

`tests/contracts/Nx.Contracts.Tests`, `tests/server/Nx.Application.Tests`, `tests/server/Nx.Host.Tests`, `tests/socket/Nx.Socket.Tests`, `tests/wasm/Nx.Web.Tests`, `tests/app/Nx.UI.Tests`, `tests/architecture/Nx.Architecture.Tests`, builds of `server/Nx.Host` and the portal.

## Out of scope

- Live updates of the member and unit pages; other lists of the portal.
