# 493 — Every photo of a Messenger message reaches the inbox

> **Type:** fix
> **Scope:** omnichannel
> **Depends on:** none
> **Declared paths:**
> - `satellites/Nx.Sidecar/Messenger/**`
> - `satellites/Nx.Connector.Messenger/Inbound/**` (only if task 4 finds dead code)
> - `tests/satellites/**`, `tests/server/Nx.Host.Tests/**`

Read the `omnichannel`, `csharp-conventions` and `testing` skills first.

## Finding

A customer can send several photos in one Messenger message; the webhook event then carries several `attachments`. `MessengerWebhookProcessor` stores them all in one inbound event. The media pass (`MessengerInboundMediaProcessor.FirstEligible`) stores only the first one, and removes the addresses of the others. The host attaches one object to one message. The agent sees one photo, nothing says that there were more, and they cannot be fetched again. Prompt 155 left the splitting to a follow-up.

## Tasks

1. The webhook stages one inbound event per attachment. The first keeps the `mid`, the text, the quote and the timestamp. Each further one gets an id derived from the `mid` and its position, the same on every redelivery, and no text. Everything behind it (media pass, retry, host, inbox) then handles one attachment per event, as it does today.
2. The derived id fits the column and the unique index of the staging table, and cannot equal a real `mid`. The position counts the attachments as Meta sent them, not those that are left after filtering.
3. A message with one attachment, or with none, is staged byte for byte as before.
4. Trace every use of a stored provider message id for a Messenger conversation: quoting, reactions, read marks, delivery receipts, older history. A derived id must never be sent to the Graph API. If one is, stop and raise it. Remove code in the media pass that can no longer run, if that is certain; events staged before this change may still hold several attachments.
5. Limit the number of events one message can create, with a constant and a reason. What is over the limit is counted in the log, without content.
6. State in the PR in which order the photos appear, and what happens when the first is retried and the second is not.

## Constraints

- D3: no new endpoint. The signature check stays before parsing.
- D15: nothing outside the Messenger code names the platform. No table change.
- Staging stays safe to repeat: a failure in the middle answers 503, and Meta's retry completes the rest without duplicates.
- No address, name, text or id of a customer in a log.

## Definition of done

- [ ] Tests on the processor: three photos with text; the same request twice; a failure after the second insert followed by a full retry; one attachment without an address between two with one; one attachment only (unchanged JSON).
- [ ] A test that goes from the staged events through the host's applier: three messages in the inbox, each with its own object, the text once.
- [ ] They fail on the old code, except the unchanged case.
- [ ] The AOT build of the Sidecar has no warning; `Nx.Sidecar` tests, `Nx.Connector.Messenger.Tests`, the host tests you touch and `Nx.Architecture.Tests` pass.

## Verification

Build each changed `.csproj` and run the test projects above, one `dotnet` command at a time, with the flags in `AGENTS.md`. Say what only CI ran.

## Out of scope

- Several attachments in one message in the inbox, an album view, sending several photos at once, stickers and shares without a file.
