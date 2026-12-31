# 792 — Reminders, follow-ups and announcements share one timed loop

> **Type:** refactor
> **Scope:** server host
> **Depends on:** none. 753, 775, 778 to 788 run beside this one and are not on master yet; 762 changes the socket channel, 785 to 788 shorten tests, so keep your test changes to additions in few places. 751 and 765 are merged
> **Declared paths:**
> - `server/Nx.Host/Reminders/ReminderWorker.cs`
> - `server/Nx.Host/Omnichannel/FollowUpWorker.cs`
> - `server/Nx.Host/Announcements/AnnouncementWorker.cs`
> - `server/Nx.Host/Internal/**`
> - `server/Nx.Host/Composition/HostWorkers.cs`
> - `server/Nx.Infrastructure/Persistence/Omnichannel/PostgresFollowUpStore.cs`
> - `tests/server/Nx.Host.Tests/*WorkerTests.cs`
> - `tests/server/Nx.Application.Tests/PostgresFollowUpStore*Tests.cs`
> - a new test class beside the named ones, if a new test fits none of them

Read the `postgres-and-tenancy`, `omnichannel`, `csharp-conventions` and `testing` skills first.

Part of the refactoring and performance work the owner asked for on 2026-12-31. The numbers were measured on a throwaway PostgreSQL 16 with 100,000 conversations and 930,000 chat messages, or counted in the code; check them before you build on them.

## Findings (read at `d49a80e6`)

- **Where:** server/Nx.Host/Reminders/ReminderWorker.cs:29,40,59; server/Nx.Host/Omnichannel/FollowUpWorker.cs:28,49,68; server/Nx.Host/Announcements/AnnouncementWorker.cs:25,27,46; server/Nx.Host/DataSubjects/DataSubjectWorker.cs:30,50; server/Nx.Application/Identity/DataSubjectJobRunner.cs:94-102
- **What:** RunAsync and RunPassAsync are the same code in the reminder, follow-up and announcement workers apart from the log method and the inner call. Reminder and follow-up also share the due-list, resume-after and max-failed loop. Each worker lists all organizations itself and then opens sessions one organization at a time. With nothing due, one organization costs per pass: reminders 1 read session (PostgresRoomBoardStore.ListDueRemindersAsync, OpenReadAsync); follow-ups 1 transaction (PostgresFollowUpStore.ListDueAsync, OpenAsync, although it only reads); announcements 1 transaction with two UPDATE statements (PostgresAnnouncementStore.ProcessDueAsync:208); data subjects 3 sessions (list expired exports, ClearReplayIdentifiersAsync, ClaimNextAsync), the last two being committed write transactions.
- **Checked by a second reader:** Low to medium value; mostly a refactoring, with a small gain in idle database load. Step 1: list due follow-ups through OpenReadAsync, and run export expiry and replay-identifier clearing at most every 10 minutes per organization, not hourly, because of the 48 h owner limit. Always run them on the first pass after start and retry after a failure. That leaves about 9 round trips per organization per pass instead of about 15 to 17. The interval needs state per organization or a separate method called by DataSubjectWorker; ExpiredExport_IsQueuedForDeletion_AndMarkedExpired in DataSubjectJobRunnerTests expects RunOnceAsync to expire exports and must be adapted. Step 2: one shared helper for the timer, organization list and fault barrier of the three identical workers, plus one due loop for reminder and follow-up, about -120/+80. DataSubjectWorker differs: it waits for the first tick, has a configurable interval and logs with another method, so it can stay as it is. Drop step 3. Unit tests that run without Docker: ReminderWorkerTests, FollowUpWorkerTests, AnnouncementWorkerTests, DataSubjectWorkerTests, DataSubjectJobRunnerTests. The section Change below decides where the two differ.

## Goal

the next timed feature adds its own work, not another copy of the loop.

## Change

- One helper owns the timer, the list of organizations and the rule that one failing organization never stops the others.
- One due loop serves reminders and follow-ups.
- `HostWorkers` keeps the inbound worker and one `Task[]`.
- `DataSubjectWorker`, its intervals, `BuildHost` and the text `new DataSubjectWorker(`, which a test looks for, stay as they are.
- `ListDueAsync` of follow-ups uses `OpenReadAsync`: 3 round trips to 1 (counted).

## Definition of done

- [ ] Measured before and after, in the PR: round trips of the follow-up list with the counter the round-trip tests use, and lines.
- [ ] These tests pass unchanged: ReminderWorkerTests, FollowUpWorkerTests, AnnouncementWorkerTests, DataSubjectWorkerTests and PostgresFollowUpStoreIntegrationTests. Log event ids, the first pass at start and the start order stay
- [ ] One new test: the follow-up list costs one round trip. The shared loop needs no test of its own when the worker tests above fail with it broken; show that once in the PR
- [ ] No test asserts milliseconds. Few and short tests: no case that another test already proves, no test of a constant or of its own set-up
- [ ] No migration, no change of a packet, a permission, a retention period or an owner decision. If one is needed, open a `blocked` issue
- [ ] Every command below exits `0`

## Verification

Build and test `tests/server/Nx.Host.Tests` and the follow-up classes of `tests/server/Nx.Application.Tests`, and `tests/architecture/Nx.Architecture.Tests`. A script that fills a database for the measurement stays outside the repository; its SQL goes into the PR. PostgreSQL 18 is what the servers run; say which version you measured on.

## Out of scope

- Other findings you meet on the way: name them in the PR in one line each.
