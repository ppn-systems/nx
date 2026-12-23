# 523 — Customer-care figures in the portal

> **Type:** feat
> **Scope:** omnichannel, admin portal
> **Depends on:** none (yours: migration `0038`, opcodes `0x40C0`–`0x40CF`, permission `omnichannel.report.read`)
> **Declared paths:**
> - `AGENTS.md` (D12 only), `.agents/skills/admin-portal/SKILL.md`, `.agents/skills/omnichannel/SKILL.md`, `docs/pdp-compliance.md`
> - `contracts/Nx.Contracts.Omnichannel/**`
> - `server/**`, `socket/Nx.Socket/**`, `wasm/**`
> - `ui/**`, `app/**` (only what a changed contract needs to compile)
> - `tests/**`

Read the `omnichannel`, `admin-portal`, `wire-and-handlers`, `postgres-and-tenancy`, `identity-and-privacy`, `csharp-conventions` and `testing` skills first.

## Findings (read at `3fd5b8b8`)

1. `omni_conversation.waiting_since` is set by the first unanswered customer message and cleared by the reply (`MessageAppendSql`). How long the customer waited is lost at that moment.
2. `omni_message` has no index by time. Working the waits out from messages would read a large part of the table for every report.
3. Open, unassigned and waiting conversations, and the load of each agent, can be read from `omni_conversation` and exist partly in `RoutingSql`.
4. Working hours exist per channel account in the routing settings; there is no time zone of the organization, only the offset stored there.

## Tasks

1. Record each ended wait once, in the statement or transaction that clears `waiting_since`: conversation, channel account, answering member, start, end. Ids and times only. A note, a refused send and a reply to nobody record nothing. A reply that fails to be delivered later stays recorded; say so in the page's help text. New tenant table with the usual isolation and grants.
2. Give the table a retention of 400 days in the existing purge, and handle a member's erasure as the other member ids are handled. Update `docs/pdp-compliance.md`: these are figures about employees at work.
3. One packet returns a report for a period of at most 92 days, optionally for one channel account:
   - now: open, unassigned and waiting conversations, and the longest present wait;
   - for the period: new conversations, customer messages, replies, answered waits with median and 90th percentile, share answered within 5, 15 and 60 minutes, and the same numbers per day;
   - per member: replies, answered waits with median, and conversations assigned now.
   Groups count apart from single customers or not at all: decide from what `waiting_since` does for them today, and say it on the page. At most 200 members per answer, with a flag when cut.
4. A new permission `omnichannel.report.read`, given to owner, admin and supervisor. Without it the packet and the page are refused.
5. Portal page "Thống kê" in the channels area: period (today, 7, 30, 90 days, own range), account filter, big figures, one chart per day and a sortable table of members. The chart is inline SVG from a component of its own, readable without colour and with a table for screen readers. Days follow the viewer's time zone, sent as an offset. Export of what is shown as a CSV file, through the existing `CsvText`.
6. Write the widened D12 into `AGENTS.md` in its present style (four areas from the constraints below, dated 2026-12-23, "never a message, a contact or a conversation's content") and adapt the owner-decision list of the `admin-portal` skill.

## Definition of done

- [ ] One wait gives one row: several customer messages before the reply, two agents answering at once, a retry of the same send
- [ ] The figures of a seeded data set are asserted by number, including a period border, an empty period and a single value
- [ ] The query plans for an organization with 200,000 messages are in the PR, and the report does not read `omni_message` as a whole; if a number needs that, count it when it happens instead
- [ ] Sending and receiving messages has no extra round trip to the database
- [ ] Two organizations, a member without the permission, an erased member, an account filter of another organization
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

- Ranking or rating of people, customer satisfaction, figures by tag, scheduled reports by mail, message or customer names in any figure.
