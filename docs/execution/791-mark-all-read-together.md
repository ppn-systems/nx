# 791 — "Mark all read" works on several rooms at once

> **Type:** perf
> **Scope:** ui, socket
> **Depends on:** none. 753, 775, 778 to 788 run beside this one and are not on master yet; 762 changes the socket channel, 785 to 788 shorten tests, so keep your test changes to additions in few places. 751 and 765 are merged
> **Declared paths:**
> - `ui/Nx.UI.ViewModels/Workspace/Conversations/ConversationListViewModel.cs`
> - `socket/Nx.Socket/Chat/ChatMessageSocketClient.cs`
> - `socket/Nx.Socket/Omnichannel/ConversationSocketClient.cs`
> - `tests/app/Nx.UI.Tests/Workspace/**`
> - `tests/socket/Nx.Socket.Tests/**`
> - a new test class beside the named ones, if a new test fits none of them

Read the `avalonia-client`, `wire-and-handlers`, `chat-rules`, `csharp-conventions` and `testing` skills first.

Part of the refactoring and performance work the owner asked for on 2026-12-31. The numbers were measured on a throwaway PostgreSQL 16 with 100,000 conversations and 930,000 chat messages, or counted in the code; check them before you build on them.

## Findings (read at `d49a80e6`)

- **Where:** ui/Nx.UI.ViewModels/Workspace/Conversations/ConversationListViewModel.cs:181-235; list refresh at 392
- **What:** MarkAllConversationsReadAsync awaits MarkRoomReadAsync for each unread room. Each success calls RefreshConversationList, and one more call follows at the end. The refresh filters all cached rooms again, and UpdateRoomReadState finds the room with a linear search. Server limits: MarkRoomRead is [PacketRateLimit(30, 15)] (server/Nx.Handlers/Chat/ChatHandlers.cs:83), MarkConversationRead is [PacketRateLimit(60, 10)] (OmnichannelHandlers.cs:373). A RateLimited answer sets MarkAllFailed and leaves the room unread; nothing tries it again.
- **Checked by a second reader:** Value medium. One tap with N unread rooms takes N round trips in a row (50 rooms at 80 ms: about 4 s) and N+1 list refreshes. Change: (1) move the refresh out of MarkRoomReadAsync and do it once at the end, or once per group; (2) run about 4 rooms at a time and keep the existing behaviour after a missing answer; (3) send the two mark-read calls with the existing idempotent retry instead of writing pacing in the view model. SendMutationAsync does not offer that mode today, so it needs a small optional parameter in ISocketRequestChannel and SocketSession; with it, a silent server is also tried again, so check the total waiting time. About 10 lines removed, 30-40 added, in ui and socket. The existing MarkAllRead tests stay, one new test for a single refresh and one for a refused room. The section Change below decides where the two differ.

## Goal

"mark all read" takes about a quarter of the time, and one busy answer from the server no longer leaves a room unread.

## Change

- Run about 4 rooms at a time and refresh the list once at the end.
- Send both mark-read calls with the existing `RequestPooledAsync<..., MutationResult, OpStatus>(..., RequestRetryMode.Idempotent)`. This leaves `ISocketRequestChannel` and `SocketSession` alone, which 762 edits.

**Trap.** the idempotent mode also retries timeouts, up to 20 s in total, and it applies to every ordinary read mark too. State the longest wait with a silent server in the PR. Keep the rule that such a server costs one wait, not one per room.

## Definition of done

- [ ] Measured before and after, in the PR: a view-model test with a fake session counts calls in flight and list refreshes for 50 rooms. Refreshes: 51 to 1 (counted). Time at 80 ms per call: about 4 s to about 1 s (estimated).
- [ ] These tests pass unchanged: the four MarkAllRead tests in RefusedActionTests, SaveFailureTests and WorkspaceCrossAreaBehaviourTests.
- [ ] New tests, each of which fails without the change: one refresh for N rooms; a room refused once is read in the end.
- [ ] No test asserts milliseconds. Few and short tests: no case that another test already proves, no test of a constant or of its own set-up
- [ ] No migration, no change of a packet, a permission, a retention period or an owner decision. If one is needed, open a `blocked` issue
- [ ] Every command below exits `0`

## Verification

Build `app/Nx.Desktop`; build and test `tests/app/Nx.UI.Tests` (Workspace and Session first, then all in parts, one after another) and `tests/socket/Nx.Socket.Tests`, and `tests/architecture/Nx.Architecture.Tests`. A script that fills a database for the measurement stays outside the repository; its SQL goes into the PR. PostgreSQL 18 is what the servers run; say which version you measured on.

## Out of scope

- Other findings you meet on the way: name them in the PR in one line each.
