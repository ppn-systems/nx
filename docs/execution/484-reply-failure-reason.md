# 484 — The agent sees why a reply to a customer was not sent

> **Type:** feat
> **Scope:** omnichannel
> **Depends on:** 479, 482, 483 (all on `master`)
> **Declared paths:**
> - `contracts/Nx.Contracts.Omnichannel/Messages/**`
> - `server/Nx.Domain/Omnichannel/**`, `server/Nx.Abstractions/Persistence/Omnichannel/**`, `server/Nx.Handlers/Internal/OmnichannelWireMapper.cs`
> - `server/Nx.Infrastructure/Persistence/Omnichannel/**`, `server/Nx.Infrastructure/Persistence/SqlEnumValues.cs`, `server/Nx.Infrastructure/Migrations/Scripts/0034_omni_message_delivery_failure.sql`
> - `server/Nx.Application/Omnichannel/Messaging/**` (only where a message is mapped or sent)
> - `satellites/*/Outbound/**`, `satellites/Nx.Connector.Messenger/Graph/**`
> - `socket/Nx.Socket/Omnichannel/**`, `app/Nx.Shell/Services/Omnichannel/**`
> - `ui/Nx.UI.Core/Models/**`, `ui/Nx.UI.Core/Resources/**`, `ui/Nx.UI.ViewModels/Workspace/Timeline/**`, `ui/Nx.UI.Components/Views/Timeline/OutgoingMessageRow.axaml`, `ui/Nx.UI.Showcase/**`
> - `tests/**`

Read the `wire-and-handlers`, `postgres-and-tenancy`, `omnichannel`, `avalonia-client` and `testing` skills first.

## Findings

1. A connector gives every refused reply a reason code (`window_closed`, `rate_limited`, `auth_expired`, `recipient_unavailable`, `attachment_too_large`, …) and the server stores it in `omni_outbound_job.last_error`. Nothing reads it out: `ChannelMessageWire` carries `DeliveryState` only.
2. The app shows such a message with a small alert mark in the bubble and one general "not sent" text. `MessageEntryViewModel.HasSendStatus`, the line under the bubble, is true only for a message held on this device and for a failed internal note. The agent cannot tell "write again tomorrow" from "the page must be connected again" or "the file is too large".
3. `send_outcome_unknown` is stored as failed too, so the app says "not sent" although the customer may have received it. An agent who types it again may send it twice.

## Tasks

1. A closed enum in the contracts says what the agent can do about a failure, not what the provider answered: at least the reply window, a throttle, an account that must be connected again, a person who cannot be reached, a refused attachment, an unknown outcome, and "other". Name no platform in it (D15).
2. One table on the server turns a reason code into that enum. Codes become named constants that the connectors and SQL use, and a test fails when a connector can produce a code the table does not list. A code from an older row or an unknown one is "other".
3. The reason is stored on the message in the same statement that sets it failed or partially sent, so the delivery notification and the change cursor carry it once. It is empty in every other state. When the attachment part fails and the text part is failed because of it, the attachment's reason stays. No backfill.
4. The value reaches the app on every path that returns a message: page, sync, push and send reply.
5. The app shows the reason as a line under the bubble for every failed or partially sent customer message, on desktop and phone, in both languages, with an accessible name. For an unknown outcome it says that the message may have arrived and to check before sending it again. A reason value this app does not know reads as the general text.

## Constraints

- `WireProtocol.Version` stays 1 (no release yet); the golden files change as the skill describes.
- Provider text, ids and names never reach the column, the wire or a log: only the enum.
- No automatic resend and no resend button.
- The order and pause rules of 482 and 483 stay as they are.
- If 0034 is taken when you start, use the next number and say so in the PR.

## Definition of done

- [ ] Integration tests: each way a message ends as failed or partially sent (single job, many jobs, stale claims, inactive account, attachment part, text part) stores the reason; a sent message has none; a second organization is untouched
- [ ] Table test over every code the connectors use; wire round trip and golden files
- [ ] A test through the socket client and the app's mapper, and a headless view test for the line under the bubble, in both languages
- [ ] The PR lists which new tests fail on `master` and shows one picture each of a phone and a desktop width
- [ ] Every command below exits `0`

## Verification

Build and test the test projects of the changed code (contracts, satellites, server, socket, app) and `tests/architecture/Nx.Architecture.Tests`, and build both connectors and `app/Nx.Desktop`, as `AGENTS.md` describes. Integration tests and the schema snapshot run in CI: read their result there before you report.

## Out of scope

- Failed reactions, recalls and conversation markers; the inbox list; a resend button.
