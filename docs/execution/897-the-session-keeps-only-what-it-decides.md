# 897 — The session keeps only what it decides itself

> **Type:** refactor
> **Scope:** `client`
> **Depends on:** 891 and 895 merged. 896 runs at the same time and edits only the rows of messages in `ui/Nx.UI.Components/Views/Timeline/Rows`.
> **Declared paths:**
> - `ui/Nx.UI.Core/**`: the ports of the session and their models
> - `app/Nx.Shell/Services/**`
> - `ui/Nx.UI.ViewModels/**`; `ui/Nx.UI.Components/**` and the heads `app/Nx.{Desktop,Android,iOS}/**` only where they use one of the ports moved
> - `tests/app/**`, `tests/architecture/Nx.Architecture.Tests/**`
> - `.agents/skills/{avalonia-client,chat-rules,testing}/**`

**Skills:** `avalonia-client`, `chat-rules`, `identity-and-privacy`, `testing`, `csharp-conventions`.

## Context

The owner asked on 2027-01-02 for a second round of refactoring: clear names, one place for one thing, a project that is easy to extend. Seven readers went through the repository at `27fb6de8a`, and a second reader checked every proposal in the code. Prompts 888 and 891 handed out nine groups. This is the last step of that line.

## Work

Lines and numbers are those of `27fb6de8a`; find a member by its name. Where "What is wrong" and "Do" differ, "Do" holds. One commit for each part.

### 1. SocketWorkspaceSession is a hand-written forwarding facade: hand out feature clients instead (CB01)

**What is wrong.** app/Nx.Shell/Services/Session/SocketWorkspaceSession*.cs is 19 partial files (main file 656 lines; the constructor, about lines 74-205, wires some 25 services and 30 subscriptions). Of 123 public members 78 are pure one-line forwards: _roomManagement 20, _contacts 8, _store 7, _polls 5, _tags 4, _labels 4, _channelPolls 4, _roomSync 4, _profile 3, and others. RoomManagementSessionService, ProfileSessionService, ContactSessionService and MessageActionSessionService already implement the very port the session implements again. Three ways to attach a feature stand side by side: (a) a port inherited by ui/Nx.UI.Core/Workspace/Abstractions/IWorkspaceSession.cs (14 of them) plus a forward; (b) a property that hands out a client (CustomerCareClient, CustomerBook, InboxClient, FriendRequestClient, Presence, ConversationHistoryClient); (c) an optional port found by cast (CB02). By way (a) a new method costs the port, the service, the forward and the fake (tests/app/Nx.UI.Tests/Fixtures/FakeWorkspace, 23 files, 4479 lines). Git: SocketWorkspaceSession files were changed in 26 commits; the fake changed in 14 of them. A concrete fault source: RoomManagementSessionService.cs about lines 131-147 declares RoomPreferencesChanged and RoomRemoved with empty add/remove because the port forces them, so a subscriber to that object hears nothing.

**Checked by a second reader.** The facade and the three ways are real (19 partials, IWorkspaceSession inherits 14 ports, empty events at RoomManagementSessionService.cs:131-144). But not every forward is pure. Contacts.cs adds its own _roomListStale to ContactsChanged, and GetMemberProfileAsync wraps the answer in WithProfileNameLearnt, so handing out the bare services loses behaviour. Tags, labels and polls services implement no port today. 'Step 2 follows CB09' is wrong: it is CB06.

**Do.** Labels, Tags, QuickReplies, Polls, ChannelPolls, Contacts, Profile, RoomManagement and RoomBoard are handed out on `master`; follow that pattern exactly. Go through every port that `IWorkspaceSession` still inherits and through its own members, and sort them in a table: (a) every member only passes a call to one service, perhaps with one small thing added on the way: hand it out; (b) the session itself decides, for example whether a room is internal, of a customer or read by an overseer, or joins two sources (`LoadMessagesAsync`, `LastMessageLoadFailed`, `SyncedChanges`, `MarkReadAsync`, `SendMessageAsync`, `HistoryRemoved`, the connection, the sign-in and the local data): it stays, with one sentence why. Likely (a): announcements, the profile of the organization, attachments, search of messages, preferences of rooms, answers to friend invitations of a channel, and the three members of the oversee mode, which get a port of their own (`Oversee`). One commit for each group. Two ports of one or two members that one service implements and the same view models use may become one port; say so in the table.

**Mind.** Wide but mechanical; the compiler finds every caller. IWorkspaceSession is named in 66 ui and 175 test files, though most only pass it on. Events move with their port, so each subscribe and unsubscribe pair must move together. File count is an estimate.

## Constraints

- Behaviour stays as it is, except where a part says that a fault is repaired. A repaired fault gets a test that fails without the repair.
- No packet, opcode, stored value, text a person reads, environment variable or applied migration changes unless a part says so.
- Wrong: a wrapper, alias or second name that keeps the old form alive beside the new one.
- Wrong: widening a part because more could be improved. Write further ideas in the pull request.
- A part whose evidence no longer holds is left out, and the pull request says why.
- No test is deleted or weakened unless a part says so. Instructions in `.agents/skills` that become wrong are corrected in the same pull request.
- An event moves with its port: each subscribe and its unsubscribe move together.
- A view model that needs only one of these ports takes that port and not the session.
- What a person sees, how often the server is asked and what is written to the local data stay. The oversee mode stays read only and audited by the server as today; no member of it is reachable where it was not.
- A group that turns out to hold a decision of the session goes to (b). Do not move a decision into a service to make the table longer.
- Also repair the guard of prompt 895, `LocalizationKeyGuardTests`: a key put together in a `$"…"` needs its walk test named in the guard, and a literal given to `StartsWithInAnyLanguage` or to an unqualified `Get` or `Format` is found too.
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue, not an ad-hoc change.

## Definition of done

- [ ] Each part is done as written, or the pull request names what was left out and why
- [ ] The pull request holds the table of all ports with (a) or (b) and the reason
- [ ] For each group handed out: what was added on the way and where it is now
- [ ] Each thing added on the way has a test that fails when it is lost
- [ ] The test projects of every changed project and the architecture tests pass on the final code; the pull request names what only CI can run
- [ ] No new member, type or file is unused, and no old name is left: `git grep` for each name that went finds nothing outside `docs/execution/`

## Verification

Build each changed project and run its test project with `-c Release`, one command at a time, then `tests/architecture/Nx.Architecture.Tests`. Without Docker add `--filter "Category!=Integration"` and say so.

## Out of scope

- The other parts of this round; they have prompts of their own. Everything under `wasm/` and `tests/wasm/` unless a part names a file there.
