# 852 — Who accepted the Zalo warning, and which version of it, is kept

> **Type:** fix
> **Scope:** `omnichannel`
> **Depends on:** 848 merged (it changes the same lines).
> **Declared paths:**
> - `contracts/Nx.Contracts.Identity/**`: one audited action
> - `server/Nx.Application/Omnichannel/Accounts/**`, `server/Nx.Abstractions/**` and `server/Nx.Infrastructure/Persistence/Omnichannel/**`: only what stores the command together with the audit row
> - `wasm/Nx.Web.ViewModels/Screens/AuditLog/**`, `wasm/Nx.Web/Resources/Strings*.resx`: the words for the new action
> - `server/Nx.Infrastructure/Persistence/{SqlEnumValues.cs,Identity/Audit/**}`: the new value
> - `tests/**`, `.agents/skills/omnichannel/**`, `docs/pdp-compliance.md`

**Skills:** `omnichannel`, `identity-and-privacy`, `postgres-and-tenancy`, `wire-and-handlers`, `admin-portal`, `testing`.

## Context

Owner decision D16: connecting a Zalo account shows a warning, an administrator accepts it, and the acceptance is stored with who, when and the version of the text. Executor 848 found (issue 1129) that the version is lost.

## Findings

- Verified: `ChannelAccountService.StartQrLoginAsync` writes the version only into the request of the `BeginLogin` command. The connector overwrites that column with its result, also with the first pending code, and retention deletes the row later. The audit row of a successful sign-in holds the id of the account only. The log line `QrLoginRequested` is no record.

## Tasks

1. A new audited action for the accepted warning, with the next free number. It is written in the same transaction as the command: who, when, and in the detail the kind of channel, the version and, when it is a new sign-in of a known account, the id of that account. Nothing else: no name, no number, no text.
2. A sign-in that is refused before the command is stored writes no row. One that is stored and never finished has its row: the warning was accepted.
3. The portal names the action in both languages and shows the version, under the category where the other actions on channel accounts stand.
4. Correct the sentence in the skill `omnichannel` that says where the acknowledgement is kept.

## Constraints

- No version is invented for sign-ins of the past.
- Only the command of a sign-in by code writes this row; no platform is named in code (D15): the capability table decides, as for the command.
- No migration is expected. If one is needed, open a blocker issue.
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue, not an ad-hoc change.

## Definition of done

- [ ] An integration test: after the connector wrote its result over the command and retention removed it, the audit log still gives member, time and version
- [ ] A test that the command and the row are stored together or not at all
- [ ] A test of two organizations: neither sees the row of the other
- [ ] The test projects of every changed project and the architecture tests pass

## Verification

Build and test each changed project with `-c Release`, one command at a time. Without Docker add `--filter "Category!=Integration"` and say so.

## Out of scope

- Raising the version of the warning, and its text.
