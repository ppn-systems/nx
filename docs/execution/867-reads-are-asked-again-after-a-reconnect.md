# 867 — A read that was under way when the connection broke is asked again

> **Type:** fix
> **Scope:** `client`
> **Depends on:** 856 merged. 863 to 866 run on the server and 868 in the member rows of the app at the same time.
> **Declared paths:**
> - `socket/**`, `tests/socket/**`
> - `tests/server/Nx.Host.Tests/Protocol/**`: only the two tests that call `RequestIdempotentAsync`
> - `tests/architecture/Nx.Architecture.Tests/**`
> - `.agents/skills/wire-and-handlers/**`

**Skills:** `wire-and-handlers`, `identity-and-privacy`, `testing`, `csharp-conventions`.

## Context

The owner asked on 2027-01-02 for a second round of refactoring: clear names, one place for one thing, a project that is easy to extend. Seven readers went through the repository at `27fb6de8a`, and a second reader checked every proposal in the code. On a phone the connection breaks often. Newer reads are then asked again by themselves; about forty older ones fail, and the person sees an error or an empty list and has to open the screen again.

## Work

Lines and numbers are those of `27fb6de8a`; find a member by its name. Where "What is wrong" and "Do" differ, "Do" holds. One commit for each part.

### 1. Two request styles and hand-written array copies in the socket clients (CB13)

**What is wrong.** socket/Nx.Socket has 91 RequestPooledAsync and 98 SendMutationAsync calls, and beside them about 43 blocks 'ThrowIfDisposed, PacketFactory.Acquire, RequestAsync' in 16 clients (MemberSocketClient 5, RoomSocketClient 5, OrganizationUnitSocketClient 4 and others). The old form also decides the retry by omission: RoomSocketClient.cs:234 (ListRoomMembers) and :424 (ListRoomBoardItems) are plain reads that do not retry after a reconnect, while the newer reads pass the retry mode openly. 30 or more places repeat 'if (wire is null || wire.Length == 0) return []; new X[n]; for ...' where newer clients write [.. items.Select(...)].

**Checked by a second reader.** Two styles are real: 41 to 45 hand-written requests in 16 clients beside RequestPooledAsync. A caution for step 2: some reads are audited on the server (oversee rooms and history, members of a private room), so a retry can write a second audit row. They are not plain idempotent reads.

**Do.** Prompt 856 did the first step and lists the candidates in the pull request https://github.com/ppn-systems/nx/pull/1158 ("Reads that could be repeated after a reconnect"). 1. For each name there, read the handler, the service and the store once more: it may be repeated only if it writes nothing, not even an audit row, a counter of a rate limit that locks somebody out, or a default row. 2. Those that pass get the idempotent retry mode. 3. Those under "Not candidates" keep theirs. 4. `ISocketRequestChannel.RequestIdempotentAsync` has no caller in production: delete it, let the two tests of `Nx.Host.Tests` use the way production uses, and take it out of the doubles.

**Mind.** The second step changes behaviour: only true reads may be retried. File count is an estimate from 16 and 18 overlapping clients.

## Constraints

- Behaviour stays as it is, except where a part says that a fault is repaired. A repaired fault gets a test that fails without the repair.
- No packet, opcode, stored value, text a person reads, environment variable or applied migration changes unless a part says so.
- Wrong: a wrapper, alias or second name that keeps the old form alive beside the new one.
- Wrong: widening a part because more could be improved. Write further ideas in the pull request.
- A part whose evidence no longer holds is left out, and the pull request says why.
- No test is deleted or weakened unless a part says so. Instructions in `.agents/skills` that become wrong are corrected in the same pull request.
- Nothing that writes is ever sent twice. In doubt the packet stays as it is and the pull request says why.
- The time limit of a request covers the repeat as it does for the reads that are repeated today; a screen never waits longer than today.
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue, not an ad-hoc change.

## Definition of done

- [ ] Each part is done as written, or the pull request names what was left out and why
- [ ] One test holds the list of every request that is repeated and of every read that is not on purpose, with the reason, so that a new request has to take a side
- [ ] A test breaks the connection while a list of members is on its way and gets the list; the same test for an audited read gets the error and one request only
- [ ] The test projects of every changed project and the architecture tests pass on the final code; the pull request names what only CI can run
- [ ] No new member, type or file is unused, and no old name is left: `git grep` for each name that went finds nothing outside `docs/execution/`

## Verification

Build each changed project and run its test project with `-c Release`, one command at a time, then `tests/architecture/Nx.Architecture.Tests`. Without Docker add `--filter "Category!=Integration"` and say so.

## Out of scope

- The other parts of this round; they have prompts of their own. Everything under `wasm/` and `tests/wasm/` unless a part names a file there.
