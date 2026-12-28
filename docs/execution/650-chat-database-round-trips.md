# 650 — Fewer round trips for sending and reading chat

- **Type:** perf (server)
- **Scope:** the tenant session and the chat stores
- **Depends on:** nothing. Prompt 651 (omnichannel stores) runs at the same time and does not touch `OrganizationDbSession`; keep its public members so that 651 compiles.
- **Declared paths:** `server/Nx.Infrastructure/Persistence/`, `server/Nx.Infrastructure/Chat/`, `server/Nx.Application/Chat/`, `server/Nx.Application/Abstractions/`, `tests/server/`

## Findings

- `OrganizationDbSession` always begins a transaction, also in `OpenDeferredAsync`. A read never commits, so its dispose sends a ROLLBACK of its own: two round trips for one statement, on every room guard, sync, history and inbox read.
- `PostgresRoomSendPrecheckStore` and `PostgresRoomTimelineStore` (append) open the session without deferring the pin, and the precheck asks for the direct-message switch in a trip of its own. A direct message costs 8 to 9 trips; about 5 to 6 are needed.
- `MessageAttachmentResolver.ResolveAsync` opens three sessions one after another for a message with a file.
- `RoomPresenceService.GetRoomReadStatesAsync` reads whole member records for two columns.

## Decided

1. A read of one batch sends pin and query together as one implicit transaction, with no BEGIN and no ROLLBACK. Reads with follow-up statements keep the explicit transaction.
2. The send path defers its pin, and the direct-message switch travels in the first batch.
3. One store read answers the three attachment questions. The read states get a read of what they use.
4. The row lock stays in a batch of its own where it is one today, and the order of locks does not change.

## Definition of done

- A table in the PR: round trips before and after for a send into a channel, a direct message, a message with a file, a room guard, a sync and a history page, counted with `PgTurnCountingRelay`; tests pin the new counts.
- A test as the runtime role with a pool of one connection: after a read without a transaction the next user of that connection sees no organization, and a query without a pin returns nothing. The same after a read that failed and one that was cancelled midway.
- Two-organization tests still pass unchanged.

## Constraints

- Remove code rather than add layers. No compatibility path for an earlier build. A test that only pinned what you replace goes; name it in the PR.
- The findings come from reading code, not from measuring. Check each one first; where it proves wrong or worth nothing, leave the code and say so in the PR.
- D9: the pin is what keeps organizations apart. If the implicit transaction cannot be proved safe for every caller, keep the explicit one there.
- The plausible wrong fix is a `set_config` for the session instead of the transaction, or a pin sent in another batch than its query. Neither is acceptable.
- No migration.

## Verification

`Nx.Application.Tests`, `Nx.Host.Tests` and `Nx.Architecture.Tests` in full, the integration tests against a PostgreSQL of your own (`NX_TEST_POSTGRES_ADMIN_CONNECTION`, see the `testing` skill).

## Out of scope

Omnichannel stores (651), indexes, push rows, search.
