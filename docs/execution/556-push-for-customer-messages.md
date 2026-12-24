# 556 — A phone is alerted when a customer writes or a customer conversation is assigned

> **Type:** feat (server, satellite, client)
> **Scope:** `Nx.Domain`, `Nx.Abstractions`, `Nx.Application`, `Nx.Infrastructure`, `Nx.FCM`, `Nx.UI.ViewModels`
> **Depends on:** 555 (merged)
> **Declared paths:**
> - `server/Nx.Domain/Chat/NotificationReason.cs`
> - `server/Nx.Domain/Chat/NotificationOutboxEntry.cs`
> - `server/Nx.Domain/Omnichannel/`
> - `server/Nx.Abstractions/Persistence/Omnichannel/IConversationStore.cs`
> - `server/Nx.Abstractions/Persistence/Omnichannel/IAutoAssignStore.cs`
> - `server/Nx.Application/Omnichannel/Conversations/ConversationWorkflowService.cs`
> - `server/Nx.Application/Omnichannel/Routing/ConversationClaim.cs`
> - `server/Nx.Infrastructure/Migrations/Scripts/0047_customer_push.sql`
> - `server/Nx.Infrastructure/Persistence/Omnichannel/`
> - `server/Nx.Infrastructure/Persistence/Push/PushSql.cs`
> - `server/Nx.Infrastructure/Persistence/Push/PostgresPushDeliveryStore.cs`
> - `server/Nx.Infrastructure/Persistence/SqlEnumValues.cs` (only if a statement needs a new fragment)
> - `satellites/Nx.FCM/Payload/`
> - `ui/Nx.UI.ViewModels/Shell/`
> - `ui/Nx.UI.ViewModels/Workspace/WorkspaceViewModel*.cs` (only if the open path of 555 needs it for a customer conversation)
> - `app/Nx.Shell/Push/`, `app/Nx.Android/MainActivity.cs`, `app/Nx.Android/Push/`, `app/Nx.iOS/AppDelegate.cs`, `app/Nx.iOS/Push/` (only if the merged code of 555 picks data keys by name there)
> - `tests/server/Nx.Server.TestDoubles/`
> - `tests/server/Nx.Application.Tests/`
> - `tests/server/Nx.Host.Tests/`
> - `tests/satellites/Nx.FCM.Tests/`
> - `tests/app/Nx.UI.Tests/`
> - `docs/deploy/push-providers.md`
> - `.agents/skills/omnichannel/SKILL.md`
> - `docs/execution/556-push-for-customer-messages.md`

## Findings (master 9dffd7c5)

1. Only chat (`RoomMessageAppendSql.cs:69`) and announcements (`AnnouncementSql.cs:123`) write `notification_outbox`. Nothing tells an agent with the app closed that a customer wrote or that work arrived.
2. `ck_notification_outbox_subject` (0042) requires an announcement or a room and sequence, so a row about a customer conversation needs its own column.
3. `PostgresInboundMessageStore.TryApplyAsync` has one transaction. A replay returns at line 131 and a row older than everything stored at line 163. `UpdateConversationAfterMessage` (line 228) can **clear** the assignees of a resolved conversation under automatic routing (`MessageAppendSql.cs:53`), so recipients must be read after it. Routing then assigns in a later transaction (`InboundMessageFanOut.cs:71`).
4. History passes through the same path and the payload does not say so. A Zalo backfill looks back 72 hours and appends up to 200 entries (`ZaloBackfillPolicy.cs:26,29`); only the message's own time tells an old one from a new one.
5. Assignees are added by `SetConversationAssigneesAsync` (manual, and a claim of a conversation that is not open) and by `PostgresAutoAssignStore` (distribution, escalation, **and** self-claim and first reply through `ConversationClaim.cs:47`). Neither store knows who acted, and `StickyMemberId` does not say it: routing also sets it.
6. A disabled or erased member can still be in `assignee_member_ids`.
7. The worker claims a row within moments of the insert, so "one pending row" alone collapses almost nothing. `RetryPushJobs` and `ReleaseStaleClaims` put rows back to pending in batches: a unique index on pending rows would make such a batch fail.
8. `omni_conversation_marker.muted_until` is the mute of a conversation, one for all members.
9. Member erasure deletes all rows of the member (`DataSubjectSql.Erasure.cs:125`), retention ages all rows by `due_at` (`RetentionSql.cs:408`), and no export reads the table. The new rows hold ids only, so none of the three changes.
10. A customer conversation is a room of the client whose id is the conversation id (`OmnichannelModelMapper.cs:58`). 555 made `PushTarget` take a later target as one new case and one new branch.

## Tasks

1. Migration 0047: a nullable `conversation_id` on `notification_outbox` with a foreign key to `omni_conversation` that includes `organization_id`, the subject check widened to accept it, and a partial index (not unique, Finding 7) for the collapse test.
2. Two reasons, `CustomerMessage` = 7 and `ConversationAssigned` = 8. Both are for single customers only, never groups, and only for members that are active and not erased. SQL lives in `*Sql` classes with `organization_id` in every predicate.
3. **Customer message**, in the inbound transaction, one row per assignee as they are after `UpdateConversationAfterMessage`: only when this call created the row, it was appended, it is not `IsSelf`, its time is at most 1 hour old, and the conversation is not muted now. No row for a member who has one for this conversation that is pending or sending, or was sent within the last minute. Make 1 hour and 1 minute named constants in `Nx.Domain`. Run the collapse test in a statement that starts after the conversation row is locked.
4. **Assignment**, in the transaction that writes the assignees: one row for each member who was not an assignee before and is not the member who did it. Pass that member to both stores (required in `SetConversationAssigneesAsync`; a field of its own in `AutoAssignRequest`); distribution and escalation by the system have none. A mute does not hold this one back. A returning customer whose conversation is redistributed to the same agent alerts as an assignment; that is intended.
5. Claim and map `conversation_id`. `PushPayloadBuilder` sends for both reasons `v`, `kind` = `conversation`, `organization`, `conversation`, `reason`, title `Nx` and fixed text: vi "Khách hàng vừa gửi tin nhắn mới" / en "A customer sent a new message"; vi "Bạn được giao một cuộc trò chuyện với khách hàng" / en "A customer conversation was assigned to you". Add `conversation` to the allowed keys.
6. `PushTarget` gets the conversation case (parser and open branch), opening the customer conversation the way 555 opens a room, with its fallback to the list.
7. Say in `docs/deploy/push-providers.md` (Vietnamese) who is alerted and when, and add the two cases to the device checklist of 555. Add one rule to the omnichannel skill: a new statement that adds an assignee queues the push in the same transaction.

## Definition of done

The first eight are `Category=Integration` tests in `Nx.Application.Tests`, asserting exact member and conversation ids.

- [ ] A customer message in a conversation with two assignees queues one reason 7 row each, with `conversation_id` and no room; the replay of the same event adds none.
- [ ] No row (each case beside one that does queue, so the test fails without the change) for: an own-account echo, a group, a row prepended as older history, a message dated 61 minutes ago, an unassigned conversation, a muted one (an expired mute queues), a disabled and an erased assignee (the other assignee still gets one), and a resolved conversation whose assignees the message cleared under automatic routing.
- [ ] A second message adds no row while one is pending or sending, nor 30 seconds after it was sent, and adds one 2 minutes after.
- [ ] A manager who assigns A and himself queues reason 8 for A only; saving the same set again adds none; removing queues none.
- [ ] Distribution queues one row, escalation one for the added member only, a self-claim through the auto-assign store none, a group none; a muted conversation still queues the assignment.
- [ ] With a test trigger that refuses inserts into the outbox, neither the message nor the new assignees are stored.
- [ ] Both paths work as the `nx_runtime` login, and a second organization gets no row.
- [ ] `ClaimPushJobsAsync` returns the conversation id and the reason.
- [ ] Without Docker: the manual path passes the caller, and a claim passes the claimer, as the acting member (recording doubles).
- [ ] `Nx.FCM.Tests`: for both new reasons the data keys are exactly those of task 5, the texts are the fixed ones per locale, and title and body hold no id.
- [ ] `Nx.UI.Tests`: the conversation payload opens that conversation in the customer section on the compact layout; a missing or empty `conversation` gives no target.
- [ ] Each new test fails when its change is reverted.
- [ ] The PR says that integration tests and the schema snapshot ran only in CI, that no phone, Android or iOS head was tried, and that no real provider delivered a push.

## Constraints

- D17: the row and the payload hold ids and a reason. No customer name, phone, text or channel account.
- D15: nothing branches on `ChannelKind`. No packet, contract or wire golden changes; `WireProtocol.Version` stays 1. No compatibility code for an older `Nx.FCM`.
- The lock order and change-cursor rules of the omnichannel skill apply; the inbound and assignment locks stay as they are.
- The plausible wrong fix is to queue from the Application layer after the commit (`InboundMessageFanOut`, `ConversationEventPublisher`): a crash loses the push and a replay or history load repeats it.
- `SqlMigrationRunnerHistoryIntegrationTests`, `BaselineSchemaMigrationTests` and `Snapshots/schema-catalog.txt` are pinned to the migration set. Without Docker, take the snapshot text from the output of the failing CI job.
- `MentionPushPayloadTests` and `ProviderTests` in `Nx.FCM.Tests` assume every message carries all allowed keys; change them without weakening the exact-key assertion.
- Prompts running in parallel: 560 (a required password change; edits `AppShellViewModel*.cs` and `Nx.Host.Tests`) and 564 (unread count of customer conversations in `app/Nx.Shell` and `RoomList`). Keep the branch of task 6 small and, after a merge of `master`, keep both sides.

## Verification

`Nx.Application.Tests`, `Nx.Host.Tests`, `Nx.FCM.Tests`, `Nx.UI.Tests`, then `Nx.Architecture.Tests` as `AGENTS.md` says.

## Out of scope

Alerting a pool about unassigned conversations; group conversations; replacing or grouping notifications on the device; settings screens or per-member opt-out; desktop notifications; marking or removing a push once read elsewhere; a conversation beyond the loaded list (the sync limit of 200) is left to the list.
