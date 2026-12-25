# 620 — Messenger: a reply that never left is tried again, and a refusal says so

- **Type:** fix
- **Scope:** Messenger connector, inbound store
- **Depends on:** none
- **Declared paths:**
  - `satellites/Nx.Connector.Messenger/Outbound/**`, `satellites/Nx.Connector.Messenger/Graph/**`
  - `satellites/Nx.Satellites.Runtime/Outbound/OutboundJobLedger.cs` (only if the retry of finding 1 needs it)
  - `server/Nx.Abstractions/Persistence/Omnichannel/IChannelAccountStore.cs`
  - `server/Nx.Infrastructure/Persistence/Omnichannel/ChannelAccountSql.cs`, `PostgresChannelAccountStore.cs`
  - `server/Nx.Infrastructure/Persistence/Omnichannel/PostgresInboundMessageStore.cs`, `InboundMessageSql.cs`
  - `server/Nx.Application/Omnichannel/Inbound/InboundMessageFanOut.cs`
  - `satellites/Nx.Sidecar/Endpoints/MessengerWebhookEndpoints.cs`, `satellites/Nx.Sidecar/Messenger/**` (finding 5 only)
  - `tests/satellites/**`, `tests/server/Nx.Application.Tests/**`, `tests/server/Nx.Server.TestDoubles/**`

## Findings (read on `origin/master` 9ced957b; nothing was reproduced)

1. **A reply that never left the server fails for good and is said to have perhaps arrived.** `MessengerMessageSender.DeliverCoreAsync` turns every `HttpRequestException` into `SendOutcomeUnknown`. A failed name lookup, a refused connection or a failed TLS handshake happens before the request is written, yet every reply queued during such an outage is lost this way.
2. **A new customer's first photo can leave a conversation nobody can reply to.** The photo waits for its file. When staff answer meanwhile from the Page inbox, the echo creates the conversation with `last_inbound_at` null. The photo is then older than the first stored message, so `PostgresInboundMessageStore` takes the `Prepended` branch and returns before anything sets `last_inbound_at`. `ReplyWindowPolicy.Deadline` treats that as a window that closed long ago.
3. **A clear refusal by Meta is shown as "may have arrived".** The last arm of `MessengerGraphErrorMap.Classify` is `Unknown` also for a parsed error of an HTTP 4xx answer whose code is not in the table.
4. **The failure of an old token overrides a reconnect or a disconnect.** A batch keeps the account record and the token it read first. When an administrator connects the Page again or disconnects it meanwhile, a later send of that batch gets error 190 and `SetChannelAccountState` writes `NeedsRelogin` without looking at the present state.
5. **Suspected only:** the webhook refuses a body over 1 MiB (`MessengerMaxBodyBytes`) with 413, for ever. Meta's documentation speaks of batches of many updates after an outage.

## Decided

- Finding 1: `HttpRequestError.NameResolutionError`, `ConnectionError` and `SecureConnectionError` mean that nothing was sent: `TransportError`, retryable under the existing delivery policy, and the later messages of the conversation wait as they do for any other retry. Every other transport fault, and any deadline, stays `SendOutcomeUnknown` and is never sent again. First prove with the real `SocketsHttpHandler` against local listeners which error each stage raises (closed port, unknown name, TLS failure, connection cut after the request was written, cut on a reused connection), and that none of the three can follow a written request. If one can, leave that one as unknown and say so. Check that the retry takes the send fence again and that a stale claim is still never sent twice.
- Finding 2: a customer's message that lands before the stored ones sets `last_inbound_at` to the later of the present value and its own time, in the same transaction under the lock already held. Unread, waiting state and routing stay untouched, because the shop has already answered. When the value changed, those who see the conversation learn the new reply deadline (the summary is published as after any other message).
- Finding 3: a parsed Graph error with a 4xx status and a code other than 1 and 2 is `Fail` with `ProviderApiError`. A 5xx, an answer without a readable error, and a 2xx without an id stay `Unknown`. Read Meta's present error page first; a listed code that says "may have been processed" stays `Unknown`. The pinned rows of `MessengerGraphErrorMapTests` change accordingly.
- Finding 4: this write goes through its own store operation that applies only while the account is still `Active` and `last_connected_at` is the one of the batch's account record. When it does not apply, the rest of the batch is not failed for the old token: it reads the account and the token again, once per batch.
- Finding 5: read Meta's webhook documentation. Only when it allows batches that can pass 1 MiB, raise the limit to 4 MiB, and only if the number of bodies held in memory at once before the signature is checked has a bound; otherwise change nothing and report what is missing.

## Definition of done

- [ ] Finding 1: each stage against a real local socket; the retry sends exactly once; a fault after the request was written is never sent again.
- [ ] Finding 2 on PostgreSQL: echo first, then the older photo: the reply window is open until 24 hours after the photo, and a reply is accepted; no unread, no waiting state, no routing; an older own message changes nothing; a newer `last_inbound_at` is never lowered. The publish is tested through the fan-out.
- [ ] Finding 3: the table, and one send through the sender for a refused and for an unreadable answer.
- [ ] Finding 4 on PostgreSQL and through the sender: reconnected, disconnected and unchanged account; the rest of the batch after a reconnect.
- [ ] Each test fails when its production line is reverted.

## Constraints

- No migration and no wire change. Nothing calls the real Meta service. No page token, name or message text in logs. No platform name outside its connector (D15).

## Verification

`Nx.Connector.Messenger.Tests`, `Nx.Satellites.Runtime.Tests` if the ledger changed, `Nx.Sidecar.Tests` if the limit changed, `Nx.Application.Tests` (with PostgreSQL), `Nx.Architecture.Tests`, and an AOT publish of the Messenger connector if the environment can.

## Out of scope

Replies stuck longer than 24 hours, a profile read for customers, `standby` events, customer unsend, the Zalo connector.
