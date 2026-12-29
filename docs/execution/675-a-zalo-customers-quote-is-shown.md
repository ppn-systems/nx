# 675 — A Zalo customer's quote is shown

- **Type:** fix (Zalo connector)
- **Scope:** the message that a received Zalo message quotes
- **Depends on:** nothing to build. #886 (671) makes the other direction work and is about to merge; it changes `satellites/Nx.Connector.Zalo/Outbound/` only.
- **Declared paths:** `satellites/Nx.Connector.Zalo/Inbound/`, `tests/satellites/Nx.Connector.Zalo.Tests/`, `tests/server/Nx.Host.Tests/` (one integration test)

## Findings

- `InboundEventPayload.QuotedMessageId` (provider id of the quoted message) exists, `InboundMessageMapper` in the host passes it on, and `InboundMessageSql.InsertProviderMessage` finds the stored message of the same conversation or stores no quote. Messenger fills it (`MessengerWebhookProcessor`). `ZaloInboundMapper.ToPayload` does not, so a customer's reply to a message of ours shows as a plain message.
- `Zalo.Net` 1.1.2 has no quote member on `ZaloMessageEvent`, but gives the whole frame in `RawJson` for a live message. In the public Zalo web clients the frame has a `quote` object (`ownerId`, `cliMsgId`, `globalMsgId`, `cliMsgType`, `ts`, `msg`, `attach`, `fromD`, `ttl`) and `globalMsgId` is the `msgId` of the quoted message. Confirm this from a public source before you build on it and name the source in the PR. Numbers and strings both occur for ids.
- A history entry (`FromHistory`) has no raw frame: it stays without a quote.

## Decided

1. The connector takes only the quoted message's id out of the frame. The quoted text, the name in it and the frame itself go nowhere: not to the payload, not to a log (D17). `RawJson_IsNeverSerialized` stays true.
2. An absent, zero, non-numeric or malformed quote is no quote: the message is stored as before. Nothing in the quote can lose or delay a message.
3. Read the frame once and without reflection (`Utf8JsonReader` or `JsonDocument`), and only when it can hold a quote: most messages do not.
4. No new release of Zalo.Net, no change in the host, the schema or the wire.

## Definition of done

- Tests on the mapper: id as number and as string, one-to-one and group, own echo, no quote, `null`, wrong types, an id of 0, a broken frame, a message with a picture. Each asserts that the message itself is unchanged.
- The quoted text appears in neither the payload nor a log line (test).
- One host integration test with a Zalo account: a quote of a stored message is linked, one of an unknown message is stored without a link. It needs Docker: say so if it did not run.
- The PR says plainly that no real Zalo account was used.

## Verification

`Nx.Connector.Zalo.Tests`, `Nx.Host.Tests` without integration, `Nx.Architecture.Tests`, and an AOT publish of the connector if the environment can.
