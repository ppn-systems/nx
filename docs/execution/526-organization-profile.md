# 526 — The organization's own name and logo

> **Type:** feat
> **Scope:** identity, storage, app, admin portal
> **Depends on:** 515 (PR #682) merged (yours: migration `0041`, audit actions `69`–`70`)
> **Declared paths:**
> - `contracts/Nx.Contracts.Identity/**`, `contracts/Nx.Contracts.Storage/**`
> - `server/**`, `socket/**`, `wasm/**`, `app/**`, `ui/**`
> - `tests/**`
> - `docs/deploy/**` (only what an operator does differently)

Read the `identity-and-privacy`, `avalonia-client`, `admin-portal`, `wire-and-handlers`, `postgres-and-tenancy`, `csharp-conventions` and `testing` skills first.

## Findings (read at `3fd5b8b8`)

1. `organization.name` is written once at bootstrap and sent to nobody. `SessionPrincipalWire` has no name.
2. The app therefore shows the sign-in code as the name: `ServerConnectionGateway` sets `OrganizationName` to the slug at sign-in and at restore. A school sees "ppn" instead of its name in the rail, in settings and on the phone.
3. The portal does not show the name either.
4. There is no logo. `StorageObjectPurpose` has avatars for members and rooms.
5. The portal's CSP allows only `self` and `wss:`, and D7 forbids files in packets. The portal therefore cannot upload a file or load an image from storage, and the CSP must not be relaxed.

## Tasks

1. The signed-in principal carries the organization's name and the id of its logo, at sign-in and at resume. The app stores the name with the account, shows it everywhere it showed the slug, also offline and before the first connection, and falls back to the slug. The slug stays where a person needs it to sign in.
2. Rename in the portal's settings page: 1 to 120 characters, trimmed, no control characters, behind `organization.settings.manage`. Connected clients of the organization see the new name without a restart. The portal shows the name in its header.
3. Logo: set, replace and remove in the **app's** settings, behind the same permission, through the existing upload and crop flow with a new purpose. The app shows it where it shows the organization's initials, with the initials as fallback. The portal says in one line that the logo is changed in the app.
4. The logo is readable by members of the organization only, through a short-lived link like other avatars, and is kept in the app's media cache. A replaced logo is removed from storage the way a replaced avatar is; no purge or erasure of its uploader removes the present one.
5. The bootstrap variable for the name sets it only when the organization is created. A restart never undoes a rename.
6. Audit rows for a name and a logo change, without the name itself.

## Definition of done

- [ ] Name at sign-in, at resume, after a rename while connected, offline after a restart, and for two accounts of different organizations in one app
- [ ] Logo: set, replaced, removed, wrong type, too large, a member without the permission, a member of another organization, the uploader erased
- [ ] An older vault entry without a name still restores
- [ ] A restart of the Host with the bootstrap variables keeps a changed name
- [ ] Screenshots of the app (rail, settings, phone) with name and logo, light and dark
- [ ] Every command of the verification section exits `0`

## Constraints

- The owner widened the portal on 2026-12-23 to four more areas: customer-care figures, administration of chat rooms, storage use, and the organization's profile with announcements. Everything else in D12 stays: no chat or inbox screen, no message, contact or customer data, no HTTP endpoint, nothing new stored in the browser. Prompt 523 writes this into `AGENTS.md`; until it is merged, this paragraph is the decision.
- The server decides every right, in the handler and in the service. A control a member may not use is not shown, and a refusal is explained in words.
- Every statement is bound to the organization. No name, text or address in a log or an audit row.
- A page loads with one request, or a few that do not grow with the number of rows, and offers a retry when one fails.
- Use the existing components of `wasm/Nx.Web/README.md`. No inline style or script. Texts in both resx files, in plain Vietnamese for a school administrator. Logic goes into `wasm/Nx.Web.ViewModels` with tests; a page only binds.
- Prompts 515 to 517 and 520 to 527 are in work at the same time. The numbers named in the header are yours; take no others. Keep edits to shared files small and grouped, and merge `master` when asked.
- No compatibility with older versions; `WireProtocol.Version` stays as it is.

## Verification

Build every project you changed plus `app/Nx.Desktop` and `wasm/Nx.Web`; build and test `Nx.Contracts.Tests`, `Nx.Application.Tests`, `Nx.Host.Tests`, `Nx.Socket.Tests`, `Nx.Web.Tests`, `Nx.Architecture.Tests`, and `Nx.UI.Tests` if `ui/` or `app/` changed; run `node wasm/Nx.Web/e2e/smoke.mjs`, which covers the new page and prints `SMOKE PASSED` (if it cannot run here, say so). Put screenshots of the page, light and dark, 1280 and 400 px, looked at by you, on a private page linked in the PR. Say in the PR which integration tests ran only in CI.

## Out of scope

- Changing the slug, colours per organization, a logo on the sign-in screen before signing in, uploads in the portal.
