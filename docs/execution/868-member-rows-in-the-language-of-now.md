# 868 — The second line of a member follows the language, and stored rows cannot be renamed unnoticed

> **Type:** fix
> **Scope:** `client`
> **Depends on:** nothing. 861 and 862 work in other view models of the workspace and may merge first; 867 works in the socket clients.
> **Declared paths:**
> - `ui/Nx.UI.Core/**`: `ConversationMemberItem` and what fills it
> - `ui/Nx.UI.Storage/**`: only if the type needs it
> - `ui/Nx.UI.ViewModels/**`, `ui/Nx.UI.Components/Views/**`, `app/Nx.Shell/**`: only where the second line of a member is made or shown
> - `tests/app/Nx.UI.Tests/**`, `tests/architecture/Nx.Architecture.Tests/**`
> - `.agents/skills/avalonia-client/**`

**Skills:** `avalonia-client`, `identity-and-privacy`, `testing`, `csharp-conventions`.

## Context

The owner asked on 2027-01-02 for a second round of refactoring: clear names, one place for one thing, a project that is easy to extend. Seven readers went through the repository at `27fb6de8a`, and a second reader checked every proposal in the code. The word for the role of a member is stored on the device in the language of that day and stays so after the language is changed, and for some rows the field named role holds an e-mail address.

## Work

Lines and numbers are those of `27fb6de8a`; find a member by its name. Where "What is wrong" and "Do" differ, "Do" holds. One commit for each part.

### 1. UI rows are the on-disk format, and translated text is stored in them (CB11)

**What is wrong.** ui/Nx.UI.Storage/LocalStore/LocalStoreJsonContext.cs serializes ConversationRoomItem, ChatMessageItem, ConversationMemberItem, ConversationLabelItem and RoomDraftState of Nx.UI.Core. Renaming a property loses stored data without an error, so prompt 824 had to add [JsonPropertyName("OmniContactId")] and ("OmniChannelAccountId") at ConversationRoomItem.cs:130 and 135. WorkspaceModelMapper.MapRoomMember (about 240-260) stores RoleLabel = loc.Get("RoleOwnerLabel") next to the stored Role, and MapDirectoryMember (268) puts the member's e-mail into the same RoleLabel; MemberCandidates.cs carries a comment to explain it. RoleLabel is then shown as the second line in ComposerAutocompleteEngine.cs:116, CreateGroupDialogView.axaml:192, AddRoomMembersDialogView.axaml:72 and AssigneeSectionView.axaml:157, while RoomMembersViewModel.cs:126 works the role text out again. Stored rows keep the old language after a switch of language.

**Checked by a second reader.** RoleLabel holding an e-mail (WorkspaceModelMapper.cs:268) and a translated text stored on disk are true. Raising the store format is not needed for that and throws away unsent drafts; the two JsonPropertyName lines cost nothing.

**Do.** Do 1 and 3 only. ConversationMemberItem gets Email instead of RoleLabel; the second line is chosen in one helper in Nx.UI.ViewModels from Role or Email in the current language, used by the candidates, the mention list, the assignee list and RoomMembersViewModel. Rows already stored show an empty second line until the members are read again. Add a test that lists the JSON names of the types in LocalStoreJsonContext. The two old JSON names go the next time the format changes for another reason.

**Mind.** After the format change devices load their local copy again; drafts that were not sent are lost unless they are carried over, so the owner should confirm step 2. StoreFixtureTests needs a new fixture.

## Constraints

- Behaviour stays as it is, except where a part says that a fault is repaired. A repaired fault gets a test that fails without the repair.
- No packet, opcode, stored value, text a person reads, environment variable or applied migration changes unless a part says so.
- Wrong: a wrapper, alias or second name that keeps the old form alive beside the new one.
- Wrong: widening a part because more could be improved. Write further ideas in the pull request.
- A part whose evidence no longer holds is left out, and the pull request says why.
- No test is deleted or weakened unless a part says so. Instructions in `.agents/skills` that become wrong are corrected in the same pull request.
- The format of the local store is not raised, and no unsent draft is lost.
- Search with and without Vietnamese accents finds the same people by the same words as before, e-mail included.
- Nothing new is stored about a person: the e-mail stands in the row today, under another name.
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue, not an ad-hoc change.

## Definition of done

- [ ] Each part is done as written, or the pull request names what was left out and why
- [ ] A test changes the language while a list of members is open and sees the new word
- [ ] A test opens a store written by the version before and shows every member with a name
- [ ] The test that lists the stored JSON names fails when one is renamed
- [ ] The test projects of every changed project and the architecture tests pass on the final code; the pull request names what only CI can run
- [ ] No new member, type or file is unused, and no old name is left: `git grep` for each name that went finds nothing outside `docs/execution/`

## Verification

Build each changed project and run its test project with `-c Release`, one command at a time, then `tests/architecture/Nx.Architecture.Tests`. Without Docker add `--filter "Category!=Integration"` and say so.

## Out of scope

- The other parts of this round; they have prompts of their own. Everything under `wasm/` and `tests/wasm/` unless a part names a file there.
