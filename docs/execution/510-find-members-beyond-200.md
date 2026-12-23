# 510 — Everybody can be found in an organization with more than 200 members

> **Type:** fix
> **Scope:** identity, chat client
> **Depends on:** nothing open
> **Declared paths:**
> - `contracts/Nx.Contracts.Identity/**`
> - `server/Nx.Abstractions/Identity/**`, `server/Nx.Abstractions/Persistence/**`
> - `server/Nx.Application/Identity/**`
> - `server/Nx.Infrastructure/Persistence/Identity/**`
> - `server/Nx.Handlers/Identity/**`
> - `socket/Nx.Socket/**`
> - `app/Nx.Shell/Services/**`
> - `ui/Nx.UI.Core/**`, `ui/Nx.UI.ViewModels/**`, `ui/Nx.UI.Components/**`, `ui/Nx.UI.Showcase/**`
> - `tests/**`
> - `.agents/skills/**` (only a rule that becomes wrong)

Read the `wire-and-handlers`, `postgres-and-tenancy`, `identity-and-privacy`, `avalonia-client`, `csharp-conventions` and `testing` skills first.

## Findings

1. `MemberAccountService.ListOrganizationMembersAsync` asks for at most 200 active members, ordered by name. The reply does not say that it was cut.
2. The client loads this list once (`IChatWorkspaceSession.LoadOrganizationDirectoryAsync`) and filters it locally. Everybody after the 200th name can therefore not be found when starting a direct chat (`NewDirectChatModalViewModel`), creating a group (`CreateGroupModalViewModel`), adding members to a room (`AddRoomMembersModalViewModel`), sending a contact (`SendContactModalViewModel`) or assigning a customer (`OmnichannelAssignmentViewModel`). `AgentAvailabilityViewModel` names agents from it. Schools have more than 200 accounts, so this is the normal case and not an edge.
3. The table already has `member.name_search` (lower case, no accents) with the trigram index `ix_member_name_trgm`; no migration should be needed.
4. Names of single members who are not in the list are already looked up one by one by `MemberDirectoryService`.

## Tasks

1. A new packet pair that searches the active members of the caller's organization: text, page size with a server maximum, and a keyset cursor (no offset). The reply says whether there is more. Case and accents are ignored; the text matches the name and, as today's filter does, whatever the row shows as its second line. An empty text returns the first page by name. Same right as the existing list. `%`, `_` and `\` in the text are plain characters. Order is total and stable, so a page never repeats or skips a member who did not change.
2. The five places of finding 2 use it: first page when they open, a search while typing with a short delay, an answer to an older text is dropped, more rows when the end of the list is reached. The list says when it is loading, when nobody matches, and when the search failed, with a retry; a failed search is never shown as "nobody".
3. What was ticked in a group or add-members dialog stays ticked, visible and counted when another search no longer shows it. A preselected person who is not on the first page is shown and ticked. Members already in the room are still marked as such.
4. Vietnamese typing: a search does not start from a text that the input method is still composing, if the existing search boxes of the client make that distinction; follow them.
5. `AgentAvailabilityViewModel` and the assigned agents get missing names from the name lookup of finding 4 and never show an agent as gone because the list was cut.
6. `LoadOrganizationDirectoryAsync` and what only it used are removed from the client if nothing needs them any more. `ListOrganizationMembers` stays: the admin portal still uses it and moves in a later prompt. Do not touch `wasm/`.

## Constraints

- No compatibility with older clients is needed; `WireProtocol.Version` stays as it is.
- Every query is bound to the organization and has a two-organization test. No name, address or search text in a log.
- The handler has a rate limit that fits typing; say in the PR which one and why.
- The client asks for one page at a time. It never loads the whole organization in a loop.
- Prompt 507 (PR #663) changes colours in many views under `ui/Nx.UI.Components` and may reach `master` first; keep your view edits small and merge `master` when asked.
- If a view model grows past what it does today, take the shared "search people" part out into one type that all five places use, not five copies.

## Definition of done

- [ ] Store tests against PostgreSQL: more than 200 members, accents, special characters, equal names across a page border, disabled and erased members, another organization (they run in CI if this environment has no database)
- [ ] Handler and application tests: without the right, page size over the maximum, bad cursor
- [ ] View-model tests for each of the five places: a person past the 200th name is found and used, ticks survive a new search, a late answer to an old text, a failed search with retry, the next page
- [ ] The number of requests while typing a ten-letter name is asserted
- [ ] Rendered pictures of the direct-chat and create-group dialogs, looked at by you, light and dark, desktop and phone width; links in the PR
- [ ] Every command below exits `0`

## Verification

Build every project you changed and `app/Nx.Desktop`; build and test `tests/contracts/Nx.Contracts.Tests`, the server test projects that cover the changed code, `tests/app/Nx.UI.Tests` and `tests/architecture/Nx.Architecture.Tests`. Integration tests need PostgreSQL; say in the PR which ones ran only in CI.

## Out of scope

- The admin portal, groups larger than today's limit, search in room member lists that are already complete.
