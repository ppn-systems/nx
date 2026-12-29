# 699 — The same phone number on two customers (server, wire, app)

- **Type:** feature, part of "the CRM has to hold up against Pancake" (owner, 2026-12-29)
- **Scope:** the customer card says that another customer has the same phone number, and offers the merge that already exists. Nothing merges by itself.
- **Depends on:** 697, merged (golden files)
- **Declared paths:** `contracts/Nx.Contracts.Omnichannel/`, `server/Nx.{Abstractions,Application,Domain,Handlers,Infrastructure}/` (omnichannel contacts only), `socket/Nx.Socket/Omnichannel/`, `socket/Nx.Socket/Abstractions/`, `app/Nx.Shell/Services/{Omnichannel,Session}/`, `ui/Nx.UI.{Core,ViewModels,Components,Showcase}/` (customer card and merge panel only), `tests/`, `docs/pdp-compliance.md`

## Findings

- One person who writes on Zalo and on the Page is two contacts. The phone number, detected in a message (`VietnamesePhoneDetector`) or typed by an agent, is what shows it. Nothing in Nx compares them.
- `omni_contact.phone_digits` is a generated column with the index `ix_omni_contact_phone_digits (organization_id, phone_digits)`.
- `InboxService.MergeContactsAsync` holds every rule of a merge: the survivor is the open customer, the caller sees the survivor and every source, no contact with a group conversation, at most ten. `OmnichannelMergeViewModel` builds its candidates from the loaded conversations only, so a duplicate that wrote long ago cannot be picked.

## Decided

1. **One request**, opcodes 0x40F0 and 0x40F1: for one contact, the other contacts of the organization with the same phone number. The answer has, for each of at most ten, the contact id, its shown name, the newest conversation of it that the caller may see, and that conversation's channel account and channel. No phone number travels in it: the caller names a contact, never a number, so the request cannot be used to look a number up.
2. **Who gets what:** the read permission and the visibility of the open contact, as `GetContact`; of the others only those the caller may see, decided inside the statement with the conversation rule of `ConversationVisibilitySqlColumns`. A duplicate the caller may not see is not mentioned, not even as a count.
3. **Left out:** contacts merged away, erased contacts, contacts with a group conversation, an empty number, and numbers with fewer digits than a phone number has. `84…` and `0…` are the same number; the stored form is already normalized, so check that and add no second normalization.
4. The statement uses the existing index. Put its plan on 100,000 contacts in the PR. No migration unless the plan needs one.
5. **The app** asks when the customer card opens for a customer with a phone number, and again after the number changed or after a merge. One line on the card under the number: `Trùng số với {tên}`, or `Trùng số với {n} khách` for more, with the button `Gộp`. Without the handle permission the line shows and the button does not. No answer: no line, no error.
6. `Gộp` opens the existing merge panel with these customers in the list first and already picked, also when their conversations are not loaded; the panel's confirm step stays. The agent may take one out. A tap on the name opens that customer's conversation the way a conversation outside the list is opened today.
7. An answer for a customer who is no longer open never lands. The line is short, without parentheses, in both resx files; the phone number is not in the line's text, tooltip or accessible name.
8. No name and no number in a log. Nothing is audited for the read; the merge is recorded as today.
9. C2S bounds and a rate limit as on `GetContact`. The offline Showcase has one pair of such customers.

## Definition of done

- Integration tests: same number typed and detected, two organizations with the same number, the caller in each visibility mode, merged, erased, group, no number, more than ten.
- Handler, mapping and golden tests; view-model tests for every sentence of 5 to 7; the merge sends exactly the picked contacts.
- Headless test of the card with the line at the pane's narrowest width, both languages, touch height on the phone.
- Pictures in one PR comment: the card with one duplicate and with three, the merge panel with the picks, light and dark, desktop and phone 390.
- Each condition of the statement and each production line of the app fails a test when taken out.

## Verification

Server tests of the contact and inbox classes (say which need Docker), `Nx.Contracts.Tests`, `Nx.Socket.Tests`, `Nx.UI.Tests` by folder, `Nx.Architecture.Tests`.
