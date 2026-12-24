# 554 — Replies written in Meta's Page inbox appear in the conversation

> **Type:** fix (omnichannel)
> **Scope:** `Nx.Sidecar`, inbound apply, portal text
> **Depends on:** none. 556 (customer push) may edit `ApplyInboundResult`, `InboundMessageFanOut`, the inbound message store or its in-memory double: whichever merges second rebases, keeps both changes, and no push for a customer message fires for a message the account sent.
> **Declared paths:**
> - `satellites/Nx.Sidecar/Messenger/MessengerWebhookProcessor.cs`
> - `satellites/Nx.Sidecar/Serialization/`
> - `server/Nx.Domain/Omnichannel/ApplyInboundResult.cs`
> - `server/Nx.Infrastructure/Persistence/Omnichannel/PostgresInboundMessageStore.cs`
> - `server/Nx.Application/Omnichannel/Inbound/InboundMessageFanOut.cs`
> - `wasm/Nx.Web/Resources/Strings.resx`
> - `wasm/Nx.Web/Resources/Strings.en.resx`
> - `tests/server/Nx.Server.TestDoubles/InMemoryOmnichannelStore.cs`
> - `tests/satellites/Nx.Sidecar.Tests/`
> - `tests/server/Nx.Host.Tests/`
> - `tests/server/Nx.Application.Tests/`
> - `docs/deploy/messenger-webhook.md`
> - `.agents/skills/omnichannel/reference/messenger.md`
> - `docs/execution/554-messenger-page-replies-in-history.md`

## Findings (master 9dffd7c5)

1. `MessengerWebhookProcessor.ProcessAsync` skips every echo (line 193). A reply written in Meta Business Suite or the Page inbox never reaches Nx: the history is incomplete and the customer still counts as waiting. `docs/deploy/messenger-webhook.md:18` subscribes `messages` only.
2. The server side already handles a message the account sent (Zalo from the phone uses it): `InboundEventPayload.IsSelf` is copied by `InboundMessageMapper`, and `PostgresInboundMessageStore` stores it as `Outbound`/`Sent` with no member (lines 103-104). `MessageAppendSql.UpdateConversationAfterMessage` then does not move `last_inbound_at` (line 44, so the 24-hour window is not extended), ends a wait that started no later than the message (line 47), records it for the care figures with no member, and leaves a resolved conversation resolved. Unread counts take inbound rows only (`ConversationSql.cs:31`). No SQL change is needed for any of this.
3. Meta's `message_echoes` reference: `sender.id` is the Page, `recipient.id` the person, `message.app_id` the app that sent it, `message.metadata` only what the sending app set; text and attachments have the shape of customer messages. It names the Page inbox app id as `26390203743090`; Meta's changelog (14 September 2021) and Handover Protocol pages name `263902037430900`. Meta says nothing about the order of an echo and the Send API response, whether the metadata of an uploaded file comes back, or which `app_id` an instant reply or away message carries.
4. `InboundMessageFanOut.PublishCommittedAsync` asks for automatic distribution after every new direct row (lines 68-71), whoever wrote it, and `RoutingEngine` checks only that the conversation is open and unassigned. The queue drain takes only waiting conversations (`RoutingSql.ListQueuedConversations`). An echo would assign an agent to a conversation nobody waits in, including one the echo created, where the reply window is closed.
5. `Stats_Help` in both portal resx files (line 1273) says replies typed in the Page's own inbox are not seen.

## Tasks

1. **One rule for echoes:** stage an echo only when its `app_id` is one of the two Page inbox ids of finding 3 (constants in the Sidecar, with a comment that Meta publishes both). The thread is `recipient.id`, `IsSelf` is true, and text, quote, attachments and event keys work as for a customer message. Every other echo stays skipped: Nx's own sends, other apps, no `app_id`. So nothing depends on `metadata`, on the stored `mid` or on which of the echo and the send response comes first. An `app_id` of an unexpected JSON type must not make the body unreadable: that item is skipped and the others are staged.
2. **No distribution for the account's own messages:** `ApplyInboundResult` says that the account wrote the row (both stores set it), and the fan-out does not route then. It still publishes the message and the summary. This holds for every platform, without looking at the channel kind.
3. Rewrite the sentence of `Stats_Help` in both languages: replies typed in the Page's own inbox are counted like replies from the phone; automatic replies and other apps' messages are not seen.
4. Deployment guide: subscribe `message_echoes` next to `messages`, for the app's webhook and for the Page's subscription; old messages are not fetched. Say that after connecting, the operator sends one reply from Business Suite and sees it in Nx, and checks that an instant reply or away message does not appear (if one does, turn it off in Meta: it would count as an answer). Delete the guide's line that names `MessengerInboundTranslator`: no such file exists.
5. Messenger skill reference: the echo rule of task 1 and why it is not a `metadata` filter.
6. Tests with synthetic ids.

## Definition of done

- [ ] `Nx.Sidecar.Tests` (no database): an echo with either inbox id, as a JSON number, stages a payload with `ThreadId` = the recipient and `IsSelf` true; one with two attachments stages two events keyed as for a customer message.
- [ ] Same project: an echo from another app id (with `nx:` metadata and without), with no `app_id`, with an `app_id` that is an object, or with no recipient stages nothing, and a customer message in the same body is staged. The same echo delivered twice stages one row.
- [ ] `Nx.Host.Tests` (no database, staging through the Sidecar as `MessengerMultiPhotoInboundTests` does): a customer message and then an inbox echo give one conversation with an `Outbound`, `Sent` second message, `WaitingSince` null and `LastInboundAt` still the customer's time, and the second apply result says the account wrote it.
- [ ] `InboundMessageFanOutTests`: a result for an account message is not routed and is still published.
- [ ] `PostgresOmnichannelStoreIntegrationTests`: the apply result of an `IsSelf` message says so, a customer message's does not.
- [ ] Both `Stats_Help` values no longer say that Page inbox replies are unseen.
- [ ] Each new test of behaviour that changes fails when its change is reverted (the cases of echoes that stay skipped guard the rule against a wider one).
- [ ] The PR text lists what was not checked: no real Facebook Page was used, so the `app_id` of Business Suite replies and of Meta's automatic replies is taken from Meta's pages and not observed; and the limit under Out of scope.

## Constraints

- D3, D14: no new route, no call to Meta from the Sidecar, no comments or Instagram. D15: no branch on the channel kind.
- `InboundEventPayload.CurrentVersion`, `WireProtocol.Version`, the schema, `MessageAppendSql` and the settings do not change.
- Do not take every echo except those whose metadata starts with `nx:`: it counts automations and other bots as answers and trusts Meta to return the metadata of every upload.
- No PSID, `mid` or text in a log line.

## Verification

`Nx.Sidecar.Tests`, `Nx.Application.Tests`, `Nx.Host.Tests`, `Nx.Web.Tests` and `Nx.Architecture.Tests` as `AGENTS.md` says.

## Out of scope

- A "sent from Facebook" label, unsend (`is_deleted`), delivery, read and reaction events, events in the `standby` array, fetching older messages.
- A known limit, to be named in the PR: placement treats a message older than everything stored as history. If an inbox reply is applied before the first customer message of a new conversation (that message's file is still being fetched, or Meta delivers out of order), the customer message gets no unread, wait, routing or reply window until the customer writes again. In an older conversation the same order instead leaves it marked waiting although answered, until the next reply. Do not change `InboundPlacementPolicy` or `MessageAppendSql` here.
