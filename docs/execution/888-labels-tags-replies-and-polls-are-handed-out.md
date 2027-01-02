# 888 — The session hands out labels, tags, quick replies and polls instead of repeating them

> **Type:** refactor
> **Scope:** `client`
> **Depends on:** 887 merged. No other prompt edits the app while this one runs; the last portal prompts edit only `wasm/` and its tests.
> **Declared paths:**
> - `ui/Nx.UI.Core/{Workspace,Messages,Rooms,Omnichannel}/**`
> - `app/Nx.Shell/Services/**`
> - `ui/Nx.UI.ViewModels/**`, `ui/Nx.UI.Components/**`: what uses one of these five groups
> - `tests/app/**`, `tests/architecture/Nx.Architecture.Tests/**`
> - `.agents/skills/{avalonia-client,chat-rules,omnichannel,testing}/**`

**Skills:** `avalonia-client`, `chat-rules`, `omnichannel`, `testing`, `csharp-conventions`.

## Context

The owner asked on 2027-01-02 for a second round of refactoring: clear names, one place for one thing, a project that is easy to extend. Seven readers went through the repository at `27fb6de8a`, and a second reader checked every proposal in the code. One new method of a feature costs the port, the service, a forward in the session and a forward in the test double, and three ways to attach a feature stand side by side.

## Work

Lines and numbers are those of `27fb6de8a`; find a member by its name. Where "What is wrong" and "Do" differ, "Do" holds. One commit for each part.

### 1. SocketWorkspaceSession is a hand-written forwarding facade: hand out feature clients instead (CB01)

**What is wrong.** app/Nx.Shell/Services/Session/SocketWorkspaceSession*.cs is 19 partial files (main file 656 lines; the constructor, about lines 74-205, wires some 25 services and 30 subscriptions). Of 123 public members 78 are pure one-line forwards: _roomManagement 20, _contacts 8, _store 7, _polls 5, _tags 4, _labels 4, _channelPolls 4, _roomSync 4, _profile 3, and others. RoomManagementSessionService, ProfileSessionService, ContactSessionService and MessageActionSessionService already implement the very port the session implements again. Three ways to attach a feature stand side by side: (a) a port inherited by ui/Nx.UI.Core/Workspace/Abstractions/IWorkspaceSession.cs (14 of them) plus a forward; (b) a property that hands out a client (CustomerCareClient, CustomerBook, InboxClient, FriendRequestClient, Presence, ConversationHistoryClient); (c) an optional port found by cast (CB02). By way (a) a new method costs the port, the service, the forward and the fake (tests/app/Nx.UI.Tests/Fixtures/FakeWorkspace, 23 files, 4479 lines). Git: SocketWorkspaceSession files were changed in 26 commits; the fake changed in 14 of them. A concrete fault source: RoomManagementSessionService.cs about lines 131-147 declares RoomPreferencesChanged and RoomRemoved with empty add/remove because the port forces them, so a subscriber to that object hears nothing.

**Checked by a second reader.** The facade and the three ways are real (19 partials, IWorkspaceSession inherits 14 ports, empty events at RoomManagementSessionService.cs:131-144). But not every forward is pure. Contacts.cs adds its own _roomListStale to ContactsChanged, and GetMemberProfileAsync wraps the answer in WithProfileNameLearnt, so handing out the bare services loses behaviour. Tags, labels and polls services implement no port today. 'Step 2 follows CB09' is wrong: it is CB06.

**Do.** CB02 and CB06 are on master (prompts 885 and 887). This prompt does only the five groups Labels, Tags, QuickReplies, Polls and ChannelPolls, one commit for each. The service implements its port; `IWorkspaceSession` hands it out as a property that is never null and stops inheriting the port; the forwards in `SocketWorkspaceSession` and in the fake go. Tags and quick replies have no port of their own today, they are members of `IOmnichannelWorkspaceSession`: give quick replies one, and let tags implement `IConversationLabelWorkspaceSession`, then `OmnichannelTagSessionAdapter` goes. Contacts, Profile and every other port stay as they are.

**Mind.** Wide but mechanical; the compiler finds every caller. IWorkspaceSession is named in 66 ui and 175 test files, though most only pass it on. Events move with their port, so each subscribe and unsubscribe pair must move together. File count is an estimate.

## Constraints

- Behaviour stays as it is, except where a part says that a fault is repaired. A repaired fault gets a test that fails without the repair.
- No packet, opcode, stored value, text a person reads, environment variable or applied migration changes unless a part says so.
- Wrong: a wrapper, alias or second name that keeps the old form alive beside the new one.
- Wrong: widening a part because more could be improved. Write further ideas in the pull request.
- A part whose evidence no longer holds is left out, and the pull request says why.
- No test is deleted or weakened unless a part says so. Instructions in `.agents/skills` that become wrong are corrected in the same pull request.
- Before a group is moved, look whether the session or the service adds something to a call or an event (the push subscriptions, `RaiseLabelsChanged` after a bulk change, `ChannelPollSessionService.OnReconnected`, the clearing at sign-out). It stays, happens once, and the pull request lists it for each group.
- An event moves with its port: each subscribe and its unsubscribe move together, and a view model that lives longer than a session does not keep listening to the old one.
- A view model that needs only one of these ports takes that port and not the session. One that needs the session for more keeps the session.
- What a person sees, and how often the server is asked, stays.
- If the diff of a group is not small, or a group turns out not to be a forward only, deliver the finished groups and name the rest with the reason.
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue, not an ad-hoc change.

## Definition of done

- [ ] Each part is done as written, or the pull request names what was left out and why
- [ ] No method of the five groups is declared by `IWorkspaceSession`, `SocketWorkspaceSession` or the fake session any more
- [ ] The pull request holds a table of the five groups: port, service, what was added on the way and where it is now, view models that take the port alone
- [ ] `OmnichannelTagSessionAdapter` is gone, or the pull request says what it still does that the service cannot
- [ ] The skill that tells how to attach a client feature names this one way
- [ ] The test projects of every changed project and the architecture tests pass on the final code; the pull request names what only CI can run
- [ ] No new member, type or file is unused, and no old name is left: `git grep` for each name that went finds nothing outside `docs/execution/`

## Verification

Build each changed project and run its test project with `-c Release`, one command at a time, then `tests/architecture/Nx.Architecture.Tests`. Without Docker add `--filter "Category!=Integration"` and say so.

## Out of scope

- The other parts of this round; they have prompts of their own. Everything under `wasm/` and `tests/wasm/` unless a part names a file there.
