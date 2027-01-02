# 891 — The session hands out contacts, the profile and the rooms instead of repeating them

> **Type:** refactor
> **Scope:** `client`
> **Depends on:** 888 merged. 892 runs at the same time and edits only views of dialogs in `ui/Nx.UI.Components/Views`.
> **Declared paths:**
> - `ui/Nx.UI.Core/{Workspace,Contacts,Rooms,Profile,Account}/**` and wherever the three ports live
> - `app/Nx.Shell/Services/**`
> - `ui/Nx.UI.ViewModels/**`; `ui/Nx.UI.Components/**` only where code-behind uses one of the three ports
> - `tests/app/**`, `tests/architecture/Nx.Architecture.Tests/**`
> - `.agents/skills/{avalonia-client,chat-rules,testing}/**`

**Skills:** `avalonia-client`, `chat-rules`, `identity-and-privacy`, `testing`, `csharp-conventions`.

## Context

The owner asked on 2027-01-02 for a second round of refactoring: clear names, one place for one thing, a project that is easy to extend. Seven readers went through the repository at `27fb6de8a`, and a second reader checked every proposal in the code. Prompt 888 handed out five groups; contacts, the profile and the management of rooms are still written twice, in the service and in the session.

## Work

Lines and numbers are those of `27fb6de8a`; find a member by its name. Where "What is wrong" and "Do" differ, "Do" holds. One commit for each part.

### 1. SocketWorkspaceSession is a hand-written forwarding facade: hand out feature clients instead (CB01)

**What is wrong.** app/Nx.Shell/Services/Session/SocketWorkspaceSession*.cs is 19 partial files (main file 656 lines; the constructor, about lines 74-205, wires some 25 services and 30 subscriptions). Of 123 public members 78 are pure one-line forwards: _roomManagement 20, _contacts 8, _store 7, _polls 5, _tags 4, _labels 4, _channelPolls 4, _roomSync 4, _profile 3, and others. RoomManagementSessionService, ProfileSessionService, ContactSessionService and MessageActionSessionService already implement the very port the session implements again. Three ways to attach a feature stand side by side: (a) a port inherited by ui/Nx.UI.Core/Workspace/Abstractions/IWorkspaceSession.cs (14 of them) plus a forward; (b) a property that hands out a client (CustomerCareClient, CustomerBook, InboxClient, FriendRequestClient, Presence, ConversationHistoryClient); (c) an optional port found by cast (CB02). By way (a) a new method costs the port, the service, the forward and the fake (tests/app/Nx.UI.Tests/Fixtures/FakeWorkspace, 23 files, 4479 lines). Git: SocketWorkspaceSession files were changed in 26 commits; the fake changed in 14 of them. A concrete fault source: RoomManagementSessionService.cs about lines 131-147 declares RoomPreferencesChanged and RoomRemoved with empty add/remove because the port forces them, so a subscriber to that object hears nothing.

**Checked by a second reader.** The facade and the three ways are real (19 partials, IWorkspaceSession inherits 14 ports, empty events at RoomManagementSessionService.cs:131-144). But not every forward is pure. Contacts.cs adds its own _roomListStale to ContactsChanged, and GetMemberProfileAsync wraps the answer in WithProfileNameLearnt, so handing out the bare services loses behaviour. Tags, labels and polls services implement no port today. 'Step 2 follows CB09' is wrong: it is CB06.

**Do.** Prompt 888 did Labels, Tags, QuickReplies, Polls and ChannelPolls; follow its pattern exactly. This prompt does Contacts (`IContactWorkspaceSession`), Profile (`IProfileWorkspaceSession`) and Rooms (`IRoomManagementWorkspaceSession` with the board), one commit for each. `IWorkspaceSession` hands each out as a property that is never null and stops inheriting the port; the forwards in `SocketWorkspaceSession` and in the fake go. Two things are not forwards only. (1) `ContactsChanged` of the session joins the event of the service with `_roomListStale`: the service gets one method by which the session says that the room list is stale, and raises its own event, so that each listener is called as often as today and in the same order. (2) `GetMemberProfileAsync` passes the answer through `WithProfileNameLearnt`: the service gets it as a constructor function. Look for more of this kind in the three groups before moving. Every other port stays.

**Mind.** Wide but mechanical; the compiler finds every caller. IWorkspaceSession is named in 66 ui and 175 test files, though most only pass it on. Events move with their port, so each subscribe and unsubscribe pair must move together. File count is an estimate.

## Constraints

- Behaviour stays as it is, except where a part says that a fault is repaired. A repaired fault gets a test that fails without the repair.
- No packet, opcode, stored value, text a person reads, environment variable or applied migration changes unless a part says so.
- Wrong: a wrapper, alias or second name that keeps the old form alive beside the new one.
- Wrong: widening a part because more could be improved. Write further ideas in the pull request.
- A part whose evidence no longer holds is left out, and the pull request says why.
- No test is deleted or weakened unless a part says so. Instructions in `.agents/skills` that become wrong are corrected in the same pull request.
- An event moves with its port: each subscribe and its unsubscribe move together.
- A view model that needs only one of these ports takes that port and not the session. One that needs the session for more keeps the session.
- What a person sees, how often the server is asked and what is written to the local data stay.
- If a group turns out to be more than this, deliver the finished groups and name the rest with the reason.
- Line 23 of the `avalonia-client` skill says that `SocketWorkspaceSession` forwards nothing; the class still forwards other ports. Say "for these ports" and name the three new ones.
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue, not an ad-hoc change.

## Definition of done

- [ ] Each part is done as written, or the pull request names what was left out and why
- [ ] No method of the three groups is declared by `IWorkspaceSession`, `SocketWorkspaceSession` or the fake session any more
- [ ] A test holds that a stale room list reaches a listener of `ContactsChanged` once, and that a profile that was read teaches the session the name
- [ ] The pull request holds a table of the three groups: port, service, what was added on the way and where it is now, view models that take the port alone
- [ ] The test projects of every changed project and the architecture tests pass on the final code; the pull request names what only CI can run
- [ ] No new member, type or file is unused, and no old name is left: `git grep` for each name that went finds nothing outside `docs/execution/`

## Verification

Build each changed project and run its test project with `-c Release`, one command at a time, then `tests/architecture/Nx.Architecture.Tests`. Without Docker add `--filter "Category!=Integration"` and say so.

## Out of scope

- The other parts of this round; they have prompts of their own. Everything under `wasm/` and `tests/wasm/` unless a part names a file there.
