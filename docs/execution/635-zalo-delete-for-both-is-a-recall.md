# Prompt 635: a Zalo message deleted for both sides is recalled, and the retries of a recall are proven

- Type: `fix`
- Scope: `satellites`
- Depends on: 633 (recall, PR 817, merged). In parallel: 632 (customer pictures and names, PR 818) edits `ZaloInboundMapper.cs` and `Program.cs`.

**Declared paths**

```
satellites/Nx.Connector.Zalo/Inbound/
satellites/Nx.Connector.Zalo/Program.cs
tests/satellites/Nx.Connector.Zalo.Tests/
docs/deploy/secrets-and-variables.md
docs/execution/635-zalo-delete-for-both-is-a-recall.md
```

## Findings

1. `ZaloContentClassifier.Classify` makes every live `chat.delete` a `Removal`: nothing is stored and nothing is marked. Descriptions of Zalo's web protocol give its content as an array of objects, each with `actionType` (0: removed for the person who did it, 1: removed for both sides) and the message ids `globalDelMsgId` and `clientDelMsgId`. With 1 the customer sees the message gone while Nx still shows it. This was never seen on a real account.
2. `ZaloRecallMarker` holds 256 waiting recalls for the whole process. Recalls out of a history load share them with live ones, so a load that names many unknown messages can push live recalls out.
3. The review of 633 named these as untested: a slot is free again after a retry ended; dispose waits for running retries (`Task.WhenAll`); a `DbException` is retried; the recalls of a second account.
4. `docs/deploy/secrets-and-variables.md` gives `AES256` as the example of `NX_S3_SSE`. Cloudflare R2 needs it empty (it encrypts by itself; see the prompt 634 page and its PR 816).

## Decided

- `chat.delete` whose content is an array (or one object) with `actionType` 1 and a usable `globalDelMsgId` is a recall of each named message, at most 50 per event; the ids go through the existing check. Anything else in `chat.delete`, an unknown shape or another `actionType` included, stays a removal: no row, no mark. `actionType` may be a number or a string.
- A history entry of this type follows the same rule as a recall in the history.
- `RecalledMsgId` becomes a list of ids; no second path beside it.
- A recall out of a history load waits with the same three retries, in a budget of its own (256 waiting, separate from the live 256), so that neither can push the other out.
- The documentation says that `NX_S3_SSE` stays empty for R2, and what `AES256` is for. Check the code for what other values do before writing about them.

## Definition of done

- [ ] Tests through `ZaloInboundMapper.HandleAsync`, with the content as the client gives it (`JsonElement`): 1 marks every named message, 0 marks none, a mixed array only those with 1, malformed entries are left out, more than 50 stop at 50, never a stored row.
- [ ] A text message whose text looks like such content stays a text.
- [ ] A test for each point of finding 3; one that a history load newest first, whose original is stored only after the first try, ends recalled; and one that a full history budget leaves the live slots free and the other way round. Fake clock; no wait of real seconds.
- [ ] The PR body says that no real account was used.

## Constraints

Read `omnichannel`, `csharp-conventions` and `testing`. No message text, name or id in a log. No wire change, migration or package.

## Out of scope

A message Nx sent in two parts (picture, then text) has one stored provider id: a recall of the text hides both, one of the picture hides nothing. Accepted for now.
