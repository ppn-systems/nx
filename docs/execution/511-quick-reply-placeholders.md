# 511 — A quick reply fills in the customer's name before it is sent

> **Type:** fix
> **Scope:** chat client, omnichannel
> **Depends on:** nothing open
> **Declared paths:**
> - `ui/Nx.UI.ViewModels/Workspace/**`
> - `ui/Nx.UI.Core/**`
> - `ui/Nx.UI.Components/Views/Composer/**`, `ui/Nx.UI.Components/Views/Workspace/**`
> - `ui/Nx.UI.Showcase/**`
> - `app/Nx.Shell/Services/**`
> - `tests/app/**`
> - `.agents/skills/omnichannel/SKILL.md` (only if a rule there becomes wrong)

Read the `omnichannel`, `avalonia-client`, `identity-and-privacy`, `csharp-conventions` and `testing` skills first.

## Findings

1. `QuickReplyRules` on the server accepts four placeholders in a quick reply: `{{contact.name}}`, `{{contact.first_name}}` (the last word of the name), `{{agent.name}}`, `{{account.name}}`. Nothing replaces them: the server stores the text, and `MessageComposerViewModel.InsertQuickReply` puts it into the composer as it is. An agent who does not notice sends the raw `{{contact.name}}` to the customer.
2. `InsertQuickReply` replaces the whole composer text. Something the agent had already typed is lost without a question. There is a second way in, the `/shortcut` suggestions of the composer (`ComposerAutocompleteEngine`); check both.
3. The rule stays: a quick reply only expands into the composer, the agent presses send.

## Tasks

1. One pure function replaces the four placeholders from the open conversation: the contact, the signed-in member, the channel account. It replaces each token once and never looks for tokens in an inserted value, so a customer called `{{agent.name}}` changes nothing. Both ways in use it.
2. A value the client does not have, an erased contact, or a name that is only a phone number or a masked one is not inserted. The token then stays in the text, and the composer says which one has to be filled in by hand.
3. A message to a customer that still contains one of the four tokens is not sent: the text stays, and the agent is told why in one sentence. Other text in double braces is not touched. Edits of a sent message and internal notes are checked only if they can reach the customer.
4. The names are those of the conversation the text is inserted into, also when the agent switches the conversation while the list of replies is open. A draft kept for another conversation is not changed.
5. Text already typed is kept: the reply goes in at the caret, or in place of the selection. Where the agent typed only the `/shortcut`, that is what is replaced. The caret is behind the inserted text. Undo works if the composer supports it today.
6. The list of quick replies shows its preview with the names filled in where they are known. In the editor of a quick reply the four placeholders are listed with what they stand for and can be inserted with a click.

## Constraints

- No server, contract or socket change. Nothing is ever sent without the agent.
- No name or text in a log.
- Vietnamese typing: inserting while the input method is composing must not lose or double a letter; follow what the emoji insertion does.
- Every new text in both resx files, plain Vietnamese.
- Prompt 507 (PR #663) changes colours in many views and may reach `master` first; keep view edits small and merge `master` when asked.

## Definition of done

- [ ] Tests for each token, a missing value, an erased contact, a phone number as name, a value that looks like a token, both ways in, the switch of the conversation, typed text kept, a send that is stopped and works after the text is corrected
- [ ] A test that the four tokens of the client are the four of `QuickReplyRules`, so neither side changes alone
- [ ] Rendered pictures of the reply list, the editor and the stopped send, light and dark, desktop and phone width, looked at by you; links in the PR
- [ ] Every command below exits `0`

## Verification

Build every project you changed and `app/Nx.Desktop`; build and test `tests/app/Nx.UI.Tests` and `tests/architecture/Nx.Architecture.Tests`.

## Out of scope

- Files in quick replies, "send at once", new placeholders, the admin portal.
