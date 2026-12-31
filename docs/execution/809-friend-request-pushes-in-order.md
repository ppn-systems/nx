# 809 — The state of a friend request reaches the screen in the order it came

> **Type:** fix
> **Scope:** `ui`
> **Depends on:** nothing open. In parallel: 807 (other tests), 767 (message rows); keep out of their files.
> **Declared paths:** `app/Nx.Shell/Services/Omnichannel/ChannelFriendInviteSessionService.cs`, `tests/app/Nx.UI.Tests/Session/ChannelFriendInviteSessionServiceTests.cs`, `tests/app/Nx.UI.Tests/Timeline/FriendInviteCardTests.cs`

## Context

`ChannelFriendInviteSessionServiceTests.APushedState_IsStoredWithoutMovingTheCursor_AndAClosedOneStays(sqlite: True)` failed on Windows in the full run 52979572187 on master: three pushes in a row were raised as waiting, no longer open, accepted instead of accepted, waiting, no longer open.

## Findings

Read at `34be3a35`.

- `OnChanged` starts `ApplyAsync` without waiting for it. `ApplyAsync` first writes the store and raises `_changed` afterwards, on whatever thread the write ends. The writes go in order; what follows them does not. So the fault is in the app and not in the test: an older open state can reach the screen after a newer open one, and of two closed states the wrong one stays, because a closed state is final (`ChannelFriendInviteItem.Merge`).
- `AnswerAsync` awaits the same method, so the answer to a press and a push can pass each other too.

## Tasks

1. States of one message reach `_changed` in the order in which they arrived, whichever thread the store answers on and also when a write is slow or fails. Prefer the simplest way that holds, for example raising before the write; then check that a room that is opened or read again between the two does not put the older stored state back on the card, and that `AnswerAsync` returns after both as now.
2. The test proves the order with a store whose first write ends last. The existing test stays and may wait for the stored state, not for a time.

## Constraints

- The stored result stays as it is: a closed state stays, the cursor does not move.
- No lock around the store, no queue that outlives the session, no log line.

## Definition of done

- [ ] The new test fails on the old order every time, not by chance; the class ran 200 times without a failure, with commands and counts in the PR.
- [ ] The affected parts of `Nx.UI.Tests` and the architecture tests pass; a draft pull request with a green `CI gate`.
