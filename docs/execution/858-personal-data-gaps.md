# 858 — The clear gaps in erasure, export and retention of personal data

> **Type:** feat
> **Scope:** `privacy`
> **Depends on:** 847 and 853 merged. 854 and 855 run at the same time: 855 moves storage ports and splits the deletion queue out of retention, 854 edits `DataSubjectService.cs`. Merge `origin/master` when told.
> **Declared paths:**
> - `server/Nx.Application/Identity/DataSubjects/**`, except `DataSubjectService.cs`
> - `server/Nx.Application/Retention/**`
> - `server/Nx.Abstractions/Persistence/**`: the ports of data subjects and of retention
> - `server/Nx.Domain/Identity/DataSubjects/**`
> - `server/Nx.Infrastructure/Persistence/DataSubjects/**`, `server/Nx.Infrastructure/Persistence/Retention/**`
> - `server/Nx.Infrastructure/Migrations/Scripts/**`: at most one new file, `0073_…`, only for an index that a new statement needs
> - `tests/server/Nx.Application.Tests/**`, `tests/architecture/Nx.Architecture.Tests/**`
> - `docs/pdp-compliance.md`, `.agents/skills/identity-and-privacy/**`

**Skills:** `identity-and-privacy`, `postgres-and-tenancy`, `chat-rules`, `omnichannel`, `testing`.

## Context

Prompt 847 gave every table with personal data a row in `PersonalDataRegister`. The cells that nothing covers are open and listed in issue 1130. This prompt closes those whose answer is clear (owner decisions D16 and D17: export and erasure cover personal data). Those that need a lawyer's answer stay open.

## Findings

- Verified in issue 1130 and in the register: after an erasure of a member their own state rows stay; a member's export leaves out contacts, invitations, devices, units and mentions; a customer's export leaves out the history of their deals and merges; `omni_channel_friend_request` keeps the provider id of a person for ever.
- Verified: `ExportArchive` (prompt 853) writes a section and its line in the manifest in one call. `RetentionPurgeService.s_recordPurges` is a table to which a purge is one entry. `PollActionRetention` is 90 days.

## Tasks

1. **Erasure of a member** also deletes their rows in `message_hidden`, `omni_conversation_read`, `omni_routing_agent`, `omni_routing_cycle` and `omni_agent_status`, in the transaction of the erasure. Check first what reads each table, so that distribution of conversations and unread counts stay right for everybody else. In `room_member` the membership stays, because the order and the history of the room need it, and the personal settings on it (mute, pin, draft and the like, as the table has them) return to their defaults. `member_privacy_ack` stays: it is the proof that the notice was given; the register says so.
2. **Export of a member** gets sections for: contacts (the other member's id, since when), room invitations sent and received, registered devices (platform, language, dates; never the token), organization units with the date, deal pipelines they are listed on, mentions (room, number of the message, time; never the text of somebody else), hidden messages (room, number, time), how far they read customer conversations, and their availability and place as an agent. Names of other people do not enter.
3. **Export of a customer** gets: the steps of their deals with times, the times of merges into their record, and earlier requests about them (kind, state, times). Members stay "agent", as everywhere in this export.
4. **Retention:** rows of `omni_channel_friend_request` in a final state are deleted 90 days after they were created, like the poll acts, with their own step and counter. Check first who reads older rows (daily limits, "already sent", the friend state of a contact). If one needs them for longer, empty `provider_user_id` instead where that is enough, or open a blocker. A legal hold stops it, as for the others.
5. **Rows that live a short while** (`omni_connector_command`, `omni_conversation_marker_push`, `notification_outbox`, `omni_inbound_event`): where the SQL bounds the life of every row, dead-lettered ones included, the register gives that bound as the reason. Where it does not, give the row a bound in retention if that is one more entry of the table; else it stays open.
6. Correct every cell of the register that changed, `docs/pdp-compliance.md` (what an erasure deletes, what each export holds, the new term) and the skill. Then rewrite issue 1130 so that it holds only what is left.

## Left open, not decided here

Staff replies to customers, the person behind a connected account, who did an act on a record, the audit entries about a customer, and names and topics of rooms. Do not close them with a reason; they stay open in the register and in the issue.

## Constraints

- Every statement has `organization_id` and runs in a tenant session. A test with two organizations proves for each new erase, export and purge that the other organization keeps its rows.
- No name, phone number, provider id or text in logs or audit payloads. Counters only.
- The entries that an export has today keep name, order and content; new sections follow after them. `DataSubjectExportLayoutTests` is extended, not rewritten.
- Erasure stays idempotent and resumable: running it again changes nothing and fails nothing.
- An applied migration is never edited. Large tables are read through an index that exists or the one new file adds; say in the pull request which index serves each new statement.
- The privacy notice and its version do not change.
- Wrong: a catch-all section "other". Wrong: closing a cell of the register with a reason you did not check in the SQL.
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue, not an ad-hoc change.

## Definition of done

- [ ] Each task is done, or the pull request names what was left out and why
- [ ] For each table of tasks 1 to 4 an integration test (two organizations, a second member or customer) shows the row before, the effect, and that everything else is untouched
- [ ] An erased member does not take part in the distribution of conversations, and the next agent in turn is the right one
- [ ] An export test shows each new section with content and the same section empty
- [ ] The register has no open cell that a task here closes, and issue 1130 agrees with it
- [ ] `Nx.Application.Tests` and the architecture tests pass; the pull request names what only CI can run

## Verification

Build and test `tests/server/Nx.Application.Tests` and `tests/architecture/Nx.Architecture.Tests` with `-c Release`, one command at a time. Without Docker add `--filter "Category!=Integration"` and say so.

## Out of scope

Buttons or pages for these data in the app or the portal. Anything under `wasm/`, `ui/`, `app/`.
