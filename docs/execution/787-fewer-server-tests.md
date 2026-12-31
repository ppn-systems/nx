# 787 — Fewer and shorter tests: server tests

> **Type:** test
> **Scope:** tests
> **Depends on:** none. shared fixtures of the server tests are a later prompt. 753, 762, 764, 765, 772, 774, 775 and 778 to 784 are in flight and add or change tests: leave a class they touch until they are on master, or merge it carefully
> **Declared paths:**
> - `tests/server/**`
> - `.agents/skills/testing/SKILL.md`
> - `scripts/test-seconds.json` (only entries of removed classes, if a guard asks for it)

Read the `testing` and `csharp-conventions` skills, and the skill of each area whose tests you change, first.

The owner asked on 2026-12-31 to delete the tests that have no effect, because the test code keeps growing. A test has no effect when no realistic fault of the production code makes it fail, when a named other test fails for every fault it would catch, or when it guards something that no longer exists. Merging and sharing set-up count as much as deleting.

## Items (read at `d49a80e6`, about 2,262 lines)

A second reader defended every test; where they agreed only in part, **Condition** is binding. Line numbers and totals are estimates.

### Delete

- **server-1** (347 lines). Nx.Application.Tests RoomAccessLookupCountTests: whole class (5 tests, whole file)
  - Why: Same SetTyping operation, same IRoomAccessStore substitute and the same statuses as ChatReadPathGuardTests, which also covers sync, history and read states. The only extra is the exact count of one GetRoomActor lookup on refused calls. Caution: the clean-up of prompt 728 looked at this class and left it; if the lookup count on refusals matters, add that one assertion to ReadPath_UnknownRoom_ReturnsNotFound before deleting.
  - Kept by: ChatReadPathGuardTests: SetTyping_Member_LoadsRoomAndMembershipExactlyOnce, SyncRoom_Member_..., ReadPath_UnknownRoom_ReturnsNotFound, ReadPath_PrivateRoomNonMember_ReturnsNotFound, ReadPath_PublicRoomNonMember_ReturnsForbidden, ReadPath_InactiveCaller_...NeverLoadsTheRoom, ReadPath_CrossOrganizationRoom_ReturnsNotFound
  - **Condition:** Statuses, organization scoping and the one-lookup success path are covered by the kept tests. Only the exact lookup count on refused calls (one GetRoomActor, no GetRoom or GetRoomMember) would be lost: a guard that falls back to extra lookups when it refuses would go unseen. Move that assertion into ReadPath_UnknownRoom_ReturnsNotFound, ideally also into the non-member tests, then delete.
- **server-2** (130 lines). Nx.Host.Tests InboundEventProcessorTests: Process_CreatedWithContactChanged_PublishesTheContactLast, Process_RoutingThrows_StillPublishesAndReturnsCreated_AndNeverReleases, Process_PublishThrows_StillPublishesTheContact_AndReturnsCreated, Process_ContactPublishThrows_ReturnsCreated_AndEverythingElseWasPublished, Process_FanOutFailures_LogWarningsWithoutMessageTextNamesOrPhones, Process_FanOut_EveryPortCallCarriesTheCallersOrganization
  - Why: ProcessAsync only awaits _fanOut.PublishCommittedAsync with no try/catch around it, so failure isolation, order, log privacy and organization scoping all live in InboundMessageFanOut and are tested there with the same rows and assertions. The privacy and organization tests have identical named twins.
  - Kept by: Nx.Application.Tests InboundMessageFanOutTests: PublishCommitted_ContactChanged_PublishesTheContactLast, PublishCommitted_RoutingThrows_StillPublishesMessageAndSummary, PublishCommitted_PublishThrows_StillPublishesTheContact, PublishCommitted_ContactPublishThrows_DoesNotThrow_..., PublishCommitted_FailureLog_CarriesOrganizationConversationStageAndNoText, PublishCommitted_EveryPortCallCarriesTheCallersOrganization; and InboundEventProcessorTests.Process_Created_RunsMarkProcessed..._InOrder stays for the wiring
- **server-5** (67 lines). Nx.Host.Tests DataSubjectWorkerTests: ExpiredLease_IsReclaimed, FiveFailures_MarksFailed, NoSidecarWriter_LeavesRequestQueuedWithBackoff, Tick_ClaimsOneRequestPerOrganization
  - Why: The worker delegates claiming, leases, failure count and backoff to DataSubjectJobRunner; the runner tests make the same assertions under the same names. Topic is personal data, but identical tests are named.
  - Kept by: DataSubjectJobRunnerTests: ExpiredLease_IsReclaimed, FiveFailures_MarksFailed, NoWriter_LeavesRequestQueuedWithBackoff, Tick_ClaimsOneRequestPerOrganization; SidecarStoredObjectWriterTests.UnavailableWriter_NeverStoresOrPresigns; DataSubjectWorkerTests.FailingOrganization_DoesNotBlockTheNext stays for the loop
  - **Condition:** Lease, five-failures and no-writer are proven in the runner and writer tests. Keep Tick_ClaimsOneRequestPerOrganization: if the worker looped RunOnceAsync until an organization's queue was empty, one organization could hold up all others. Only this test sees that, with two requests in A of which one must stay Queued. The runner twin calls RunOnceAsync directly and the other worker tests queue one request per organization.
- **server-6** (28 lines). Nx.Application.Tests ChatSendPathIntegrationTests.AppendMessage_RejectedSend_DoesNotConsumeSeq
  - Why: Same SQL append path; the kept test covers every rejection and also asserts that no rows are left.
  - Kept by: ChatSendPathCharacterizationTests.AppendMessage_EveryRejection_LeavesNoRowsAndBurnsNoSeq
- **server-7** (97 lines). Nx.Application.Tests ChatReadVisibilityTests: SyncRooms_ExpiredPinnedMessage_IsHiddenAndAdvancingTheClockExpiresIt, SyncRooms_ClearedPinnedAndCounts_MatchPostgresRules, MarkRoomRead_RecomputesMentionCount_ExcludingExpiredAndClearedMentions, Counts_HiddenAndRecalledMessages_LeaveTheStoreDoubleAsTheyLeaveSql, and the helper SummaryAsync if then unused. Keep the SyncRoom_/GetRoomHistory_ service tests, GetRoomHistoryAround_*, the HostileStore backstop and the oversee-denied test
  - Why: These call InMemoryChatStore directly and run no production service code; the SQL rules they mirror are asserted on PostgreSQL with the same numbers.
  - Kept by: ChatReadVisibilityStoreIntegrationTests: SyncRooms_PinnedMessageExpired_ReturnsNoPinnedIdAndEmptyPreview, SyncRooms_PinnedBeforeClearedSeq_IsHiddenOnlyForThatMember, SyncRooms_UnreadAndAllMentionCounts_ExcludeExpiredAndClearedMessages, MarkRoomRead_RecomputesMentionCount_ExcludingExpiredAndClearedMentions; UnreadCountStoreIntegrationTests: HiddenMessages_LeaveTheListCounts_ForThatMemberOnly, HiddenMention_StaysOutAfterMarkRead, HiddenMention_StaysOutAfterARecall; MessageHiddenSyncStoreIntegrationTests.Hide_RecountsTheMentions_AndAClearLeavesTheHiddenOnesOut
- **server-8** (80 lines). Nx.Application.Tests ChatSearchServiceTests: Search_NfdInput_MatchesNfcBody, Search_Prefix_FindsPartialWord_AndFoldsAccents, Search_KeysetCursor_PagesNewestFirstWithoutDuplicates, SearchAllRooms_ReturnsOnlyRoomsWhereCallerIsMember. Keep the OrganizationB, NonMember and over-200-characters tests
  - Why: Matching, folding and paging are done by the store; on the double they test the double's own search. Before deleting, the executor must check in the service whether it normalises the query to NFC itself and passes the cursor through: if so, keep the NFD test, or one short cursor pass-through test. The membership test has a same-name SQL twin.
  - Kept by: ChatSearchStoreIntegrationTests: Search_NfdInput_MatchesNfcBody, Search_Prefix_FindsPartialWord, Search_DStroke_MatchesD, Search_KeysetPaging_ReturnsEveryRowOnce_NoDuplicatesOrGaps, SearchAllRooms_ReturnsOnlyRoomsWhereCallerIsMember
  - **Condition:** Matching, folding, NFD and membership cases can go. Keep Search_KeysetCursor_..., or a short pass-through test for both scopes: the service passes `before` in two separate branches (one room, all rooms) and this is the only service-level test with a cursor. If a branch dropped it, search would repeat page one forever; the SQL paging tests call the store directly and would stay green.
- **server-9** (83 lines). Nx.Application.Tests SessionResumeReadBatchTests: Snapshot_OtherOrganization_ReturnsNull_AndNeverLeaksRows, Snapshot_MemberStatusAndOrganizationStatus_AreReturnedVerbatim, PermissionInputs_NoAssignments_EmptyCatalog, PermissionInputs_WithAssignments_CatalogIsWholeOrganizationCatalogOrderedByPriorityDescSlug. Keep Resume_*, SignIn_* and Compose_*
  - Why: The four call the identity double only; no fault in the SQL store or a service makes them fail. The isolation case has an SQL twin with the same assertion.
  - Kept by: SessionResumeRoundTripIntegrationTests: ResumeSnapshot_SessionOfAnotherOrganization_ReturnsNull, ResumeSnapshot_ReadPhase_UsesFewerTurnsThanTheFiveOldCalls (compares the whole records), PermissionInputs_MemberWithoutAssignments_ReturnsEmptyCatalog, PermissionInputs_OneSession_FewerTurnsThanTwoOldCalls
- **server-10** (95 lines). Nx.Application.Tests RoomInvitationServiceTests: Accept_AddsMembership_JoinsRoomGroup_PublishesJoinedAndUpdatedToBothParties, Decline_DoesNotAddMembership_NoJoinEffects_PublishesUpdatedToBothParties, Respond_TwiceOrByAnotherMember_ReturnsNotFound, Respond_EmptyInvitationId_ReturnsInvalid, Respond_DisabledCaller_ReturnsForbidden, Accept_RoomWithoutNewMemberHistory_ClearsHistoryUpToLastSeq. Keep all Send_* tests
  - Why: The accept and decline path has its own service class test with the same statuses and a stricter publish order, and its store effects are proven on PostgreSQL.
  - Kept by: RoomInvitationAcceptServiceTests: Accept_Accepted_ReturnsOk_JoinsGroupOnce_PublishesJoined_ThenUpdatedToCallerThenInviter, Decline_UsesRespondRoomInvitationAsync_..., Accept_StoreNotFound..., Accept_EmptyInvitationId_ReturnsInvalid_NoStoreCall, Accept_DisabledCaller_ReturnsForbidden_NoStoreCall; RoomInvitationAcceptIntegrationTests: Accept_Success_..., Accept_AlreadyAcceptedOrRejectedInvitation_ReturnsNotFound, Accept_ByAnotherInvitee_...; ContactRelationshipLifecycleTests.DisabledCaller_AnyOperation; NewMemberHistoryIntegrationTests.NewMember_SyncsEarlierMessagesOnlyWhenTheRoomAllowsIt
  - **Condition:** Accept, invalid, disabled, answered twice, other member and history are covered. Keep Decline_DoesNotAddMembership_..., or first make ScriptedInvitationStore record its arguments: its RespondRoomInvitationAsync ignores accept, invitee and invitation id. A service passing accept: true on a decline would add the member to the room and pass every kept test.
- **server-11** (50 lines). Nx.Application.Tests RoomInvitationCreateStoreTests.cs: subclass InMemoryRoomInvitationCreateStoreTests; then fold the abstract contract into PostgresRoomInvitationCreateStoreTests
  - Why: The same 4 contract tests run on SQL. The in-memory run can only fail for a fault in the double. This is a deliberate parity contract, so dropping it accepts that the double may drift from the SQL.
  - Kept by: PostgresRoomInvitationCreateStoreTests (the same 4 tests)
- **server-12** (173 lines). Nx.Application.Tests InMemoryInboundContactNameTests: whole class (7 tests)
  - Why: Its only subject is the store double and each test has a twin of the same or stronger assertion on PostgreSQL. DECISION NEEDED: prompt 728 kept this class on purpose to hold the double in step with the SQL. Delete only if that decision is reversed.
  - Kept by: PostgresInboundContactNameIntegrationTests: MergedContactWithTwoRealNames_..., MergedIntoANamedContact_..., MergedIntoAContactNamedByItsThreadId_..., MergedContactWithoutAnyName_..., ContactWithOneIdentity_..., OwnMessage_..., NameTypedByAnAgent_Wins_..., ClearedTypedName_..., Group_FollowsItsTitle_...
  - **Condition:** No production fault fails it and SQL twins exist. But prompt 728 kept it on purpose to keep the double in step with the SQL, so the pull request must reverse that decision explicitly. First add to the SQL test the one missing step: an identity going from a thread id to a real name while the merged contact already has a name.
- **server-13** (40 lines). Nx.Application.Tests InMemoryOmnichannelStoreMediaTests: whole class (1 theory, 2 rows)
  - Why: Only InMemoryOmnichannelStore is exercised, so no fault in production code can make it fail. Note: OmnichannelMediaHoldIntegrationTests shows the no-op for processed and rewritten events, but I found no SQL test that ReleaseMedia/CompleteMedia refuse a dead-lettered event; the better change is to add that row there when this class goes.
  - Kept by: None for the dead-letter case; OmnichannelMediaHoldIntegrationTests covers the neighbouring cases
  - **Condition:** It tests only the double, but its dead-letter rule has no SQL twin: OmnichannelMediaHoldIntegrationTests covers processed, rewritten and other organization only. CompleteMedia and ReleaseMedia both filter on dead_lettered_at IS NULL; dropping that filter would let a late media result rewrite a dead-lettered event, unseen. Add the Complete and Release dead-letter case to the SQL test first, then delete.
- **server-14** (24 lines). Nx.Application.Tests MemberAccountPushInvalidationBatchTests.InMemoryRegistry_BatchInvalidation_IsOrganizationScopedAndEmptyIsNoOp
  - Why: Tests the push device double only. The SQL twin asserts the same scoping between two organizations, that unlisted sessions stay active, and that an empty list changes 0 rows.
  - Kept by: PostgresPushDeliveryStoreIntegrationTests.InvalidateDevicesForSessions_TouchesOnlyListedSessionsOfThatOrganization
- **server-15** (24 lines). Nx.Host.Tests InboundPayloadRedactorTests.InMemoryStore_WithFakeClock_RedactsOnlyOldProcessedPayloads
  - Why: The cutoff rule it checks is the double's; the SQL rule is proven case by case on PostgreSQL. The other tests of the class keep the redactor's own loop.
  - Kept by: OmnichannelInboundPayloadRedactionIntegrationTests: ProcessedBeforeCutoff_..., ProcessedAfterCutoff_PayloadKept, UnprocessedAndDeadLettered_..., Redaction_IsIdempotent, OtherOrganization_IsNotTouched
- **server-17** (95 lines). Nx.Application.Tests RoutingServiceTests: RoundRobin_AwayAndLockedAgentsAreSkipped, OnlineOnly_NobodyOnline_StaysQueuedUntilSomeoneComesOnline, PreferOnline_UsesOnlineAgentsAndFallsBackToOffline, RoundRobin_Weights321_GiveThreeTwoOneOverSixPicks, LoadBalanced_PicksTheAgentWithTheLowestOpenLoad, ReturningCustomer_LockedPreviousAgentIsNotKept
  - Why: RouteConversation and DrainQueue share RouteInPassAsync, so selection, eligibility and stickiness are one path; the sweep tests assert the same outcomes with an exact order. Keep ManualMode_NeverAutoAssigns_AndAssignedConversationsAreNotRerouted: it is the only cover of RouteConversation's own mode and assigned check.
  - Kept by: RoutingSweepCharacterizationTests: RoundRobin_AwayLockedAndDisabledAgents_AreSkipped, OnlineOnly_NobodyOnline_AssignsNothing_..., PreferOnline_OnlineAgentFirst_..., RoundRobin_Weights321_DrainOfSix_..., LoadBalanced_SeededLoads_..., Sticky_LockedDisabledOrNonPoolPreviousAgent_IsNotKept
- **server-18** (110 lines). Nx.Application.Tests RoutingServiceTests: LoadBalanced_IgnoresAnsweredConversations, LoadBalanced_AgentLoadDropsWhenAnswered, ListAvailability_ReportsUnrepliedWithoutAnsweredConversations, UnrepliedCap_WaitingGroups_DoNotKeepACustomerAway, LoadBalanced_WaitingGroups_WeighLessThanOneWaitingCustomer, ListAvailability_WaitingGroups_AreNotUnreplied, RoundRobin_IgnoresAnswerState_ForOrdering; and the helpers SeedGroup/SeedAnswered if then unused
  - Why: What counts as load is computed by the store; on the double these test InMemoryRoutingStore's own count. The SQL count is proven on PostgreSQL. Keep MaxUnreplied_SkipsFullAgents_ButAReturningCustomer..., ResetCycle_..., SelfClaim_*, Visibility_*, the other-organization and permission tests.
  - Kept by: AgentLoadIntegrationTests: GetLoads_AnsweredOpenConversations_NeverAccumulate, LoadBalancedPick_AfterTheAgentAnswers_TheyBecomeTheLeastLoadedAgain, MaxUnrepliedCap_WaitingGroups_DoNotKeepACustomerAway, LoadBalancedPick_WaitingGroups_WeighLessThanOneWaitingCustomer, GetLoads_WaitingGroups_DoNotCount_AndAnAgentWithOnlyGroupsKeepsARow, RoundRobinPick_IgnoresLoad; RoutingSweepCharacterizationTests.ListAvailability_UnionOfCallerPoolsAndStatuses_...
- **server-19** (72 lines). Nx.Application.Tests ChannelFriendRequestServiceTests: CompleteUndo_ExpiredBranchRequiresAFailedRow, Undo_DoesNotRefundTheDailyCap, Undo_DoesNotClearTheCooldown, Undo_DoesNotConsumeTheLookupOrSendCap. Also drop the unused theory parameter named unused of BlockedAccount_*
  - Why: Caps, cooldown and undo completion are decided inside the store; here the double answers. The SQL tests assert the same outcomes, including DailyCapReached and CooldownActive after a withdrawal. The mapping of these results to refusals stays covered by the Find daily-cap and Send same-contact service tests.
  - Kept by: ChannelFriendRequestStoreIntegrationTests: CompleteUndo_NonFailedRowWithExpiredErrorCode_DoesNotWithdraw, CompleteUndo_UndoRowExpiredWhileInFlight_StillWithdrawsTheSendRow, CountInWindow_AfterWithdrawal_StillCountsTheSendRow, TryReserveUndo_OnASentRow_InsertsAPendingUndoRow_AndLeavesCapCountsUnchanged
  - **Condition:** CompleteUndo_..., Undo_DoesNotRefundTheDailyCap and Undo_DoesNotClearTheCooldown can go. Keep Undo_DoesNotConsumeTheLookupOrSendCap (12 lines): only it calls StartUndoAsync with the cap already reached. A cap check added in the service would refuse to withdraw a friend request, and the SQL test does not go through the service.
- **server-20** (44 lines). Nx.Application.Tests GroupParticipantsServiceTests: Group_ListsDistinctSendersWithLatestName_NewestFirst, RenamedSender_AppearsOnceWithTheNewName, AnonymisedSender_IsNotListed. Keep OwnEchoAndOutboundAndNotes_AreNotListed (SQL covers the own echo only), MoreThanMax, ExactlyMax and Reply_Carries...; Reply_Carries... should also assert the mapped participants
  - Why: Distinct senders, latest name and anonymised rows are selected by the store. The SQL tests assert the same list, and for the anonymised sender a stronger case after a real anonymise batch.
  - Kept by: PostgresGroupParticipantStoreIntegrationTests: Lists_DistinctLatestNames_ForAGroupOnly, AnonymiseBatch_RemovesTheSenderFromTheList
- **server-21** (17 lines). Nx.Application.Tests MessageMutationSqlParityTests: ApplyMessageRecall_ErasesBodyAndStampsRecall, ApplyMessageEdit_StampsEdit. Keep the FOR UPDATE, no-guard and MessageKind tests
  - Why: They look for fragments in the text of an SQL constant; the integration tests run the statement and read back body IS NULL, recalled_at, recalled_by and edited_at.
  - Kept by: MessageMutationStoreIntegrationTests: RecallMessage_Success_NullsBodyClearsAttachmentPinMentionsAndPendingOutbox, EditMessage_Success_AllocatesExactlyOneSeqAndSetsModSeqAndEditedAt
- **server-22** (32 lines). Nx.Application.Tests OmnichannelServiceTests.Construction_NullRoutingDependencies_Throw and StorageAndManagementTests.MediaAccess_NullRoutingStore_Throws
  - Why: They assert ArgumentNullException guards of constructors that only the DI container and the test composers call, with non-nullable parameters; no realistic production fault reaches them.
  - Kept by: None needed; the nullable compiler checks and the host start-up tests cover the wiring
- **server-24** (14 lines). Nx.Application.Tests RoomActorGuardTests.RequireRoomMember_NonMemberOfPrivateChannel_StillReturnsResolveNonMemberStatus
  - Why: Same guard, same private room and non-member, same NotFound status, asserted for each read operation.
  - Kept by: ChatReadPathGuardTests.ReadPath_PrivateRoomNonMember_ReturnsNotFound

### Drop rows

- **server-23** (32 lines). Nx.Application.Tests OmnichannelMessageActionServiceTests: ReactMessage_EachOfSixKinds_QueuesOneReactionJobWithThatKind (6 rows, delete or keep one), and fold Recall_WithoutHandlePermission_IsForbidden_AndQueuesNothing into EveryAction_WithoutHandlePermission_IsForbidden, which must then really call Recall as well as React
  - Why: The kind is copied to the job without a branch, so all six rows take the same path; the React test covers Heart, Like and the refused values None and 99. The permission case is moved, not dropped.
  - Kept by: OmnichannelMessageActionServiceTests: React_QueuesJob_ForInboundAndOutbound_..., EveryAction_WithoutHandlePermission_IsForbidden (extended with Recall)
  - **Condition:** The middle rows are redundant. Keep the last defined kind (Angry): the service uses Enum.IsDefined today, but if that became a range check with an off-by-one upper bound, Like, Heart, None and 99 would all still pass. The merged permission test must also call Recall with the read-only context (OmnichannelConversationRead), not only an empty one, and assert no job and no command.

### Merge

- **server-3** (55 lines). Nx.Host.Tests InboundEventProcessorIngestTests: Process_TransientFailure_NeverCallsTheFanOut and Process_DeadLetter_NeverCallsTheFanOut (with the fixture only they use) into Process_TransientApplyFailure_... and Process_UnparseablePayload_... of the same class, as one assertion each
  - Why: Same arrangement and same path; each differs only by the assertion that the fan-out was not called.
  - Kept by: The two receiving tests, with the added assertion
- **server-4** (20 lines). Nx.Application.Tests InboundMessageFanOutTests: delete Appended_StillRoutesAndPublishesSummary; move the assertion of NothingCleared_TellsNobodyThatItLeft into PublishCommitted_RunsRouteThenReadsThenPublishes_InOrder...
  - Why: Both run the ordinary committed path that the in-order test already runs and asserts more strictly.
  - Kept by: InboundMessageFanOutTests.PublishCommitted_RunsRouteThenReadsThenPublishes_InOrder...
- **server-16** (38 lines). Nx.Host.Tests RoomTimelinePushOrderCharacterizationTests (whole file) into RoomTimelineDispatchTests.SameRoom_GatedFirstItem_DeliversAllItemsInEnqueueOrder
  - Why: Both assert enqueue order for one room. The only extra is that a lower sequence enqueued later is not re-sorted: enqueue one out-of-order pair in the kept test.
  - Kept by: RoomTimelineDispatchTests.SameRoom_GatedFirstItem_DeliversAllItemsInEnqueueOrder with an out-of-order pair
- **server-26** (450 lines). Nx.Host.Tests ChatHandlerUnauthorizedReplyTests (19 tests) and IdentityHandlerUnauthorizedReplyTests (24 tests): one theory with a row for each handler and a shared runner. Keep every handler as a row and keep HandleProvisionMember_AuthenticatedInvalidPacket_RepliesInvalidWithoutCallingService as its own test
  - Why: All methods do the same: anonymous connection, call the handler, expect Unauthorized and no service call; RunAsync and AssertNoServiceCalls are copied in both files. Permission topic, so merged and never deleted.
  - Kept by: The merged theory, with the same 43 cases less the one kept apart
  - **Condition:** Merging is fine, but each row must keep its own payload assertions: echoed room or peer id, empty ids, zero counts, AllowStrangerMessages = true, hasProfile = true. A shared runner that checks only Unauthorized and no service call would miss a refusal reply that echoes the wrong id or wrong default. The saving is therefore likely below 450 lines.
- **server-32** (45 lines). Nx.Application.Tests ContactDomainPolicyTests (9 small tests into 2 theories) and RoutingEligibilityTests (5 IsStalled and 4 ApplyPresence tests into 2 theories)
  - Why: One-line pure-function cases that differ only in input and expected value; every case stays as a row.
  - Kept by: The same cases as theory rows

## Method

1. For each item open the test and the one that keeps the protection. If you find a realistic fault that only the removed test catches, keep it and say so in the PR in one line.
2. Move an assertion that an item says to move in the same commit as the removal, and first.
3. For ten items of your choice that delete on the ground of another test, break the production line once, see the kept test fail, and restore it. Name them in the PR.
4. One commit per kind (delete, rows, merge, shared set-up), so that a reader can follow.
5. While you read, more tests of the same kinds may turn up beside the listed ones. Take them when the same proof can be given, and list them in the PR.

## Constraints

- No production file changes. No test is skipped, loosened or renamed without need.
- Tests on tenant isolation, permissions, personal data, key pinning, wire format, migrations, data loss, money, or a bug fixed in the past stay, unless the item names an identical one.
- A shared helper is shorter than what it replaces. A name says what is special in a test, not what is usual.
- `testing/SKILL.md` gets one short section, "Keep the suite small", within the limits of the `agent-instructions` skill: before adding a test, name the fault it catches and look for the test that already fails for it; branches are tested at the lowest layer, a facade or handler gets one test per wiring; rows that take the same branch are one row; extend a test before copying its set-up; no test of a double, a constant or its own set-up.

## Definition of done

- [ ] Every item is done, or listed as kept with the fault it catches
- [ ] The PR gives lines and number of tests before and after for each project, and the time of the runs
- [ ] The ten breaks of step 3 are listed with the test that failed
- [ ] Every command below exits `0`

## Verification

Build and test `tests/server/Nx.Application.Tests` and `tests/server/Nx.Host.Tests`, and `tests/architecture/Nx.Architecture.Tests`.

## Out of scope

- Production code, CI, and which tests a pull request runs (790).
