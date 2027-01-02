---
name: omnichannel
description: >-
  Rules for the Nx omnichannel inbox: Zalo personal and Facebook Page
  Messenger, the platform capability table, connector satellites and the
  shared runtime, the inbound and outbound pipeline through PostgreSQL, the
  Sidecar webhook, contacts and merge, assignment and routing, tags, notes and
  quick replies, and the owner's Zalo scope and its limits. Use for any change
  under satellites/, contracts/Nx.Contracts.Omnichannel or omnichannel code in
  server/, ui/ or wasm/, and before proposing any Zalo or Messenger feature or
  a new platform.
---

# Omnichannel

Owner decisions that apply: D3, D4, D14, D15, D16, D17. The two below are written out in full here; `AGENTS.md` holds their short form.

## Multi-platform standard (D15, complete)

(a) One compiled capability table, `ChannelCapabilitiesTable` in `contracts/Nx.Contracts.Omnichannel`, is the only place that names a platform. Domain, Application, Handlers, Host and every client never branch on `ChannelKind` outside it.

(b) Each platform is its own isolated connector satellite built on the shared runtime `satellites/Nx.Satellites.Runtime` (`IChannelConnector` plus optional capability interfaces, resolved by interface cast inside the connector process). The runtime names no provider, and no connector references another connector or the Host.

(c) A new platform changes only: one table row, one `satellites/Nx.Connector.<Platform>` project on the shared runtime, one subclass of the shared outbound delivery contract test, and zero changes to the `omni_inbound_event` and outbound tables.

(d) A new platform that needs an inbound webhook requires an explicit owner amendment of the Sidecar list in D3 (today Facebook only). Nobody adds one by implication, and the route allow-list in `SidecarWebhookStructureTests` is not "fixed" by adding a string.

When a platform differs, add an init property to `ChannelCapabilities` whose default means "unsupported", set it in the rows of the platforms that have it and in the pinned rows of `ChannelCapabilitiesTableTests`, then read the capability. Architecture guard tests turn a `ChannelKind` branch red; this is the remedy they expect. The practical file list for a new platform is in [reference/new-platform.md](reference/new-platform.md).

## Zalo personal scope (D16, complete; owner decision 2026-12-20, amended 2026-12-31)

Allowed, each as its own later prompt, always agent-initiated and rate-limited per account:

- Zalo group chat: receive and reply in groups the connected account already belongs to, and see the participants.
- Polls of a Zalo group the account already belongs to: see them, vote, create, and end the account's own. One poll and one group per agent action, limits enforced on the server, an audit row with ids only. Who voted is never stored or shown.
- Friend requests and find-by-phone: manual, one at a time (one target per agent action, no UI that accepts a list), with per-account daily caps and cooldowns enforced on the server and recorded in an audit row with ids only; never bulk, never scanning.
- Friend requests the account receives: each shows as a card in the conversation of the person, who is marked a stranger, and an agent with `omnichannel.conversation.handle` accepts or declines it, one at a time. Nothing answers by itself. A received request is not the customer writing: it starts no waiting time, care count or deal, and no push beyond the assignment's.
- Conversation pin, mute and labels sync.

**Built features are on** (owner decision 2026-12-31): every built Zalo personal feature works without setting anything. A new Zalo feature the owner approved ships on by default, with a variable that turns it off.

Still forbidden: bulk or marketing messaging, bots and auto-replies, automatic answers to friend requests, automatic votes, one poll sent to several groups, contact-list scraping or import from the phone book, bulk phone-lookup sweeps, and group administration (create, rename, add or remove members, change roles).

These features carry Zalo account-ban risk and Vietnam PDP exposure. Phone numbers and group member data are personal data: no phone number, member name or message text in logs, push payloads or audit payloads; list views mask them by default; PDP export and erase cover them.

**The terms-of-service risk is disclosed.** Connecting a Zalo account shows a warning that cannot be dismissed, every Zalo inbox carries a persistent badge, and an organization admin acknowledges the warning; the acknowledgement is stored with who, when and the version of the text: in the audit log (`AuditAction.ChannelAccountWarningAccepted`), written in the transaction that stores the sign-in command, because the connector writes its result over that command and retention removes it. This applies to every one of the features above, and the prompt that ships the first of them must raise the acknowledgement text version (`ChannelAccountService.QrLoginWarningVersion`, shown by the portal's `QrLoginFlow`). Built: the warning (version 2) on connect, and the header badge on every conversation of a platform whose `ChannelCapabilities.UnofficialInterface` is set.

Read [reference/zalo-personal.md](reference/zalo-personal.md) before touching the Zalo connector or any feature above: it holds the limits that are safety measures, the provider calls that must never be used, and library behaviour that cannot be read from this repository.

## Rules for every channel

- **A customer never receives a message that an agent did not send.** No automatic sends, no bots; a quick reply expands into the composer and the agent presses send. Anything else is a new owner decision.
- **The Host never calls a provider and never downloads provider media.** Connectors do, in their own process, and talk to the Host only through PostgreSQL rows and `LISTEN/NOTIFY` with a periodic sweep (D4).
- **A provider action with an unknown outcome is not retried**: a send after the request left, a recall, a seen marker, a friend request. A timeout may have reached the provider, and a retry means a duplicate message to a customer or a ban signal. The shared outbound contract test pins this.
- **An outbound file is prepared by `OutboundAttachmentLoader`** (`Nx.Satellites.Media`), before the send fence. Its types and sizes come from the platform's capability row, and an image declared as another image type is sent as what its bytes are when the row lists that type; the `*_MEDIA_MAX_BYTES` variables limit downloads only. `OutboundAttachmentContractTests` pins what every sender refuses.
- **Inbound is idempotent on the provider's event key.** Providers replay, so every derived effect (unread count, routing, notification) hangs off "this insert created the row", never off "an event arrived".
- **One inbound payload shape for every platform.** `InboundEventPayload.CurrentVersion` is compared for equality and rows with another version are dead-lettered. Changing the shape is a coordinated change of Sidecar, both connectors and Host in one PR; do not bump the constant as hygiene.
- **A provider media URL is never kept.** Media is re-hosted into Nx storage and the URL is removed from the stored payload on every outcome.
- **Every change a client shows moves the message's change cursor** (`omni_message_change`), and database triggers do it at commit time; no statement writes the cursor itself. A column of `omni_message` is counted unless the trigger's ignore list names it; put only columns no client sees on that list. While the stamp holds the organization's counter row, no row with a foreign key may be written and no other row locked: PostgreSQL re-checks the keys of a row a transaction updates twice, which locks the parent and deadlocks against send, inbound apply and erasure. Chunk any mass update of messages (commit time grows with the square of the row count).
- **A reply leaves only through the channel account of its conversation**, never through another account's session.
- **The file library (D12, D14) holds the files of customer conversations, whoever sent them.** Deleting one removes Nx's copy only: the platform keeps its own, so no connector is asked to remove it. When the sender of a file is a member of a customer group chat and not the contact of the conversation, the list never carries the name, only "a member of the group" (D17); the name comes with the reply that opens the file, which is audited. A contact of a direct conversation is shown by the shown name, as in the CRM, and no phone number appears anywhere. The rights and the audit are in `identity-and-privacy`.
- **Provider credentials are write-only**: Zalo session material and Facebook Page tokens are stored encrypted, bound to organization and account, never returned to a client, logged, audited or placed in a notification.
- **Lock order: conversation, then contact; several rows of one table in id order.** A contact merge, inbound apply and tag writes rely on it. A writer that holds a contact must not then lock a conversation, and a writer that creates a conversation for an existing contact first locks that contact (`FOR NO KEY UPDATE`) and checks that it was neither merged away nor erased. Nothing is merged onto an erased contact.
- **Tags and quick replies belong to Nx.** They are never synchronised with a provider's own labels or quick messages.
- **Contacts**: merge keeps the current contact as survivor, stays inside one organization, and is logged with ids only. A contact with a group conversation is neither survivor nor source (the server decides under the merge's locks, the client offers none), and the caller must see the survivor and every source, or the answer is `NotFound`. A sender in a Zalo group is never turned into a contact; the group is the contact. Phone detection runs only on a fresh message written by the customer and never overwrites a phone an agent entered.
- **Account events to agents are filtered per connection**: managers get the full account state, others a redacted one.
- **Account health is written in two places**: the SQL statements that write `state` also keep `down_since`, and every connector stamps `served_at` at the start of its sweep for the accounts it really serves (`ServedAccountStamp`). A new connector must do the same, or an administrator sees its accounts as not served.
- **Seeing every conversation and being allowed to assign are two questions with one permission.** Where the code asks what a member sees (a conversation, a contact, a realtime event), it asks `SeesEveryConversation()` (`VisibilityPolicy`); where it asks what they may do, it asks for `omnichannel.conversation.assign` (`CallerAccessGuard.MayAssign`).
- **A publish after a commit belongs to no request**: it goes through `AfterCommit.PublishAsync` (`server/Nx.Application/Internal`), which passes a token that never cancels and lets nothing but `OutOfMemoryException` out. That covers the store reads that only build the event.
- **Permission is checked twice**: the handler carries `[RequirePermission]` with the operation's node, and the Application service checks again. A handler goes without the attribute only when its reply is a typed `*Reply` and the service returns the refusal inside it; then it carries `[PermissionCheckedByService]` with that node instead (see `wire-and-handlers`). Never add that attribute, or an entry in `s_handlersWithoutRbacNode`, to turn the parity test green.

Messenger specifics (signature check, Page token, the 24-hour window) are in [reference/messenger.md](reference/messenger.md).
- **A new statement that adds an assignee queues the push in the same transaction** (`CustomerPushSessionQueries.QueueAssignmentAsync`, with the member who did it). A push row is never queued after the commit: a crash would lose it and a replay would repeat it.
- **Customer-care figures are counted when they happen.** `UpdateConversationAfterMessage` records an ended wait (`omni_answered_wait`) and the quarter-hour counters (`omni_care_count`) in the statement that sets or clears `waiting_since`, for single customers only, never for groups. Ids, times and counts only; the report never reads `omni_message`. A new path that answers a customer must go through that statement, or it is not counted.

## Sales care (owner decision 2026-12-29)

The app helps an agent look after a customer until there is an order. It is not order management.

- A customer has at most one open deal and at most one open follow-up. A later purchase is a new deal, so it is counted again.
- A deal ends as won, with an amount, or lost, with a reason. Won and lost are outcomes, not steps; an organization names its own steps.
- Steps belong to a pipeline (owner, 2026-12-30). A deal points at its step only, so its pipeline is read from the step; add no pipeline column to `omni_deal`.
- A step stored without a pipeline belongs to the organization's first one, also when the previous release wrote it. Read steps through `DealSqlColumns.StageOfPipeline`, never by `pipeline_id` alone.
- A shared pipeline is changed with `omnichannel.conversation.assign`; a member's own with `omnichannel.pipeline.own` and `omnichannel.conversation.handle`. Use of a pipeline decides only where a customer may be put, never who sees a customer.
- The default pipeline is shared and for everybody, and cannot be archived or restricted. New deals start there.
- An erased member's pipelines become shared ones for nobody but managers, with their names.
- A follow-up only reminds the agent. Nothing is sent to a customer by a deal, a step or a follow-up.
- The app never opens a deal for a group.
- In the app, sales care is managed in the CRM section; beside a conversation the inbox shows it in one line.
- What an agent writes about a customer here is personal data: export and erasure cover it, and no log, push or audit payload carries it or the customer's name.
- In care = an open deal or an open follow-up. The list and its totals (`CustomerListSql`) apply who sees a contact inside the statement; the conversation rule lives once in `ConversationVisibilitySqlColumns`.
- Out of scope until the owner says otherwise: order forms, products, stock, prices, shipping, invoices and bulk messages.

## Where things are

Policies in `server/Nx.Domain/Omnichannel`; services in `server/Nx.Application/Omnichannel`; inbound staging and apply, relay and routing workers in `server/Nx.Host/Omnichannel`; the requests and results of connector commands, their status and reason words and their JSON context in `server/Nx.Abstractions/Omnichannel/Commands` (the service and the connector use the same record; register every new type there, and a word written to a result is a member of `ConnectorCommandStatuses` or `ConnectorCommandReasons`); the inbound payload record and its JSON context in `server/Nx.Infrastructure/Omnichannel`; SQL in `server/Nx.Infrastructure/Persistence/Omnichannel`; client capability policies and the app's presentation table in `ui/Nx.UI.Core/Channels`; the portal's presentation table in `wasm/Nx.Web.ViewModels/Screens/Omnichannel`. Both presentation tables name platforms, and `ClientChannelKindGuardTests` and `ChannelKindProductionGuardTests` allow-list them. D15 (a) names the capability table as the only place, so this is a difference between code and decision that the owner knows of through the drift list; it is not a second permitted place. Add no further one.

Tests: `tests/satellites/` (one project per satellite project; the shared contract test is `OutboundDeliveryContractTests` in `Nx.Satellites.TestDoubles`), `tests/server/Nx.Application.Tests`, `tests/server/Nx.Host.Tests`, and the guards in `tests/architecture/Nx.Architecture.Tests`.

A new connector environment variable follows the parity rule in `deploy-and-ci`. A new connector command kind keeps its number forever and carries no platform word in its name.

## Egress proxy per account (owner decision 2026-12-23)

An organization admin (`omnichannel.channel_account.manage`) may assign one fixed proxy to a channel account; it is optional, and `ChannelCapabilities.EgressProxy` says which platforms take one.

- One proxy per account. No rotation, no pools, no automatic change after a provider block: a proxy is not a way around D16 or a ban.
- Fail closed: a proxy that is missing, unreadable, internal or unresolvable never leads to a direct connection; the account is `Degraded` with `proxy_unavailable`. An `IWebProxy` never answers "no proxy", or .NET connects directly.
- A refused CONNECT (`HttpRequestError.ProxyTunnelError`) is a proxy failure whatever its status. One failed DNS re-lookup keeps the last checked address; a second in a row, or an internal address, ends the listener.
- A send is retried only when the tunnel never opened (`ProxyTunnelError`, `ConnectionError` through a proxy); the account then shows `proxy_unavailable`. Once a tunnel had opened, never retry.
- A new account with a proxy is created together with its assignment (`TryCreateProxiedChannelAccountAsync`), so no row is ever left that would connect directly.
- A server abroad (owner decision 2026-12-30): the portal advises a proxy before a sign-in and asks for a confirmation; it warns and never blocks, and the server refuses nothing for it.
- The server's country (`NX_SERVER_COUNTRY`) comes from the deploy or the operator; no running process looks it up.
- Public addresses only. Media downloads stay direct through `GuardedMediaDownloader`, which never learns a proxy.
- No proxy host, port, user name or password in a log, exception text, audit row or notification. Credentials are write-only.

## Open questions that belong to the owner

Do not settle these inside a task: SaaS webhook topology (one receiver or one per shard), who owns the Meta app in self-host and one Zalo account connected in two organizations.

Masking in list views is not an open question: D17 decides it. Today a list never carries the phone number and there is no masking code, so a list that starts to carry phone numbers or group member data must mask them by default.
