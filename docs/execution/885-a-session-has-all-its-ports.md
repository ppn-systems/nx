# 885 — A session of the app has every port, and nobody asks for it by a cast

> **Type:** refactor
> **Scope:** `client`
> **Depends on:** 869, 872, 873, 878, 881 and 882 merged. 883 runs at the same time and edits the message menu, the photo viewer and the media list; 884 edits only `server/Nx.Host` and its tests.
> **Declared paths:**
> - `ui/Nx.UI.Core/**`, `ui/Nx.UI.ViewModels/**`, `ui/Nx.UI.Components/**`: the ports of the session, the casts and their else branches
> - `app/Nx.Shell/**`, `socket/Nx.Socket/**`: `IRateLimitSignal`, `RateLimitRelay` and the interfaces the session names
> - `tests/app/**`, `tests/socket/**`, and under `tests/server/` only a test that no longer compiles
> - `tests/architecture/Nx.Architecture.Tests/**`
> - `.agents/skills/{avalonia-client,chat-rules,omnichannel,testing}/**`

**Skills:** `avalonia-client`, `testing`, `csharp-conventions`.

## Context

The owner asked on 2027-01-02 for a second round of refactoring: clear names, one place for one thing, a project that is easy to extend. Seven readers went through the repository at `27fb6de8a`, and a second reader checked every proposal in the code. The tests run branches that no released app ever runs, and a port that is forgotten in the session is a feature that silently is not there.

## Work

Lines and numbers are those of `27fb6de8a`; find a member by its name. Where "What is wrong" and "Do" differ, "Do" holds. One commit for each part.

### 1. Optional session ports found by cast, though the only real session has them all (CB02)

**What is wrong.** 44 'session is I...WorkspaceSession/Source' expressions by one narrow pattern (about 60 with other spellings) in ui, for ISessionConnectionWorkspaceSession, ILocalDataWorkspaceSession, IConnectionCheckWorkspaceSession, IPushRegistrationWorkspaceSession, IRateLimitWorkspaceSession, IRoomHistoryWorkspaceSession, IRoomMembersWorkspaceSession, IMemberNameWorkspaceSession, ICustomerAccessWorkspaceSession, IChannelFriendInviteWorkspaceSession, ICustomerExportSource. Example: ui/Nx.UI.ViewModels/Workspace/SessionEvents/RoomSessionEvents.cs casts four times in its constructor and four times again in Dispose. SocketWorkspaceSession is the only production session and implements all of them; the alternative was the Showcase session, removed in prompt 811. FakeWorkspaceSession lacks most, so tests by default run branches production never takes; no test file names IRoomMembersWorkspaceSession at all. The same pattern: CustomerCareClient?, CustomerBook?, InboxClient? are documented as 'null means unsupported' and are always set; app/Nx.Shell/Services/Session/RateLimitRelay.cs casts the socket to IRateLimitSignal though SocketSession is the only real one.

**Checked by a second reader.** True: 49 cast lines in ui and app, one production session with all ports, and no test names IRoomMembersWorkspaceSession. The change breaks tests in a way the finding does not say: 76 tests use a plain Substitute.For<IWorkspaceSession>. Once ILocalDataWorkspaceSession is inherited, IsLocalDataOpen answers false there, so AppShellViewModel.cs:405 takes the closed-data path. FakeWorkspaceSession returns a null CustomerCareClient unless one is set.

**Do.** IWorkspaceSession inherits the optional ports; the three client properties become non-null; IRateLimitSignal is inherited by ISocketSession and RateLimitRelay is deleted. First add one fixture method (TestSessions.Substitute()) that sets IsLocalDataOpen = true and the other defaults, and replace the plain and combined Substitute.For<IWorkspaceSession...> by it. Give the fake a CustomerCareClient that answers empty. Delete each 'unsupported' test branch only with its cast. Plan for about 100 files, tests included.

**Mind.** Some headless tests may rely on the absent port; about 43 test files name ISessionConnectionWorkspaceSession. Keep the capability questions that are real (permissions, platform), which are not casts. File count is an estimate.

## Constraints

- Behaviour stays as it is, except where a part says that a fault is repaired. A repaired fault gets a test that fails without the repair.
- No packet, opcode, stored value, text a person reads, environment variable or applied migration changes unless a part says so.
- Wrong: a wrapper, alias or second name that keeps the old form alive beside the new one.
- Wrong: widening a part because more could be improved. Write further ideas in the pull request.
- A part whose evidence no longer holds is left out, and the pull request says why.
- No test is deleted or weakened unless a part says so. Instructions in `.agents/skills` that become wrong are corrected in the same pull request.
- First the fixture, in a commit of its own and with the tests green on it; then one port or a few that belong together for each commit, so that a fault is found by going through the commits.
- A question that is real stays a question: a right, a platform, the local data closed, no connection. Only "does this session know how" goes.
- A test that checked an absent port is deleted only when the branch it ran is deleted in the same commit, and the pull request names each one. A test that passes by chance because the old double lacked a port is repaired so that it runs the branch the app runs; name these too, and any fault of the app that comes to light by it.
- Each subscription that is made by a port is given back where it was given back before.
- When the number of files goes far beyond 150, deliver the ports that are finished and name the rest.
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue, not an ad-hoc change.

## Definition of done

- [ ] Each part is done as written, or the pull request names what was left out and why
- [ ] A test fails when an interface of the session is asked for by a cast in `ui/` or `app/`, with the exceptions named and explained
- [ ] The pull request holds the table of the ports: who implements them, which casts went, which branches and tests went with them
- [ ] The test projects of every changed project and the architecture tests pass on the final code; the pull request names what only CI can run
- [ ] No new member, type or file is unused, and no old name is left: `git grep` for each name that went finds nothing outside `docs/execution/`

## Verification

Build each changed project and run its test project with `-c Release`, one command at a time, then `tests/architecture/Nx.Architecture.Tests`. Without Docker add `--filter "Category!=Integration"` and say so.

## Out of scope

- The other parts of this round; they have prompts of their own. Everything under `wasm/` and `tests/wasm/` unless a part names a file there.
