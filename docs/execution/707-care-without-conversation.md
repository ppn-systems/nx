# 707 — Care for customers without a conversation

- **Type:** feature, follows from 703 (issue #936)
- **Scope:** a customer added by hand can have a deal and a task, and shows up in the same-phone hint. Server, wire and socket client; in the app and the portal only what the changed answers need. The new views are 704 and 705.
- **Depends on:** 699 and 703, merged.
- **Declared paths:** `contracts/Nx.Contracts.Omnichannel/`, `server/`, `socket/`, `ui/` and `wasm/` (deal, follow-up, same-phone and notification code), `tests/`, `docs/pdp-compliance.md`

## Findings

- `omni_deal.channel_account_id` is `NOT NULL` and `OpenDeal` takes a conversation. `omni_follow_up.conversation_id` is `NOT NULL`, and `SetFollowUp` takes a conversation.
- A due task notifies with its conversation; opening the notification opens that conversation.
- `ListPhoneDuplicates` joins a visible conversation, so a customer without one is never a hint.
- Version 0.1.0 of the app and the server is in use. Layouts of packets that exist do not change, and the previous release must still read the rows (migration rule 7): say in the PR what it does with an empty conversation.

## Decided

1. A deal and a task belong to the contact. The conversation and the channel account become optional in the database (next free migration number), and empty (`Guid.Empty`) on the wire where the field exists. `OpenDeal` and `SetFollowUp` get a way to name the contact alone; if their layout cannot say it, add packets, do not change the old ones.
2. Who may: `omnichannel.conversation.handle` and the member sees the contact (703's one rule). A task without a conversation can be for the member who added the customer or for one who holds the assign permission: whoever it is for must see the customer when it is due.
3. **When a conversation arrives by a merge,** the open deal and task stay, and take the conversation and account of the survivor. The rules of today for two open deals or tasks hold.
4. **A due task without a conversation** notifies as today, without text in a push (D17); opening it opens the customer's record in the CRM.
5. Figures by channel count such a deal under "no channel"; sums stay right.
6. The same-phone hint lists customers without a conversation too: empty conversation and account. The hint offers `Gộp`; the name opens the CRM record instead of a conversation.
7. Erasure and the export of one customer cover these rows.
8. **Lock order** stays that of 703: conversations in id order, then the contact, then deal and task rows. A writer without a conversation starts at the contact. `OmniContactLockOrderIntegrationTests` gets a case for it.

## Definition of done

- Integration tests for each rule, two organizations, each kind of member; client tests for the notification, the hint and the figures. Each fails when its rule is taken out.
- Migration test on a filled database; golden files; schema snapshot.

## Verification

Server tests (say which need Docker), `Nx.Contracts.Tests`, `Nx.Socket.Tests`, `Nx.UI.Tests` by folder, `Nx.Web.Tests`, `Nx.Architecture.Tests`.
