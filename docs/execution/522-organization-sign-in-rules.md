# 522 — Sign-in rules an organization sets for itself

> **Type:** feat
> **Scope:** identity, admin portal
> **Depends on:** none (parallel prompts own migrations `0035` and `0036`, audit actions `58`–`61` and audit target kind `12`; this one uses migration `0037` and audit action `62`)
> **Declared paths:**
> - `contracts/Nx.Contracts.Identity/**`
> - `server/**`
> - `socket/Nx.Socket/**`
> - `wasm/**`
> - `app/Nx.Shell/**`, `ui/**` (only what a changed reply needs, and the password texts)
> - `tests/**`
> - `docs/pdp-compliance.md`, `.agents/skills/identity-and-privacy/**` (only a rule that becomes wrong)

Read the `identity-and-privacy`, `admin-portal`, `wire-and-handlers`, `postgres-and-tenancy`, `csharp-conventions` and `testing` skills first.

The owner asked on 2026-12-23 for more administration functions in the portal. Accounts and device sessions are inside D12.

## Findings (read at `3fd5b8b8`)

1. The rules are constants: a password needs 8 characters (`IdentityValidationPolicy.MinPasswordLength`), a session ends after 30 idle days and after 90 days at the latest (`DeviceSessionRecord.IdleLifetime`, `AbsoluteLifetime`). An organization cannot be stricter.
2. A member may be signed in on any number of devices.
3. `IdleLifetime` is applied in two places: `DeviceSessionRecord` (sign-in and resume) and `OpenSessionPass` with its SQL (a connection that stays open). `DeviceSessionSql` compares with the stored end times.
4. The portal's "Settings" page holds one switch, stored as a column of `organization` and behind `organization.settings.manage`.

## Tasks

1. Four rules per organization, each with today's value as default, so an organization that changes nothing behaves as before:
   - minimum password length: 8 to 64;
   - end of a session without use: 1 to 30 days;
   - end of a session at the latest: 1 to 90 days, not below the idle value;
   - devices signed in at the same time per member: unlimited, or 1 to 20.
   The rules can only be stricter than the constants, never looser. The Domain holds the ranges and the decisions.
2. **Password length** counts where a password is set: account creation, reset by an admin, own change. It does not lock out a member whose present password is shorter. A refusal tells the client the length that is needed, in the portal and in the app, instead of a general "invalid". The bootstrap owner keeps the constant.
3. **Session ends**: a shorter rule applies to existing sessions too, from the next resume and the next pass over open connections, not only to new ones. A longer rule never revives an ended session. A connection that is open when its session ends by the new rule is closed as it is today when a session ends.
4. **Device limit**: a sign-in above the limit ends the member's sessions unused for longest, in the same transaction, never the new one. Lowering the limit ends nobody at once; it applies at each member's next sign-in. The same device signing in again does not count twice. Two sign-ins at once cannot exceed the limit. The ended device gets the existing "session revoked" path: disconnect and push invalidation after commit.
5. Reading and changing the rules is one packet each, behind `organization.settings.manage`, checked in the handler and in the service. Two admins saving at once: the second one with an old view is refused with `Stale`, not silently overwritten.
6. Portal: a second card on the Settings page with the four rules in plain words, each with one line on what it changes for people. Before saving a stricter session or device rule, say who will have to sign in again. No count that the server does not know. Follow `wasm/Nx.Web/README.md`; use existing components.
7. An audit row for a change, with the names of the changed rules and their old and new numbers only, built through `AuditDetail`, with its texts in both languages. A session ended by the device limit gets the existing revocation audit row with a reason that tells it from a manual one.

## Constraints

- No sign-in or resume gets an extra round trip to the database: read the rules with a statement that already runs, and say in the PR which.
- A member must not learn the organization's rules before signing in, and timing for unknown accounts stays as it is.
- D12 holds; no HTTP endpoint, nothing new stored in the browser.
- No compatibility with older versions; `WireProtocol.Version` stays as it is.
- PRs #682, #683 and #684 change portal texts and identity code. Keep edits to shared files small and merge `master` when asked.

## Definition of done

- [ ] Defaults: a test shows that an organization without changes behaves exactly as before
- [ ] Every range limit, and an idle value above the latest end, refused in the service and by a database check
- [ ] A shorter rule on an existing session: on resume, on an open connection, and a longer rule afterwards
- [ ] Device limit: the least used session goes, the same device again, two sign-ins at once, no limit, limit lowered
- [ ] Password length on each of the three paths, with the needed length shown in app and portal; an old short password still signs in
- [ ] Two organizations with different rules; a member without the permission can neither read nor change them; two admins at once
- [ ] The smoke script changes one rule, reloads and sees it, and prints `SMOKE PASSED`; if it cannot run here, the PR says so
- [ ] Screenshots of the card, light and dark, 1280 and 400 px, looked at by you, on a private page linked in the PR
- [ ] Migration, golden files and schema snapshot updated; every command below exits `0`

## Verification

Build every project you changed plus `app/Nx.Desktop` and `wasm/Nx.Web`; build and test `Nx.Contracts.Tests`, `Nx.Application.Tests`, `Nx.Host.Tests`, `Nx.Socket.Tests`, `Nx.Web.Tests`, `Nx.UI.Tests` and `Nx.Architecture.Tests`; run `node wasm/Nx.Web/e2e/smoke.mjs`. Say in the PR which integration tests ran only in CI.

## Out of scope

- Two-step sign-in, address allow-lists, password expiry, rules per role, and character-class rules for passwords.
