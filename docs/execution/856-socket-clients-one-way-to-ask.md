# 856 — Socket clients: one way to ask, one place for a refusal, one sign-in answer

> **Type:** refactor
> **Scope:** `client`
> **Depends on:** nothing. 848, 849, 851, 854, 855 and 857 run at the same time; 857 works in `app/Nx.Shell/Services`.
> **Declared paths:**
> - `socket/**`, `tests/socket/**`
> - `app/Nx.Shell/Services/Session/SocketSessionTransport.cs` and its tests in `tests/app/Nx.UI.Tests/**`
> - `tests/architecture/Nx.Architecture.Tests/**`
> - `.agents/skills/wire-and-handlers/**`

**Skills:** `wire-and-handlers`, `identity-and-privacy`, `admin-portal`, `testing`, `csharp-conventions`.

## Context

The owner asked on 2027-01-02 for a second round of refactoring: clear names, one place for one thing, a project that is easy to extend. Seven readers went through the repository at `27fb6de8a`, and a second reader checked every proposal in the code. A new request can be written in two ways today, and only one of them says what happens after a reconnect.

## Work

Lines and numbers are those of `27fb6de8a`; find a member by its name. Where "What is wrong" and "Do" differ, "Do" holds. One commit for each part.

### 1. Refusals of a request are caught by every socket client and again above it (CB05)

**What is wrong.** SocketSession.SendAsync (socket/Nx.Socket/Connection/SocketSession.cs about 488-503) turns an access refusal into a status only for MutationResult; RequestPooledAsync throws. So socket/Nx.Socket/Identity/StaffRecords/StaffRecordSocketClient.cs (+ .Reminders.cs) repeats 'catch (Exception ex) when (IsRefusal(ex)) return (RequestRejectionMapper.ToStatus(ex), ...)' 14 times, and PasswordWriteRequest.cs:36, OrganizationSettingsSocketClient.cs:58, ConversationSocketClient.cs:132, DeviceSessionSocketClient.cs:205 each have their own version, with three different sets of statuses that count as a refusal. All other clients throw, so SocketCallGuard in Nx.Shell (67 uses) and RequestRejectionMapper in wasm session files catch there. A caller cannot tell from the signature which kind it holds.

**Checked by a second reader.** The repeats are real (14 in StaffRecordSocketClient, others in PasswordWriteRequest and OrganizationSettingsSocketClient). But a new member on ISocketRequestChannel breaks seven hand-written test channels, and DeviceSessionSocketClient must keep 'no answer' apart from 'refused', so it cannot use it. MarkConversationReadAsync takes every rejection as an answer on purpose.

**Do.** No change of ISocketRequestChannel. Add an internal static helper RequestRefusal.AsAnswerAsync(Func<Task<T>> request, Func<OpStatus, T> refused) in socket/Nx.Socket/Connection that catches Unauthorized, Forbidden and RateLimited as IsRefusal does now. Use it in StaffRecordSocketClient (both files), PasswordWriteRequest and OrganizationSettingsSocketClient, and delete IsRefusal. Check that the callers of the last two show RateLimited as a status with the same text as the exception. ConversationSocketClient and DeviceSessionSocketClient stay. About 6 files; priority medium.

**Mind.** Where the sets differ (RateLimited, everything), one of them changes behaviour: a rate limit that was a status may throw or the other way round. Write a table of old and new first. Keep the rate-limit signal raised as today.

### 2. One sign-in answer is written as three records and an eight-element tuple (CB10)

**What is wrong.** SignInWithPasswordOutcome and SessionAuthOutcome (socket/Nx.Socket/Identity/Sessions) and SessionAuthReply (socket/Nx.Socket.Sessions) carry the same 12 or so fields; HomeNodeWebSocketUrl is the only extra. DeviceSessionSocketClient.ReadPrincipal returns an eight-element tuple that is taken apart twice (about lines 42-60 and 105-125), and SocketSessionTransport.cs in Nx.Shell copies both records field by field. A new field of the signed-in member therefore costs six or more edits.

**Checked by a second reader.** The tuple of eight with two strings and four Guids is a real hazard. The file count is misleading: server/Nx.Abstractions has its own type named SignInWithPasswordOutcome, so a grep mixes two types; 108 files name one of the three. Moving the fields below .Principal touches every reader in tests and wasm for little.

**Do.** Add record SessionPrincipalSnapshot in Nx.Socket/Identity/Sessions as the return type of ReadPrincipal; DeviceSessionSocketClient builds both outcomes from it by name. SocketSessionTransport gets one private mapping method. The public shape of SignInWithPasswordOutcome and SessionAuthOutcome stays. Change the test ReadPrincipal_CopiesAllSevenFields. Split socket/Nx.Socket.Sessions/Enums.cs into one file per type. About 9 files, size S.

**Mind.** wasm AdminSession.cs and SessionRestorer.cs read the fields and change with it. 43 files name one of the three records; many only build a value in a test, so a factory in the fixtures first lowers the diff.

### 3. Two request styles and hand-written array copies in the socket clients (CB13)

**What is wrong.** socket/Nx.Socket has 91 RequestPooledAsync and 98 SendMutationAsync calls, and beside them about 43 blocks 'ThrowIfDisposed, PacketFactory.Acquire, RequestAsync' in 16 clients (MemberSocketClient 5, RoomSocketClient 5, OrganizationUnitSocketClient 4 and others). The old form also decides the retry by omission: RoomSocketClient.cs:234 (ListRoomMembers) and :424 (ListRoomBoardItems) are plain reads that do not retry after a reconnect, while the newer reads pass the retry mode openly. 30 or more places repeat 'if (wire is null || wire.Length == 0) return []; new X[n]; for ...' where newer clients write [.. items.Select(...)].

**Checked by a second reader.** Two styles are real: 41 to 45 hand-written requests in 16 clients beside RequestPooledAsync. A caution for step 2: some reads are audited on the server (oversee rooms and history, members of a private room), so a retry can write a second audit row. They are not plain idempotent reads.

**Do.** Only commit 1 of the correction: move the hand-written blocks to `RequestPooledAsync` with the retry behaviour of today written out, so that no request is repeated that was not repeated before. Leave sign-in, password, the share of the local data key and the sign-out with its own time limit. Use collection expressions with a null guard in place of the copied loops; no new helper class. Which reads may be repeated after a reconnect is not decided here: list the candidates in the pull request, without those that write an audit row.

**Mind.** The second step changes behaviour: only true reads may be retried. File count is an estimate from 16 and 18 overlapping clients.

## Constraints

- Behaviour stays as it is, except where a part says that a fault is repaired. A repaired fault gets a test that fails without the repair.
- No packet, opcode, stored value, text a person reads, environment variable or applied migration changes unless a part says so.
- Wrong: a wrapper, alias or second name that keeps the old form alive beside the new one.
- Wrong: widening a part because more could be improved. Write further ideas in the pull request.
- A part whose evidence no longer holds is left out, and the pull request says why.
- No test is deleted or weakened unless a part says so. Instructions in `.agents/skills` that become wrong are corrected in the same pull request.
- Buffers with a password, a token or a key are cleared exactly where they are cleared today.
- The portal uses these clients: `tests/wasm/Nx.Web.Tests` is run too, and nothing under `wasm/` is edited.
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue, not an ad-hoc change.

## Definition of done

- [ ] Each part is done as written, or the pull request names what was left out and why
- [ ] The pull request holds a table of every converted request with its retry behaviour before and after
- [ ] The test projects of every changed project and the architecture tests pass on the final code; the pull request names what only CI can run
- [ ] No new member, type or file is unused, and no old name is left: `git grep` for each name that went finds nothing outside `docs/execution/`

## Verification

Build each changed project and run its test project with `-c Release`, one command at a time, then `tests/architecture/Nx.Architecture.Tests`. Without Docker add `--filter "Category!=Integration"` and say so.

## Out of scope

- The other parts of this round; they have prompts of their own. Everything under `wasm/` and `tests/wasm/` unless a part names a file there.
