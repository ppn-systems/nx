# 527 — Announcements to everybody in the organization

> **Type:** feat
> **Scope:** identity, app, admin portal, push
> **Depends on:** 526 merged (yours: migration `0042`, audit actions `71`–`73`, audit target kind `13`, permission `organization.announcement.manage`, opcodes `0x1060`–`0x106F` and the server event `0x1206`)
> **Declared paths:**
> - `contracts/Nx.Contracts.Identity/**`
> - `server/**`, `socket/**`, `wasm/**`, `app/**`, `ui/**`
> - `satellites/Nx.FCM/**` (only a new notification reason)
> - `tests/**`
> - `docs/pdp-compliance.md`

Read the `identity-and-privacy`, `avalonia-client`, `admin-portal`, `wire-and-handlers`, `postgres-and-tenancy`, `csharp-conventions` and `testing` skills first.

## Findings

1. An administrator has no way to tell something to everybody. A channel where only moderators post exists, but people have to be in it, and the portal hosts no chat.
2. The owner decided on 2026-12-23 that the portal can send announcements. An announcement is not a chat message: no room, no reply, no reaction, no sequence number.

## Tasks

1. Announcement: title (1 to 120 characters), plain text (up to 2,000), a level (normal, important), start (now or later), end (required, at most 90 days after the start), author, withdrawn or not. At most 5 active at once per organization. Units as an audience are out of scope.
2. Portal page "Thông báo" in the organization area: list (planned, active, ended), create, correct a planned one, end or withdraw an active one, and how many members have confirmed it. A preview before sending, and the sentence that everybody will see it. A new permission, given to owner and admin.
3. App: an active announcement stands above the workspace until the member closes it; closing is remembered per account on the server, so it does not come back on another device. Important ones ask for "Đã đọc" instead of a close button. A list of the active ones in settings. Links are shown as text and open through the existing link handling, never by themselves.
4. It arrives at connected clients at once and at others with their next connection, also when the start lies in the future and nobody restarts the app. Withdrawn or ended ones disappear while the app is open.
5. Push for important ones only, once per member, without title or text (D17), through the existing outbox and its rules for muted or signed-in devices.
6. Retention: an ended announcement and its confirmations are deleted after the audit retention. An erased author becomes the placeholder; confirmations of an erased member go. Export covers a member's own confirmations and announcements.

## Definition of done

- [ ] Start and end reached while a client is connected, while it is offline, and across a Host restart
- [ ] Two devices of one member; a member created after the start; a disabled and an erased member
- [ ] The sixth active one, the length limits, an end before the start, a withdrawn one edited
- [ ] No title or text in a log, an audit row, a push payload or a notification row
- [ ] 5,000 members: no row per member is written when an announcement starts, except for the push, whose cost is stated in the PR
- [ ] Two organizations; a member without the permission
- [ ] Vietnamese input works in the portal's form; screenshots of the app and the portal, light and dark, phone width too
- [ ] Every command of the verification section exits `0`

## Constraints

- The owner widened the portal on 2026-12-23 to four more areas: customer-care figures, administration of chat rooms, storage use, and the organization's profile with announcements. Everything else in D12 stays: no chat or inbox screen, no message, contact or customer data, no HTTP endpoint, nothing new stored in the browser. Prompt 523 writes this into `AGENTS.md`; until it is merged, this paragraph is the decision.
- The server decides every right, in the handler and in the service. A control a member may not use is not shown, and a refusal is explained in words.
- Every statement is bound to the organization. No name, text or address in a log or an audit row.
- A page loads with one request, or a few that do not grow with the number of rows, and offers a retry when one fails.
- Use the existing components of `wasm/Nx.Web/README.md`. No inline style or script. Texts in both resx files, in plain Vietnamese for a school administrator. Logic goes into `wasm/Nx.Web.ViewModels` with tests; a page only binds.
- Prompts 521 to 525 are in work at the same time. The numbers named in the header are yours; take no others. Keep edits to shared files small and grouped, and merge `master` when asked.
- No compatibility with older versions; `WireProtocol.Version` stays as it is.

## Verification

Build every project you changed plus `app/Nx.Desktop` and `wasm/Nx.Web`; build and test `Nx.Contracts.Tests`, `Nx.Application.Tests`, `Nx.Host.Tests`, `Nx.Socket.Tests`, `Nx.Web.Tests`, `Nx.Architecture.Tests`, and `Nx.UI.Tests` if `ui/` or `app/` changed; run `node wasm/Nx.Web/e2e/smoke.mjs`, which covers the new page and prints `SMOKE PASSED` (if it cannot run here, say so). Put screenshots of the page, light and dark, 1280 and 400 px, looked at by you, on a private page linked in the PR. Say in the PR which integration tests ran only in CI.

## Out of scope

- Files or pictures in announcements, replies, audiences by unit or role, mail.
