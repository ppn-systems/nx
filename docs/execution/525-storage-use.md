# 525 — Storage use and a limit per organization

> **Type:** feat
> **Scope:** storage, admin portal
> **Depends on:** none (yours: migration `0040`, audit action `68`)
> **Declared paths:**
> - `contracts/Nx.Contracts.Storage/**`, `contracts/Nx.Contracts.Identity/Audit/**`
> - `server/**`, `socket/Nx.Socket/**`, `wasm/**`
> - `app/**`, `ui/**` (only the text and handling of a refused upload)
> - `deploy/**`, `.github/workflows/deploy.yml`, `scripts/gh-bootstrap-environments.sh`, `docs/deploy/**` (only if you add the environment variable of task 3)
> - `tests/**`

Read the `admin-portal`, `wire-and-handlers`, `postgres-and-tenancy`, `identity-and-privacy`, `deploy-and-ci`, `csharp-conventions` and `testing` skills first. If the contract project for storage has another name, use that one and say so.

## Findings (read at `3fd5b8b8`)

1. `storage_object` holds the size, purpose, uploader, room and status of every file. Nothing sums them up, and nothing limits an organization.
2. Rows come from `StorageSql` (uploads by members), `MediaObjectSql` (customer media stored by the connectors) and `DataSubjectSql` (exports). Files waiting for deletion have status 3.
3. An organization lives on one node (D8), so the Host can hold a figure in memory for it.

## Tasks

1. One packet returns the use of the organization: total, by purpose, by month of upload for the last 12 months, waiting for deletion, and the 20 members and 20 rooms with the most. Rooms: a name only where the caller may know it (public channel, or a member of it); otherwise one line "other rooms" with the sum. Direct messages are only one sum. No file name, no link, no list of files.
2. An organization limit in bytes, or none (default). It is read and set behind `organization.settings.manage`, and audited with old and new number.
3. In a shared cluster the operator needs the last word: an optional ceiling for every organization from the environment, off by default. An admin can set a lower limit, never a higher one, and sees the ceiling.
4. A new upload by a member that would pass the limit is refused before a link is issued, with a reason the app shows as its own text ("tổ chức đã hết dung lượng"), not as a general failure. **Customer media, exports, avatars and everything already stored are never refused or deleted because of the limit**; they do count.
5. The check must not sum the table for each upload: hold the sum per organization in the Host for a short time and add new uploads to it. Two uploads at once may pass the limit by one file; say so in the code. Other stored rows are seen after the short time.
6. Portal page "Dung lượng" in the organization area: total against the limit, parts by purpose, months, top members and rooms, the limit in GB with its effect in words, and a warning from 80 %. The overview page shows the warning too.

## Definition of done

- [ ] The figures of a seeded data set by number: pending, committed, waiting for deletion, a recalled message, a file sent twice (forward) counted once
- [ ] At, below and above the limit; no limit; a limit below the present use; an admin limit above the ceiling
- [ ] Customer media and an export are stored although the limit is passed
- [ ] The use falls after a purge, within the time you state
- [ ] The query plan with 1,000,000 objects, and its time, in the PR; the page's packet has a rate limit that fits it
- [ ] A private room's name never appears for a caller who is not in it; two organizations; a member without the permission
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

- Deleting files from the portal, a limit per member or room, prices, moving files to other storage.
