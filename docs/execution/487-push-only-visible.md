# 487 — A changed message is pushed only to members who may see it, and keeps its mentions

> **Type:** fix
> **Scope:** chat
> **Depends on:** none (488 and 489 run in parallel; both also edit `server/Nx.Application/Chat/**`, in other files, and 488 edits `InMemoryChatStore*`, in other members: keep your hunks small)
> **Declared paths:**
> - `server/Nx.Abstractions/Persistence/Chat/{IMessageMutationStore,IMessagePinStore,IMessageReactionStore,MessageMutationResult,MessageReactionResult}.cs`, and new files beside them
> - `server/Nx.Abstractions/Realtime/IChatRealtimeNotifier.cs`
> - `server/Nx.Application/Chat/{RoomMessageActionService,RoomReactionService,RoomPreferenceService}.cs`
> - `server/Nx.Handlers/Realtime/**`
> - `server/Nx.Infrastructure/Persistence/Chat/**` (not `RoomMembershipSql.cs`, `PostgresRoomStore.cs`, `PostgresRoomInvitationStore.cs`, `RoomInvitationSql.cs`, `PostgresRoomPreferenceStore.cs`)
> - `tests/server/**`

Read the `chat-rules`, `postgres-and-tenancy`, `wire-and-handlers` and `testing` skills first.

## Findings

All were read in the code of `origin/master`, not reproduced. Confirm each with a failing test before you change anything; if one is wrong, say so and leave it.

1. **Text reaches a member who may not see the message.** Every read of a room filters by the reader: `seq > cleared_before_seq` and no `message_hidden` row (`RoomTimelineSql.SyncRoomDelta`, `GetNewestRoomMessages`, `GetRoomHistoryBefore`; `MessageSearchSql`). The push does not. After an edit, a reaction, a removed reaction or a pin, the store returns the whole message and `RoomTimelineDispatch.DispatchRoomTimelineAsync` multicasts it to the room group. So:
   - a member added while "new members may see history" is off (their `cleared_before_seq` is the sequence at the time they joined) receives the full text of an older message as soon as somebody reacts to it, pins it or edits it;
   - a member who removed a message for themselves, or cleared the history, gets it back, and the client stores it on the device again (`SocketWorkspaceSession.OnTimelinePush`, `RoomTimelines.Put` inserts an unknown row).
2. **A changed message loses its mentions.** `PostgresMessageMutationStore`, `PostgresMessagePinStore` and `PostgresMessageReactionStore` build the returned record from the message row and the reaction chips only, never from `message_mention`. The event therefore carries an empty mention list, and every client that is online replaces its row with one that no longer mentions anybody, in memory and in its local store. A later delta does not repair it. `MessagePageHydrator` shows how the read paths attach mentions.

## Tasks

1. The stores return, from the same transaction and the same batch as the write (no extra round trip), the members of the room who may not see that message: `cleared_before_seq >= seq`, or a `message_hidden` row. Return only their ids, in a small typed result. Every query carries `organization_id`.
2. The dispatcher does not send the event to a connection of any of those members. The common case, nobody excluded, keeps the single group multicast it has today. The filter runs inside the room's ordered dispatch, so the order of events in a room does not change. Do not build it from a list of all members of the room.
3. A newly created message needs no such list. Make it impossible to forget for a change: a change event cannot be published without saying who may not see it.
4. Recall: the event carries no text. Decide from the client's code whether a member who may not see the message needs it (for example to blank a quote of it that they hold). Keep sending it if so, otherwise exclude them too. State the choice and the reason in the PR. A recall must never leave text on a screen that it would have removed before.
5. The three stores attach the mentions of the message to the record they return, in the same batch, exactly as a sync would.
6. If a member's visibility changes while the event is waiting in the queue, say in the PR what happens and why it is acceptable, or close it if that costs no query per event.

## Constraints

- No wire change, no migration, no client change.
- No additional round trip for an edit, a pin or a reaction; the tests that count round trips must still pass unchanged.
- No message text, member name or member id in a log line added here.
- D9: nothing crosses organizations.

## Definition of done

- [ ] Integration tests (PostgreSQL) for each of edit, pin, unpin, reaction and removed reaction: the excluded list holds exactly the members with cleared history up to the message and those who hid it, and is empty when nobody did; a member of another room or organization never appears.
- [ ] A test on real connections of the realtime test kit: the excluded member's connections, two of them, receive nothing; the others receive the event once and in order. It fails when the filter is removed.
- [ ] Tests that a message with mentions still carries exactly those mentions after each of these changes. They fail on the old code.
- [ ] `Nx.Application.Tests`, `Nx.Host.Tests` and `Nx.Architecture.Tests` pass.

## Verification

Build each changed `.csproj` and run the three test projects above, one `dotnet` command at a time, with the flags in `AGENTS.md`. Without Docker, run the integration tests you add against a local PostgreSQL if you can, and say what only CI ran.

## Out of scope

- Telling the member's other devices about "delete for me" and "clear history" (a prompt of its own).
- The rule for new members itself (488), and leaving groups on removal (489).
- Quotes in newly sent replies.
