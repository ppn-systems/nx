# 517 — The admin portal finds everybody, and the list cut at 200 goes away

> **Type:** fix
> **Scope:** admin portal, identity
> **Depends on:** 510 (PR #673) merged
> **Declared paths:**
> - `wasm/**`
> - `contracts/Nx.Contracts.Identity/**`
> - `server/Nx.Abstractions/Identity/**`, `server/Nx.Abstractions/Persistence/**`
> - `server/Nx.Application/Identity/**`
> - `server/Nx.Infrastructure/Persistence/Identity/**`
> - `server/Nx.Handlers/Identity/**`
> - `socket/Nx.Socket/**`
> - `app/Nx.Shell/Services/**`
> - `ui/Nx.UI.Showcase/**`
> - `tests/**`
> - `.agents/skills/**` (only a rule that becomes wrong)

Read the `admin-portal`, `wire-and-handlers`, `postgres-and-tenancy`, `identity-and-privacy`, `csharp-conventions` and `testing` skills first.

## Findings

1. `ListOrganizationMembers` returns at most 200 active members by name and does not say that it was cut. Prompt 510 added `SearchOrganizationMembers` (text, keyset pages, "has more") and moved the chat client's pickers to it.
2. The portal still reads the cut list in `AuditLogScreen` (person filter), `ChannelManagerPicker` (who manages a channel account), `MembersScreen` (view of a member without admin rights) and `MemberReading` (used by further screens, such as availability and routing). People after the 200th name cannot be chosen there, or are missing without a word.
3. `app/Nx.Shell/Services/Contacts/MemberDirectoryService.cs` still uses the list as the first source of names and looks up the rest one by one.

## Tasks

1. The pickers of finding 2 search on the server: first page on open, search after a short pause in typing, an answer to an older text dropped, more on demand, and separate loading / nobody / failed (with retry) states. A person already chosen is shown and kept although no page lists them. One shared type for all of them, not a copy each.
2. Screens that list members page through the search and say when there is more. None shows a cut list as if it were whole. Where a screen only needs names for ids it already has, it uses the lookup of a single member that exists, within that handler's rate limit; no request per row on load.
3. Decide from the code what the app's name directory needs instead of the list: a first page of the search plus the existing lookups, if that keeps today's behaviour (no burst of requests, erased members stay the placeholder, offline start). State the choice in the PR.
4. When nothing uses it any more, delete `ListOrganizationMembers`, its reply, handler, service and store method, socket client method and tests, and update the golden files as the `wire-and-handlers` skill says. Do not reuse its opcodes. If something still needs it, keep the packet, and say in the PR what and why.

## Constraints

- No compatibility with older clients is needed; `WireProtocol.Version` stays as it is.
- Rights do not widen: who could not see members before cannot now, and nobody sees more fields than today.
- Every query stays bound to the organization. No name, address or search text in a log.
- D12 holds: no HTTP endpoint, nothing new stored in the browser, no chat or inbox data.
- Prompt 516 polishes the same portal pages. Keep view edits small and merge `master` when asked.
- Deleting tests of the removed packet is right; a behaviour they guarded that still exists (rights, tenant isolation, erased names) keeps a test on its new path.

## Definition of done

- [ ] For each of the portal places: a person past the 200th name is found and used, a late answer to an old text is dropped, a failed search can be retried, the next page loads, a reconnect does not lose the choice
- [ ] A member without the right and a member without admin rights, on each screen
- [ ] The number of requests on opening each changed screen with 500 members is asserted
- [ ] The app's name tests pass, and their meaning has not been weakened
- [ ] The smoke script covers one search in the portal and prints `SMOKE PASSED`; if it cannot run here, the PR says so
- [ ] Links to screenshots of the changed pickers, light and dark, 1280 and 400 px, looked at by you
- [ ] Every command below exits `0`

## Verification

Build every project you changed, `app/Nx.Desktop` and `wasm/Nx.Web`; build and test `tests/wasm/Nx.Web.Tests`, `tests/contracts/Nx.Contracts.Tests`, `tests/socket/Nx.Socket.Tests`, the server test projects that cover the changed code, `tests/app/Nx.UI.Tests` and `tests/architecture/Nx.Architecture.Tests`; run `node wasm/Nx.Web/e2e/smoke.mjs`. Say in the PR which integration tests ran only in CI.

## Out of scope

- The admin member table (`ListMembersForAdmin`), search by phone number, any new feature on these screens.
