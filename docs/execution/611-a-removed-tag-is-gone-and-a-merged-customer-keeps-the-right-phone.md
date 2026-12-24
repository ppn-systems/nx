# 611 — a removed tag is gone everywhere, and a merged customer keeps the right phone

- **Type:** fix
- **Scope:** client (omnichannel)
- **Depends on:** none
- **Declared paths:**
  - `app/Nx.Shell/Services/Omnichannel/OmnichannelPushMapper.cs`
  - `app/Nx.Shell/Services/Omnichannel/OmnichannelRoomSessionService.cs`
  - `app/Nx.Shell/Services/Omnichannel/ChannelContactSessionService.cs`
  - `ui/Nx.UI.ViewModels/Workspace/Omnichannel/CustomerInfoViewModel.cs`
  - `ui/Nx.UI.ViewModels/Workspace/Omnichannel/OmnichannelAssignmentViewModel.cs`
  - `ui/Nx.UI.ViewModels/Workspace/SessionEvents/OmnichannelSessionEvents.cs`
  - `ui/Nx.UI.Components/Views/Details/AssigneeSectionView.axaml`
  - `tests/app/Nx.UI.Tests/**`

## Findings (read on `origin/master` 81dfa9df; nothing was reproduced)

1. **A tag that is removed comes back.** `OmnichannelPushMapper.MapConversation` keeps the old tags when the pushed list is empty (`ChannelTagIds = push.TagIds.Count > 0 ? mapped.ChannelTagIds : existing.ChannelTagIds`). Every conversation event carries the full list: `OmnichannelDataReaderMapper` is the only place that builds a `ConversationSummary` and it always reads the tags, and `PublishConversationTagsChangedAsync` sets the list it was given. So when agent A removes the last tag, agent B and A's other devices still show it, store it, and send it back with the next tag B toggles (`RoomQuickLabelsViewModel` sends the whole set). The test `ConversationPush_WithTagIds_ReachesLabels_AndEmptyPushKeepsPreviousTags` asserts this fault.
2. **After a merge the phone of the merged customer can be written over the phone of the one that stays.** A merge moves conversations to another contact. The client then keeps the phone it had (`CustomerHandle = existing.CustomerHandle` in `OmnichannelPushMapper`, `before.CustomerHandle` in `OmnichannelRoomSessionService`), although it belonged to the other contact. The contact event cannot repair it: `ContactRealtimeNotifier` sends it before the conversation event, and `ChannelContactSessionService.OnPush` updates only rooms that already name that contact. A device that was offline during the merge gets no contact event at all. `CustomerInfoViewModel` still counts the details as loaded (`_detailsLoaded` is keyed by conversation), so changing only the name and saving sends the old phone, or an empty one, for the contact that stays.
3. **An X that does nothing.** `AssigneeSectionView.axaml` shows the remove button on every assignee, also to an agent who may not assign. `ApplyAssigneesAsync` then returns without a word because `CanAssignActiveRoom` is false. The assign button beside it is hidden for that agent.

## Decided

- The pushed tag list is the truth, empty or not.
- A phone belongs to a contact, not to a conversation. When a conversation names another contact than before, by a push or by a list sync, the phone held for it is unknown: it is not shown, not sent and not stored, and the details count as not loaded until the server answered for the new contact. If that conversation is open, its details are read again at once. An answer for the old contact that arrives late changes nothing, in the session service and in the view model.
- While the details are not loaded the editor behaves as it does today: saving is blocked, "load failed" offers to try again. What the member typed stays; an input they did not touch follows the new contact.
- The server is not changed, nor the order of its events.
- The remove button shows only when the member may change the assignees of the open conversation, and follows a change of that right while the panel is open. Whether agents may release themselves is an open product question; do not add it.

## Definition of done

- [ ] With two sessions on one conversation, an empty tag push removes the tag from the row, the labels, the open panel and the local store, and the next toggle does not send it.
- [ ] The test that asserted the fault asserts the opposite.
- [ ] Merge seen by a push: open conversation, panel loaded with phone S, then the contact event and the conversation event in the server's order; the phone shown and the phone a name-only save sends are those of the contact that stays. The same when that contact has no phone.
- [ ] The same through a list sync after a reconnect, with the panel open and with it closed.
- [ ] A late answer for the old contact is dropped (both layers), and a failed read leaves saving blocked with the retry offered.
- [ ] A push that keeps the contact does not read the details again and does not clear the phone.
- [ ] A headless test shows the remove button for a member who may assign and not for one who may not, including a change of the right while the panel is open.
- [ ] Each test fails when its production line is reverted; the tests go through the session services and not only the view model.

## Constraints

- No phone number, customer name or tag name in logs. Test data uses made-up values.
- No new packet, no wire change, no new localized text unless an existing one does not fit.

## Verification

`Nx.UI.Tests` and `Nx.Architecture.Tests`, plus a build of `app/Nx.Desktop`.

## Out of scope

Undoing a merge, two agents editing one customer at once, self-release, event order on the server.
