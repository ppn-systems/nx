# 387 — Block replies after the platform's reply window

> **Type:** feat
> **Scope:** omnichannel
> **Depends on:** none (389 runs in parallel and also adds a field to `ChannelCapabilities`; the later merge combines both)
> **Declared paths:**
> - `contracts/Nx.Contracts.Omnichannel/Capabilities/**`, `Conversations/ConversationWire.cs`, `Messages/S2C/SendChannelMessageReply.cs`
> - `server/Nx.{Domain,Abstractions,Application,Handlers,Infrastructure}/**`: only omnichannel code
> - `socket/Nx.Socket/Omnichannel/**`, `app/Nx.Shell/Services/**`
> - `ui/Nx.UI.{Core,Storage,ViewModels,Components,Showcase}/**`: only the conversation model, the composer, the customer info panel and their texts
> - `tests/**`: tests, test doubles and golden files of the code above
> - `.agents/skills/omnichannel/**`: only the sentences that say the window is not built

## Context

The owner approved closing this gap on 2026-12-22. Meta accepts a normal Messenger reply only within 24 hours of the customer's last message. Today an agent can write and send after that, and the message fails later.

## Findings

- Verified: `omni_conversation.last_inbound_at` exists, is set from inbound messages and is read into `ConversationRecord.LastInboundAt`. No wire packet carries it.
- Verified: `OutboundMessageService.SendChannelMessageAsync` runs every check before the claim, which is the first side effect. It has no window check. It is the server gate for agent replies.
- Verified: the client has `ConversationRoomItem.MessengerWindowStatus`, bound in `ConversationDetailsView.axaml` through `CustomerInfoViewModel`. Only the showcase seed fills it.
- Verified: `MessageComposerViewModel` decides sending in `CanSend(string)`; internal notes use the same composer.
- Verified: the connector maps Graph error 10/2018278 to `window_closed` and fails the job without a retry.
- Hypothesis: `last_inbound_at` holds the provider's time of the message and is not moved by reactions, read events or our own echoes. Check it.

## Tasks

1. Add the reply window to `ChannelCapabilities` as a nullable duration: 24 hours in the Facebook Page row, none in the Zalo row and in `Unsupported`.
2. Put the rule in Domain as a pure policy: from the capability, the last inbound time and the current time it gives the deadline and whether a reply is allowed. No window means always allowed. A conversation with a window and no inbound message is closed.
3. Check it in `SendChannelMessageAsync` before the claim. The refusal must be distinguishable from every other failure on the client; add a field to the reply if the status alone cannot say it. Internal notes are never blocked.
4. Send the deadline with the conversation (`ConversationWire`; `0` = no window), computed on the server, and keep it current when a customer message arrives.
5. Client: when the window is closed, the composer blocks sending text, files and quick replies to the customer, keeps the draft, still allows internal notes, and says why in one sentence. While it is open, the customer info panel shows the time left; replace the fields named after Messenger by names without a platform. Both must change without a new event when the deadline passes, and open again as soon as a customer message arrives.
6. When a message was accepted in time and the provider still refused it with `window_closed`, show that reason at the failed message if the client already receives delivery errors; otherwise say in the PR what is missing.

## Constraints

- No branch on `ChannelKind` outside the capability table (D15).
- Never send automatically when the window opens again.
- Do not implement the `HUMAN_AGENT` tag or any other message tag. It needs Meta's approval of the app and is a later owner decision.
- Use `TimeProvider` everywhere; tests use a fake clock that advances on an armed timer, never `Task.Yield()` loops.
- Texts in `vi-VN` and `en-US`.

## Definition of done

- [ ] A server test shows: allowed one second before the deadline, refused at the deadline, no claim, no row and no event on refusal; a channel without a window is never refused; a note is accepted after the deadline.
- [ ] A store or integration test shows that the deadline moves with a customer message and not with an agent reply.
- [ ] UI tests show: composer blocked when the deadline passes with the room open, draft kept, note still sendable, unblocked by a customer message.
- [ ] A test proves that the client reacts to the refusal of the server even when its own clock is wrong.
- [ ] Every `Verification` command exits `0` with `0 Warning(s), 0 Error(s)`.

## Verification

```pwsh
dotnet build server/Nx.Host/Nx.Host.csproj -c Release
dotnet build app/Nx.Desktop/Nx.Desktop.csproj -c Release
dotnet test tests/contracts/Nx.Contracts.Tests/Nx.Contracts.Tests.csproj -c Release --verbosity minimal
dotnet test tests/server/Nx.Application.Tests/Nx.Application.Tests.csproj -c Release --verbosity minimal
dotnet test tests/server/Nx.Host.Tests/Nx.Host.Tests.csproj -c Release --verbosity minimal
dotnet test tests/socket/Nx.Socket.Tests/Nx.Socket.Tests.csproj -c Release --verbosity minimal
dotnet test tests/app/Nx.UI.Tests/Nx.UI.Tests.csproj -c Release --verbosity minimal
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
```

## Out of scope

- The admin portal, routing, and changes to how the connector sends.
