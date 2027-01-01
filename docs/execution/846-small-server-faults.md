# 846 — Small faults on the server that the study found

> **Type:** fix
> **Scope:** `server`
> **Depends on:** nothing. 845 and 847 to 851 run at the same time; 845 renumbers log event ids, so take a free number above the highest and keep both sides in a merge.
> **Declared paths:**
> - `server/Nx.Application/Retention/**`, `server/Nx.Application/Internal/Logging.cs`, `server/Nx.Domain/**/Retention*.cs`
> - `server/Nx.Infrastructure/Persistence/{Retention,Chat/Messages,DataSubjects}/**`
> - `server/Nx.Host/Omnichannel/**`, `server/Nx.Host/Composition/**`, `server/Nx.Host/**/HostWorkers.cs`
> - `server/Nx.Handlers/Realtime/**`
> - `tests/server/**`, `tests/architecture/Nx.Architecture.Tests/**`

**Skills:** `postgres-and-tenancy`, `omnichannel`, `chat-rules`, `identity-and-privacy`, `testing`, `csharp-conventions`.

## Context

The owner asked on 2027-01-02 for a second round of refactoring: clear names, one place for one thing, a project that is easy to extend. Seven readers went through the repository at `27fb6de8a`, and a second reader checked every proposal in the code. These parts repair things that are wrong today or that hide a failure.

## Work

Lines and numbers are those of `27fb6de8a`; find a member by its name. Where "What is wrong" and "Do" differ, "Do" holds. One commit for each part.

### 1. The columns to blank when message content is removed are listed by hand in several SQL statements (SE02)

**What is wrong.** server/Nx.Infrastructure/Persistence/Retention/RetentionSql.cs:36-45 (TombstoneExpiredMessages) and :93-102 (TombstoneClearedMessages): the two statements are the same except for the CTE that picks the victims. Recall has its own list in server/Nx.Infrastructure/Persistence/Chat/Messages/MessageMutationSql.cs:59-70. Erasure of channel messages has one in server/Nx.Infrastructure/Persistence/DataSubjects/DataSubjectSql.Erasure.cs:391-397. I did not look for a test that ties these lists together.

**Checked by a second reader.** True for retention: the SET list and the whole tail are the same text twice. Recall is not the same list: it does not clear attachment_removed_at and attachment_removed_by, and it also clears the pin. So sharing one fragment with recall must leave those apart.

**Do.** Internal MessageBlankingSqlColumns (the suffix SqlColumns is what the smoke catalog recognises) with BlankedContent = body and the attachment columns up to attachment_count. Recall uses it beside its own recalled_*, pinned_* and mod_seq. The two retention statements use it plus attachment_removed_at/by, and share one const for the tail after 'victims'. The channel erasure keeps its own list (another table, body = ''). Test over schema-catalog.txt: every column of message and omni_message is either in the blanking list of its statements or on a list of columns that hold no content. Compare the evaluated constants before and after.

**Mind.** The SQL text must stay equivalent: compare the evaluated constants before and after. The SQL smoke catalog and the placeholder guard read these classes.

### 2. OmnichannelRoutingWorker also expires friend requests and poll actions, and logs their failures as inbound failures (SE06)

**What is wrong.** server/Nx.Host/Omnichannel/OmnichannelRoutingWorker.cs: SweepAsync drains the routing queue, then expires friend requests, then expires poll actions. Failures of the last two are logged with InboundOrganizationFailed. The class comment names only routing. HostWorkers.cs:97 builds a friend request store just for it.

**Checked by a second reader.** True: SweepAsync runs three jobs, and both expiry failures are logged with InboundOrganizationFailed.

**Do.** ConnectorActionExpiryWorker in server/Nx.Host/Omnichannel for friend requests and poll actions, with its own log event (new unique id), started in HostWorkers with the same interval and with isolation per organization and per action. Build it directly on OrganizationLoop.RunAsync/PassAsync, so SE07 need not touch it again. Move OmnichannelRoutingWorkerFriendExpiryTests to it.

**Mind.** Low. Keep the interval and the per-organization error isolation.

### 3. Who is told about a contact's change is decided in three notifiers, and one differs (SE14)

**What is wrong.** server/Nx.Handlers/Realtime/Notifiers/ContactRealtimeNotifier.cs:48-75, DealRealtimeNotifier.cs:55-76 and FollowUpRealtimeNotifier.cs:60-85 each write 'no conversation: managers, otherwise the audience of every conversation'. Deal and FollowUp add the member who added the contact (addedBy). Contact sends to `new Audience(VisibilityMode.AssignedOnly, [])`, so the member who added a contact without a conversation gets no live change of it. I read this from the code and did not reproduce it.

**Checked by a second reader.** True: the contact notifier passes an empty list where deals and follow-ups pass addedBy, and CanSeeContactAsync says the member who added a contact without a conversation sees it. ContactProfile already carries CreatedByMemberId, so nothing has to be passed in.

**Do.** ConversationAudienceFanOut.ResolveContactAudiencesAsync(organizationId, conversations, addedBy, ct), returning one audience (managers plus addedBy) when there is no conversation. All three notifiers use it. ContactRealtimeNotifier passes contact.CreatedByMemberId; no interface changes. Test: the member who added the contact gets ContactChangedEvent, another member without the assign right does not. 4 to 5 files.

**Mind.** Low. It widens one audience by a member who can already see the contact; add a permission test.

### 4. RetentionPurgeService: a new kind of record to purge needs seven edits, and one was already missed (SC-10)

**What is wrong.** server/Nx.Application/Retention/RetentionPurgeService.cs:213-353. Eight blocks have one form (cutoff, RunStepAsync, RunBatchesAsync, store.PurgeX, counter). A new one also needs: a member of RetentionStep, a field of PassCounts and its ToResult, a positional parameter of RetentionPassResult (12 ints in a row), the sum at lines 331-334, and a parameter of Logging.RetentionPassCompleted. Missed: AnnouncementsDeleted is in the sum, but is not passed to the log (lines 336-346). PurgePollActionsAsync reports as step ConnectorCommands (line 276), so a failure of the poll ledger is logged under the wrong step. The same class also deletes stored objects with its own model of an unreachable store (StoreReach, ObjectRun, DeleteBatchAsync, about 200 lines).

**Checked by a second reader.** Both faults are confirmed: AnnouncementsDeleted is in the sum but not in the log call, and PurgePollActionsAsync runs as step ConnectorCommands. Only 9 files is wrong: RetentionPassResult is used in 11 test files, so replacing its members by Deleted(step) costs more than it gives. Moving the object deletion out is not backed by a fault.

**Do.** 1. Add AnnouncementsDeleted to RetentionPassCompleted. 2. Add RetentionStep.PollActions and use it. 3. A private static array of simple steps (step, cutoff, purge delegate, counter action) and one loop for the record purges that have the same form, in the present order; the steps on messages, files and the queue stay written out. 4. Keep RetentionPassResult's named members. 5. Test: every counter in the sum appears in the log line. About 5 files.

**Mind.** Order of steps matters (recalled files join the queue before it is emptied): keep the list order. The log event RetentionPassCompleted changes its fields; look for a dashboard or guard that reads them. Account for AOT: plain delegates, no reflection.

## Constraints

- Behaviour stays as it is, except where a part says that a fault is repaired. A repaired fault gets a test that fails without the repair.
- No packet, opcode, stored value, text a person reads, environment variable or applied migration changes unless a part says so.
- Wrong: a wrapper, alias or second name that keeps the old form alive beside the new one.
- Wrong: widening a part because more could be improved. Write further ideas in the pull request.
- A part whose evidence no longer holds is left out, and the pull request says why.
- No test is deleted or weakened unless a part says so. Instructions in `.agents/skills` that become wrong are corrected in the same pull request.
- A recall after an administrator had removed the file leaves `attachment_removed_at` and `attachment_removed_by` set. Keep that, and say so in the test of part 1.
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue, not an ad-hoc change.

## Definition of done

- [ ] Each part is done as written, or the pull request names what was left out and why
- [ ] The test projects of every changed project and the architecture tests pass on the final code; the pull request names what only CI can run
- [ ] No new member, type or file is unused, and no old name is left: `git grep` for each name that went finds nothing outside `docs/execution/`

## Verification

Build each changed project and run its test project with `-c Release`, one command at a time, then `tests/architecture/Nx.Architecture.Tests`. Without Docker add `--filter "Category!=Integration"` and say so.

## Out of scope

- The other parts of this round; they have prompts of their own. Everything under `wasm/` and `tests/wasm/` unless a part names a file there.
