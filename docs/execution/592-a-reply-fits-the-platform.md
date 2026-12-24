# 592: a reply too long for the platform is refused before it is sent

**Type:** fix (server and client, omnichannel)
**Scope:** the text length of a reply to a customer.
**Depends on:** prompt 585, which changes the composer. Start from an `origin/master` that contains `[exec/585]`.
**Declared paths:**
- `server/Nx.Application/Omnichannel/`
- `contracts/Nx.Contracts.Omnichannel/` (the XML comment of `MaxTextChars` only)
- `ui/Nx.UI.ViewModels/Workspace/Composer/`, `ui/Nx.UI.Components/Views/Composer/`
- `ui/Nx.UI.Core/Resources/`, `ui/Nx.UI.Core/Localization/LocalizationService.Strings.cs`
- `tests/app/Nx.UI.Tests/`, `tests/server/Nx.Application.Tests/`, `tests/server/Nx.Server.TestDoubles/`
- `docs/execution/592-a-reply-fits-the-platform.md`

## Findings

1. A Facebook message may have 2000 characters (`FacebookPageCapabilities.MaxTextChars`). `ComposerLimits.BodyFits` allows about 4000 on every channel.
2. `OutboundMessageService` compares with `MaxTextChars` only for a caption (`OutboundContentPolicy`). A plain text is claimed, stored and queued.
3. `MessengerMessageSender.cs:218-220` then fails it with `text_too_long`, which `OutboundFailureReasons` shows as a general failure. The agent sees "not sent" without a reason, and sending again fails again. The conversation no longer counts as waiting.
4. Prompt 301 kept text-only sends unchecked to change no behaviour in a refactoring; it is not a product decision.

## Decided

- Server: a text longer than `MaxTextChars` of the channel is refused before anything is claimed or stored, with the status a caption gets today. A replay of a message that was already accepted still gets its first answer.
- Client: the composer of a customer conversation uses the limit of its channel from `ChannelCapabilitiesTable`, never a branch on the platform. Too long: the text stays, sending is off, and the notice names the limit. Same place and style as the present notice.
- An internal note is not sent to the platform and keeps the general limit. Switching between note and reply judges the text again.
- A quick reply that does not fit is put into the composer and judged there, never cut.
- Count the way the connector counts (check it: UTF-16 units or code points), so that the two never disagree.

## Definition of done

- [ ] Server: 2000 characters on Facebook go out, 2001 are refused, and no message, claim or job row exists; Zalo keeps its own limit; a replay of an accepted message is answered as before.
- [ ] Client: the same bounds through the composer view, for the send button, Enter, an expanded emoji shortcut and a quick reply; a note of 3000 characters is sent.
- [ ] The notice in both languages names the limit of the channel.
- [ ] A change of the room from a long to a short limit judges the text again.
- [ ] Each rule fails a test when it is taken out; list the breaks you tried.

## Constraints

- `AGENTS.md` D11, D14, D15. Skills `omnichannel`, `avalonia-client`, `testing`. No wire change.

## Verification

`tests/server/Nx.Application.Tests`, `tests/app/Nx.UI.Tests`, `tests/architecture/Nx.Architecture.Tests`, builds of `server/Nx.Host` and `app/Nx.Desktop`.

## Out of scope

- Splitting a long reply into several messages; more failure reasons.
