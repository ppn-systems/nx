# 591: a customer keeps their name when a message carries none

**Type:** fix (server, omnichannel)
**Scope:** the name of a contact and of a channel identity when an inbound message comes without a name.
**Depends on:** nothing open.
**Declared paths:**
- `server/Nx.Host/Omnichannel/` (`InboundMessageMapper.cs` and its callers)
- `server/Nx.Abstractions/Persistence/Omnichannel/` (the inbound input), `server/Nx.Infrastructure/Persistence/Omnichannel/PostgresInboundMessageStore.cs`, `InboundMessageSql.cs`
- `tests/server/Nx.Application.Tests/`, `tests/server/Nx.Host.Tests/`, `tests/server/Nx.Server.TestDoubles/`
- `docs/execution/591-a-customer-keeps-their-name.md`

## Findings

1. `InboundMessageMapper.cs:54`: for a direct thread without a contact name, and for the account's own messages, `DisplayName` becomes the thread id. The store cannot tell that from a name.
2. The Messenger webhook never sends a contact name. Zalo sends one, except in a frame with an empty name.
3. `PostgresInboundMessageStore` takes the contact of the existing conversation, which after a merge is the surviving contact, and for a message of the customer runs `UpdateContactProviderName`: `display_name = COALESCE(override, <thread id>)`. `UpdateIdentityProfile` writes the identity the same way.
4. So: an agent merges the Facebook contact of a customer into their Zalo contact. The next message on Facebook renames the customer to a long number in every list, and the next one on Zalo renames them back. Only a name typed by an agent is safe. Prompt 159 decided that the survivor keeps its name.
5. Groups already do it right: a missing title stays empty and never renames.

## Decided

- "The provider gave no name" reaches the store as such. The thread id is used as a name only for the first insert of a contact or an identity.
- A message without a name changes neither the name of the identity nor that of the contact.
- A real name still replaces a name that is only the thread id, also on a contact with several identities.
- Two real names on one merged contact: the contact keeps the name it has. The name of the identity follows its own provider. A contact with one identity follows its provider as today. A name typed by an agent wins, as today.
- No clean-up of names already overwritten: the next real name or an agent repairs them. Say this in the PR.

## Definition of done

- [ ] On PostgreSQL: merge a Messenger contact into a named Zalo contact, receive on Messenger, then on Zalo: the name never changes; the two identities keep their own.
- [ ] The other direction: the survivor is named by its thread id only, and a Zalo message with a name names it.
- [ ] A single Messenger contact without a name is still inserted with the thread id, and a second message changes nothing.
- [ ] The account's own message, sent from the phone, renames nobody; a group behaves as before.
- [ ] The conversation event sent to the clients carries the kept name, not the thread id.
- [ ] The in-memory double follows the same rules. Each rule fails a test when it is taken out; list the breaks you tried.

## Constraints

- `AGENTS.md` D7, D9, D15 (no branch on `ChannelKind`), D17 (no name in a log). Skills `omnichannel`, `postgres-and-tenancy`, `testing`.
- Lock order: conversation, then contact. No migration expected; if one is needed, stop and report.

## Verification

`tests/server/Nx.Application.Tests`, `tests/server/Nx.Host.Tests`, `tests/architecture/Nx.Architecture.Tests`, build of `server/Nx.Host`.

## Out of scope

- Reading a customer's name from Facebook; the merge itself; any screen.
