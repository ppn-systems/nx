# 668 — A reply carries what somebody reads

- **Type:** refactor (wire, socket client, server)
- **Scope:** fields of replies and events that the client receives and never uses
- **Depends on:** PR #876 (merged). 666, 667, 669 and 670 run at the same time; each deletes its own lines of `DeadMemberAllowList.cs`.
- **Declared paths:** `contracts/`, `server/`, `socket/`, `app/Nx.Shell/`, `ui/Nx.UI.Showcase/`, `tests/`

## Findings

`DeadMemberAllowList.cs` has about 35 entries under `Nx.Socket.` with the reason "no screen uses it yet". They cost bytes in every reply and, for some, columns in every query.

## Decided

1. Go through every one of these entries and give each one of three answers: **deleted** from the outcome and, when nothing else reads the wire field, from the wire and from the query behind it; **used**, when the client should have read it and a defect follows from not doing so; **kept**, with a reason that is true and specific.
2. "Used" needs evidence: name what goes wrong today. Do not repair more than three such cases here; report the others. Look at these first: `ChatTimelinePush.*`, `ChannelMessageSnapshot.QuotedMessageId`, `ObjectUploadTicketOutcome.ExpiresAtUnixMs`, `ObjectDownloadTicketOutcome.ExpiresAtUnixMs`, `SignInWithPasswordOutcome.HomeNodeWebSocketUrl` (D8 names the seam: keep it unless it can never be filled), `OverseeRoomSnapshot.IsArchived`.
3. An identifier that a reply repeats is needed only if the client matches by it. Check how a reply finds its request (the sequence id) before deleting.
4. No compatibility with older versions is needed: remove the field, make the orders contiguous, raise `WireProtocol.Version` as the wire skill says.

## Definition of done

- A table in the PR body: entry, answer, one line of evidence.
- The three golden files change only by what was removed.
- For every shortened query a test reads the remaining columns with values that differ, so that a shifted ordinal fails.
- The entries that are answered leave the allow-list.

## Constraints

- Frozen packets stay as they are. Nothing is removed from audit, export or erase. No log or reply gains data.

## Verification

`Nx.Contracts.Tests`, `Nx.Socket.Tests`, `Nx.Host.Tests`, `Nx.Application.Tests` with a PostgreSQL of your own, `Nx.UI.Tests` in parts, `Nx.Web.Tests`, `Nx.Architecture.Tests`.

## Out of scope

Members under `Nx.UI.` and `Nx.Web.` (666, 667).
