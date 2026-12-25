# 633 — A message recalled in Zalo is shown as recalled, not as a new unknown message

- Type: `fix(omnichannel)`
- Scope: the Zalo connector's inbound path
- Depends on: nothing. 632 runs in parallel and also edits `ZaloInboundMapper.cs`, `Logging.cs` and `Program.cs`: keep edits there small.
- Declared paths:
  - `satellites/Nx.Connector.Zalo/Inbound/**`, `satellites/Nx.Connector.Zalo/Runtime/**`, `satellites/Nx.Connector.Zalo/Internal/Logging.cs`, `satellites/Nx.Connector.Zalo/Program.cs`
  - `server/Nx.Abstractions/Persistence/Omnichannel/IMessageStateStore.cs`, `server/Nx.Infrastructure/Persistence/Omnichannel/MessageStateSql.cs`, `server/Nx.Infrastructure/Persistence/Omnichannel/PostgresMessageStateStore.cs`
  - `tests/satellites/**`, `tests/server/Nx.Application.Tests/**`, `tests/common/**`
  - `docs/execution/633-zalo-recall-is-a-recall.md`

## Findings (master bd2cbf21; the owner reported it with a screenshot of 0.0.5)

1. An agent recalled a message in Nx. The message turned to "Tin nhắn đã được thu hồi", and a minute later a new row "Tin nhắn chưa hỗ trợ — xem trên điện thoại" appeared, though nobody had sent anything.
2. Zalo reports a recall as a message event. `Zalo.Net`'s listener passes it on like any message (`ZaloWsListener.ParseMessageEvent`), with `MsgType` and the raw `Content`. `ZaloContentClassifier.Classify` knows no such type, so it answers `Unsupported` and the connector stores `[unsupported]` as a new message.
3. The same happens when the customer recalls a message, or the account's owner does so on the phone: the original stays readable in Nx and an unknown row is added.
4. The right effect exists: `IMessageStateStore.MarkRecalledByProviderIdAsync` sets `recalled_at` in either direction, and the trigger on that column reaches the clients through the delivery relay. Only the agent's own recall command calls it.

From public descriptions of the protocol (not verified here): the type is `chat.undo`, and the content is an object with `globalMsgId` and `cliMsgId` of the recalled message, as numbers or strings, next to `deleteMsg`, `srcId` and `destId`; the event's own `msgId` is a different one. Verify this against public sources of Zalo web clients before you rely on it, and say in the PR what you found. Never use a real account.

## Decided

1. A recall event marks the recalled message and stores no message, whoever recalled it. It raises no unread count, no notification, no routing, no picture check.
2. It is found by the provider's message id within the same account and thread, for direct and group threads. A recall already recorded changes nothing.
3. The original can still be on its way through `omni_inbound_event` when the recall arrives. A recall that finds nothing is tried again after 5 seconds, 30 seconds and 2 minutes, then dropped with one log line. The wait never holds up the next message, is bounded in number, and ends at shutdown.
4. A recall event without a usable id is dropped with a log line and stored as nothing.
5. An event that only removes a message for the account itself (`chat.delete`, or `deleteMsg` where the source shows that meaning) is not a recall: it stores nothing and marks nothing.
6. The replay after a reconnect may bring the same event again: the result is the same. Recalls inside the history backfill follow the same rule where the entry carries the id, and stay skipped otherwise.
7. Logs carry the account id and the outcome only.

## Definition of done

1. Tests of the classifier with the content as `JsonObject` and as `JsonElement`, ids as number and as string, missing, zero and malformed.
2. Tests through `ZaloInboundMapper.HandleAsync`: an agent's, the owner's and a customer's recall; nothing is enqueued and the right message is marked.
3. The waits with a fake clock: found at the second try; never found; shutdown during a wait; a message behind the recall is handled at once.
4. A store test on real SQL if the SQL changes; a recall never marks an internal note, another thread's message or another organization's.
5. Every other unknown type is still stored as `[unsupported]`.

## Constraints

- No wire, migration, client or `Zalo.Net` change, no new environment variable, no provider call.
- Nx follows the platform here: a recalled message is hidden from agents as the present recall does it. What is kept of it in the database does not change.

## Verification

The Zalo connector's tests, `Nx.Application.Tests` for the touched classes and `Nx.Architecture.Tests`, each with its result; say what needs Docker.

## Out of scope

Removing `[unsupported]` rows already stored by earlier recalls; Messenger; the look of the rows (631).
