# 671 — A quote reaches the customer

- **Type:** fix (client, and the channel table where needed)
- **Scope:** replying with a quote in a customer conversation
- **Depends on:** nothing. PR #881 (668) shows the quote of a received message; #879, #880 and 670 run at the same time.
- **Declared paths:** `app/Nx.Shell/Services/`, `socket/Nx.Socket/`, `ui/`, `contracts/Nx.Contracts.Omnichannel/Capabilities/`, `server/Nx.Application/Omnichannel/`, `satellites/Nx.Connector.Messenger/`, `tests/`

## Findings

- A member presses Reply on a customer's message, writes and sends. The app draws the quote on the sent message (`BuildSent(..., quoteReply, ...)`), but `IChannelMessageSocketClient.SendChannelMessageAsync` has no parameter for it, so `SendChannelMessage.QuotedMessageId` is always empty. The customer gets a message without its context, the member believes otherwise, and other members see no quote either.
- The rest exists: `OutboundMessageService` checks the quote (`OutboundMessageRules.IsQuotable`), the job carries it, `ZaloMessageSender` sends it.
- The Messenger connector does not read `OutboundDispatch.QuotedMessageId`: a quote there would be dropped without a word once the app sends it.

## Decided

1. Text and attachment replies pass the quoted message on. What the member sees on the sent message is what was sent.
2. A quote the server would refuse is not offered: Reply is available in a customer conversation only for a message that `IsQuotable` accepts. An internal note keeps its quote only if it is stored with it; otherwise a note offers no quote. No sent message shows a quote that is not there after a restart.
3. Whether a platform can carry a quote is a row of `ChannelCapabilitiesTable` (D15), read by the server and the app. For Messenger, look in Meta's documentation for a reply to a message in the Send API: if it is documented and small, send it; otherwise the row says no and Reply is not offered there.
4. A message that is sent again after a failure keeps its quote, and the outbox of the app keeps it over a restart as it does for internal rooms.

## Definition of done

- Tests for the text path, the attachment path, sending again, and the outbox: the packet carries the id.
- A host test from packet to outbound job to what the Zalo sender receives.
- Tests for each kind of message that cannot be quoted: Reply is not offered.
- A refusal of the quote by the server is shown as a failed message, not as sent.

## Constraints

- D16: nothing automatic. No message text in logs.

## Verification

`Nx.Socket.Tests`, `Nx.UI.Tests` in parts, `Nx.Host.Tests`, `Nx.Application.Tests`, `Nx.Connector.Zalo.Tests`, `Nx.Connector.Messenger.Tests`, `Nx.Contracts.Tests`, `Nx.Architecture.Tests`.

## Out of scope

Quotes in internal rooms.
