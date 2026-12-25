# Prompt 638: every message a connector cannot show has a sentence, on every platform

- Type: `fix`
- Scope: `omnichannel`
- Depends on: 636 (placeholders are not forwarded, merged).

**Declared paths**

```
contracts/Nx.Contracts.Omnichannel/Messages/
satellites/Nx.Connector.Zalo/Inbound/
satellites/Nx.Sidecar/Messenger/
server/Nx.Host/Omnichannel/InboundMessageMapper.cs
server/Nx.Infrastructure/Omnichannel/InboundEventPayload.cs
ui/Nx.UI.Core/Text/
ui/Nx.UI.Core/Resources/
ui/Nx.UI.ViewModels/Workspace/Timeline/MessageForwarder.cs
ui/Nx.UI.Components/Views/Timeline/IncomingMessageRow.axaml
tests/
docs/execution/638-every-placeholder-has-a-sentence.md
```

## Findings

1. A message without text and without a stored file is saved with a word in brackets as its body. The app turns only some of these words into a sentence (`ui/Nx.UI.Core/Text/MessageBodyDisplay.cs`); every other one is shown raw, and since 636 is also the only kind that can still be forwarded raw.
2. Written today and unknown to the app:
   - Zalo: `[chat.sticker]` (a sticker whose picture was not fetched, `ZaloInboundMapper` line 106 puts any message type in brackets), `[sticker]` and `[link]` (`ZaloContentClassifier`).
   - Messenger: `MessengerWebhookProcessor` line 227-232 writes `[message]`, `[attachment]` or the type Meta sent in brackets: `[image]`, `[video]`, `[audio]`, `[file]`, `[template]`, `[fallback]` and whatever Meta adds later. So a Facebook customer's picture that could not be fetched shows as `[image]`.
   - Host: `InboundMessageMapper.DefaultPlaceholder`, `[message]`.
3. The same words are constants in the connector and again in the app, held together by a test that reads the connector's source text.
4. From the review of 636, in `MessageForwarder`: the refusal of a placeholder says "not forwarded" also when an earlier target already has the message (the recalled case says `ForwardStoppedNotice` once `started`); and `IsBarePlaceholder` lets a placeholder with a file through, although a customer conversation never sends the file along, so the bare word would go out.
5. `IncomingMessageRow.axaml`: the avatar without an action sits 1 px to the right and 1 px lower than the one inside the button (measured 38×34 against 36×36).

## Decided

- One closed set of placeholder words lives in `contracts/Nx.Contracts.Omnichannel/Messages/`, named by what is missing and not by platform: picture, video, voice, file, sticker, link, missed call, answered call, unsupported. The words that exist and are shown today keep their value, so that stored rows keep their sentence. Both connectors, the host and the app use this set; the copies and the test that reads source text go.
- Each connector maps its provider's types to the set. A type it does not know becomes "unsupported", never the provider's own word. The provider's type may stay in the log as it is today, through the existing safe form.
- Every member of the set has a sentence in both languages, and a test over the whole set fails when one is missing.
- Nothing is done for rows stored earlier with other words.
- A placeholder is never forwarded, with or without a file, because the file does not go along. Once a target has the message, the notice is the one of a stopped forward.
- The two avatars lie in the same place, with and without a picture and with the admin key.

## Definition of done

- [ ] For each connector a test from the provider's event to the stored body, for every type in finding 2 and for an unknown one. No provider word reaches `InboundEventPayload.Placeholder`.
- [ ] A test through the timeline and the conversation list that a Messenger picture without a file shows the sentence.
- [ ] Tests for finding 4 and a measured one for finding 5, each failing without its change.

## Constraints

Read `omnichannel`, `avalonia-client`, `csharp-conventions` and `testing`. No wire, opcode or table change. The set names no platform (D15).

## Out of scope

Fetching media again; showing location cards, templates or shared links richly; the portal, which shows no conversation content (D12).
