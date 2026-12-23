# 524 — Administration of chat rooms in the portal

> **Type:** feat
> **Scope:** chat, admin portal
> **Depends on:** none (yours: migration `0039` if you need one, audit actions `63`–`67`, permission `chat.room.administer`)
> **Declared paths:**
> - `contracts/Nx.Contracts.Chat/**`, `contracts/Nx.Contracts.Identity/Audit/**`
> - `server/**`, `socket/Nx.Socket/**`, `wasm/**`
> - `app/Nx.Shell/**`, `ui/**` (only the texts of changed room events and what a changed contract needs)
> - `tests/**`
> - `.agents/skills/chat-rules/SKILL.md`, `.agents/skills/identity-and-privacy/SKILL.md`

Read the `chat-rules`, `identity-and-privacy`, `admin-portal`, `wire-and-handlers`, `postgres-and-tenancy`, `csharp-conventions` and `testing` skills first.

## Findings (read at `3fd5b8b8`)

1. Rooms are managed only from inside, by their moderators and owner. When the owner of a private channel leaves the school, nobody can appoint another one.
2. `RoomAuthorizer.ResolveAddMembersAccess` answers `NotFound` to an organization admin for a private channel, so that its existence is not disclosed. `ListOverseeRooms` lists channels for people with `compliance.oversee.read`, audited, for reading.
3. The owner decided on 2026-12-23 that an administrator may see the list of rooms, change the room owner, add and remove members, and close unused rooms, without reading messages.
4. Auto-groups (`managed_source`) take their members from units.

## Tasks

1. A new permission `chat.room.administer`. It is explicit-only (`Permissions.IsSensitiveExplicitOnly`), given to the owner and admin system roles. It never gives access to messages.
2. A list of the channels of the organization, public and private, **never direct messages**: name, kind, number of members, owners, last activity as a day, created, closed, auto-group or not, legal hold. Search by name (accents ignored), filters for kind, "without an owner", "no activity for 90 days" and closed; keyset pages. No topic, message, sender, preview or unread count.
3. The members of one room with their room role, in pages.
4. Actions, each decided in `RoomAuthorizer` or a sibling in the Domain, and each done through the existing room services with the same events, locks and limits: appoint an owner from the members, demote, add members, remove members, close and reopen a room.
5. **No back door to messages.** An administrator cannot add themselves or appoint themselves in a room they are not a member of. People added this way to a private channel see messages from then on only, whatever the room's setting for new members says. Everybody in the room sees that an administrator made the change. A person with `compliance.oversee.read` keeps using oversee mode for reading.
6. Closing: nobody can post, members keep reading, nothing is deleted, and it can be undone. Find out what `archived_at` does today in every reader (lists, sync, search, joins, push, invitations) before you use it; if it means something else, tell why and choose. An auto-group cannot be closed or have members changed here. A legal hold does not stop closing, and closing never deletes.
7. Audit rows with ids only for each action, and one for opening the member list of a private channel. Texts for the portal.
8. Portal page "Nhóm chat" in the organization area, with a list and a panel for one room, using the person search that exists on `master` when you start (prompt 517 replaces it; merge when asked).

## Definition of done

- [ ] For each action: an admin outside the room, a member without the permission, a custom role with a wildcard, a room of another organization, a direct message, an auto-group, a closed room
- [ ] A test proves that a person added to a private channel through the portal gets no earlier message by history, sync, search or quotes, and that self-adding is refused
- [ ] The last owner removed or demoted leaves a room that shows up under "without an owner"
- [ ] A connected client sees each change without a restart: name lists, posting right after closing and reopening
- [ ] The list with 5,000 rooms: query plan in the PR, one request per page
- [ ] No reply, log or audit row of this feature carries message text
- [ ] Every command of the verification section exits `0`

## Constraints

- The owner widened the portal on 2026-12-23 to four more areas: customer-care figures, administration of chat rooms, storage use, and the organization's profile with announcements. Everything else in D12 stays: no chat or inbox screen, no message, contact or customer data, no HTTP endpoint, nothing new stored in the browser. Prompt 523 writes this into `AGENTS.md`; until it is merged, this paragraph is the decision.
- The server decides every right, in the handler and in the service. A control a member may not use is not shown, and a refusal is explained in words.
- Every statement is bound to the organization. No name, text or address in a log or an audit row.
- A page loads with one request, or a few that do not grow with the number of rows, and offers a retry when one fails.
- Use the existing components of `wasm/Nx.Web/README.md`. No inline style or script. Texts in both resx files, in plain Vietnamese for a school administrator. Logic goes into `wasm/Nx.Web.ViewModels` with tests; a page only binds.
- Prompts 515, 516, 517, 520, 522, 523, 524 and 525 are in work at the same time. The numbers named in the header are yours; take no others. Keep edits to shared files small and grouped, and merge `master` when asked.
- No compatibility with older versions; `WireProtocol.Version` stays as it is.

## Verification

Build every project you changed plus `app/Nx.Desktop` and `wasm/Nx.Web`; build and test `Nx.Contracts.Tests`, `Nx.Application.Tests`, `Nx.Host.Tests`, `Nx.Socket.Tests`, `Nx.Web.Tests`, `Nx.Architecture.Tests`, and `Nx.UI.Tests` if `ui/` or `app/` changed; run `node wasm/Nx.Web/e2e/smoke.mjs`, which covers the new page and prints `SMOKE PASSED` (if it cannot run here, say so). Put screenshots of the page, light and dark, 1280 and 400 px, looked at by you, on a private page linked in the PR. Say in the PR which integration tests ran only in CI.

## Out of scope

- Creating rooms, renaming, deleting for good, direct messages, reading history, editing auto-groups.
