# Prompt 494 — editing a message follows the posting rules

- **Type:** fix
- **Scope:** chat
- **Depends on:** 487 (on `master`)
- **Declared paths:**
  - `server/Nx.Application/Chat/RoomMessageActionService.cs`
  - `server/Nx.Abstractions/Persistence/Chat/IMessageMutationStore.cs`
  - `server/Nx.Abstractions/Persistence/Chat/IRoomSendPrecheckStore.cs`, `RoomSendPrecheck.cs`
  - `server/Nx.Infrastructure/Persistence/Chat/PostgresMessageMutationStore.cs`, `MessageMutationSql.cs`, `ChatSessionQueries.cs`, `RoomSeqSql.cs`
  - `server/Nx.Infrastructure/Persistence/Chat/PostgresRoomSendPrecheckStore.cs`, `RoomSendPrecheckSql.cs`
  - `server/Nx.Domain/Chat/MessageMutationPolicy.cs`, `RoomAuthorizer.cs`, and the file that declares `MessageMutationStatus`
  - `server/Nx.Host/Composition/ChatComposition.cs`
  - `tests/server/Nx.Application.Tests/**`, `tests/server/Nx.Server.TestDoubles/**`, `tests/server/Nx.Host.Tests/**` (chat message actions only)
  - `.agents/skills/chat-rules/SKILL.md`

## Findings (read on master 7bd57617, before 487 changed the return types of the store; confirm each with a failing test first)

1. `RoomMessagingService.SendMessageAsync` refuses a send when `RoomAuthorizer.CanPostMessage` says no (the organization permission `ChatMessagePost`, the room's `ModeratorsOnly` policy, the room's `SendMessages` member permission) and, in a direct room, when `DirectMessageAllowed` is false (not friends, and the other member does not accept messages from strangers). `RoomMessageAppender.FindRejection` checks the room part again under the room row lock.
2. `RoomMessageActionService.EditMessageAsync` checks membership, an active room and `ChatMessageEditOwn`, and none of the rules above. `MessageMutationPolicy.DecideEdit` has no time limit.
3. Effect: a member who may no longer write in a room can put any new text into any of their old messages, and everyone in the room receives it live. In a direct room, a member the other person no longer accepts messages from can keep writing to them this way.

## Tasks

1. An edit is refused with `OpStatus.Forbidden` whenever a new user message from the same member in the same room would be refused for a posting rule: `CanPostMessage`, and the direct-room rule. Share the existing rule code and SQL; do not write a second copy of either rule.
2. The room part of the rule is checked again under the room row lock in the store, as the append does, so that a demotion or a policy change committed just before the edit is honoured. A refused edit rolls back and leaves no hole in the sequence.
3. Recall is not changed: a member who may no longer post can still take back their own message. Reactions and pins are not changed.
4. Keep the number of round trips of an edit the same in rooms that are not direct rooms, and at most one more in a direct room. Update the round-trip pins only if the direct-room read needs it, and say so in the PR.
5. Add one line on this rule to the "Edit, recall, retention" section of the `chat-rules` skill.

## Constraints

- No wire change, no migration, no client change. The client already shows a refused edit; confirm by reading, and report it if that is not so.
- Do not add a time limit to edits: that is a product decision of the owner. Mention it as a follow-up.
- The answer must not reveal which rule refused (same status as today's refused send).

## Definition of done

- [ ] Each of these is refused and leaves the stored text, the modification sequence and the room's last sequence unchanged, with no push: a `ModeratorsOnly` room edited by a member; a room without `SendMessages` edited by a member; a caller without `ChatMessagePost`; a direct room whose other member accepts no strangers and is no friend.
- [ ] A moderator in the first two rooms, and a friend in the direct room, can still edit.
- [ ] The same callers can still recall their own message.
- [ ] A PostgreSQL test proves the check under the lock: the policy changes after the service check and before the store runs, and the edit is refused.
- [ ] Every new test fails when its check is removed; the PR says how that was tried.

## Verification

```bash
dotnet build tests/server/Nx.Application.Tests/Nx.Application.Tests.csproj -c Release -p:EnableSourceLink=false -p:EnableSourceControlManagerQueries=false
dotnet test tests/server/Nx.Application.Tests/Nx.Application.Tests.csproj -c Release --no-build --verbosity minimal --filter "Category!=Integration"
```

Then `tests/server/Nx.Host.Tests` and `tests/architecture/Nx.Architecture.Tests` the same way. Tests that need PostgreSQL run in CI; run them against a local PostgreSQL as well if one is available, and say which ran.

## Out of scope

- A time limit on edits, an "edited" history, mentions inside an edited text.
- Hiding the edit action in the client for a member who may not post.
