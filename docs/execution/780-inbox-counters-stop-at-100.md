# 780 — The counts of the inbox stop at 100

> **Type:** perf
> **Scope:** server omnichannel
> **Depends on:** none. 778, 779, 781, 782, 783, 784 run beside this one and share no file with it; 751, 762, 764, 765, 772, 774 and 777 are in flight
> **Declared paths:**
> - `server/Nx.Infrastructure/Persistence/Omnichannel/InboxFilterSql.cs`
> - `server/Nx.Infrastructure/Persistence/Omnichannel/PostgresInboxFilterStore.cs`
> - `server/Nx.Abstractions/Persistence/Omnichannel/**`
> - `tests/server/Nx.Application.Tests/InboxFilterStoreIntegrationTests.cs`
> - a new test class beside the named ones, if a new test fits none of them

Read the `postgres-and-tenancy`, `omnichannel`, `csharp-conventions` and `testing` skills first.

Part of the refactoring and performance work the owner asked for on 2026-12-31. The numbers were measured on a throwaway PostgreSQL 16 with 100,000 conversations and 930,000 chat messages, or counted in the code; check them before you build on them.

## Findings (read at `d49a80e6`)

- **Where:** server/Nx.Infrastructure/Persistence/Omnichannel/InboxFilterSql.cs:23-32 (Unread) and :128 (Count); PostgresInboxFilterStore.cs:95-117; triggered by ui/Nx.UI.ViewModels/Workspace/Conversations/InboxFilterViewModel.cs:838 (gap of 10 s at :32)
- **What:** Count has no limit and no narrowing condition. For each conversation with something beyond the member's read mark, it runs an EXISTS over omni_message for a customer message after that mark. Measured with 100,000 conversations: 540-810 ms, 336,000 buffers and 66,667 probes into omni_message. JIT accounts for about 200 ms of it. The same count with the newest inbound sequence stored on the conversation: 59-66 ms, about ten times less.
- **Checked by a second reader:** First step without a migration: count each of the three figures in its own subquery that stops at 100 rows. Waiting walks the existing partial index; unread stops after 100 hits, so the 66,667 probes become about a hundred in the case measured. An agent with few unread rarely needs a probe, because last_seq is compared first. About +20/-8 lines of SQL in InboxFilterSql.Count, with a cap test in InboxFilterStoreIntegrationTests. The case that stays slow is an agent with fewer than 100 matches, where all conversation rows are still scanned (roughly the 60 ms measured for the version with the column); check this by measuring. Consider last_inbound_seq only if that is not enough, or for the unread filter of the list. If it is added, set it in the shared UpdateConversationAfterMessage by direction = inbound, and not for prepended messages. Medium value. The section Change below decides where the two differ.

## Goal

the inbox badge counts stop at 100, because the app shows "99+" above 99.

## Change

three subqueries in `InboxFilterSql.Count`, each with `LIMIT 100`. Walk the newest conversations first, so unread ones are found early.

**Meaning.** the packet does not change, but the three numbers are now "at most 100". Say so in the code and in the PR.

**Limit.** an agent with fewer than 100 unread still causes a scan of the conversation rows. Measure that case separately. Propose the stored column (a migration) only if it is still slow.

## Definition of done

- [ ] Measured before and after, in the PR: `EXPLAIN (ANALYZE, BUFFERS)` for a member with thousands unread, one with 5, and one with restricted visibility. Now 540-810 ms and 66,667 message lookups (measured); about a hundred lookups in the first case after (estimated).
- [ ] These tests pass unchanged: all of InboxFilterStoreIntegrationTests, InboxFilterHostIntegrationTests and InboxFilterViewModelTests.
- [ ] New tests, each of which fails without the change: 99, 100 and 101 matches for each count; organization B is not counted.
- [ ] No test asserts milliseconds. Few and short tests: no case that another test already proves, no test of a constant or of its own set-up
- [ ] No migration, no change of a packet, a permission, a retention period or an owner decision. If one is needed, open a `blocked` issue
- [ ] Every command below exits `0`

## Verification

Build and test `tests/server/Nx.Application.Tests`, and the InboxFilter classes of `tests/server/Nx.Host.Tests` and `tests/app/Nx.UI.Tests`, and `tests/architecture/Nx.Architecture.Tests`. A script that fills a database for the measurement stays outside the repository; its SQL goes into the PR. PostgreSQL 18 is what the servers run; say which version you measured on.

## Out of scope

- Other findings you meet on the way: name them in the PR in one line each.
