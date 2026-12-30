# 728 — Remove tests that prove nothing

> **Type:** test
> **Scope:** `tests/`, one dead forwarder in `satellites/Nx.Connector.Zalo`
> **Depends on:** none. In parallel: 715, 722, 724 and 729, which change none of the files below. 727 declares `DbBackupDeploymentWiringTests.cs`, `DeployHardeningTests.cs` and `OptionalFeatureDeploymentTests.cs` too: the one merged second merges `origin/master`, and the three tests listed here stay deleted.
> **Declared paths:**
> - `tests/app/Nx.UI.Tests/Composer/ComposerLimitsTests.cs`, `tests/app/Nx.UI.Tests/Composer/QuickReplyInsertionHeadlessTests.cs`
> - `tests/app/Nx.UI.Tests/LocalStore/LocalStoreSkipUnchangedMembersLabelsTests.cs`, `tests/app/Nx.UI.Tests/LocalStore/LocalWorkspaceStoreTests.cs`
> - `tests/app/Nx.UI.Tests/Omnichannel/`: `ChannelRoomStoreTests.cs`, `CustomerPipelineViewModelTests.cs`, `OmnichannelContactWiringTests.cs`, `OmnichannelSupportStatusRemovedTests.cs`, `TagSessionServiceTests.cs`
> - `tests/app/Nx.UI.Tests/Platform/PushRegistrationCoordinatorTests.cs`
> - `tests/app/Nx.UI.Tests/Rooms/`: `DetailsPaneWidthsTests.cs`, `MuteConversationModalViewModelTests.cs`, `RoomInChatSearchViewModelTests.cs`, `RoomSharingBlockedViewModelTests.cs`
> - `tests/app/Nx.UI.Tests/Storage/FileScopeKeyStoreTests.cs`, `tests/app/Nx.UI.Tests/Timeline/ChannelRecallDialogViewModelTests.cs`
> - `tests/app/Nx.UI.Tests/Workspace/IncomingNotificationPolicyTests.cs`, `tests/app/Nx.UI.Tests/Workspace/WorkspacePreferencesTests.cs`
> - `tests/architecture/Nx.Architecture.Tests/`: `DbBackupDeploymentWiringTests.cs`, `DeployHardeningTests.cs`, `GroupOutboundPolicyParityTests.cs`, `NoLineBudgetTests.cs`, `OptionalFeatureDeploymentTests.cs`
> - `tests/contracts/Nx.Contracts.Tests/`: `ChannelFriendRequestContractTests.cs`, `ChannelMentionContractTests.cs`, `RoomNotifyLevelContractTests.cs`
> - `tests/satellites/Nx.Connector.Messenger.Tests/`: `MessengerConnectorOptionsTests.cs`, `MessengerLogExceptionTests.cs`, `MessengerOutboundDeliveryContractTests.cs`, `MessengerOutboundPartsTests.cs`, `MessengerOutboundPumpTests.cs` (delete), `MessengerOutboundSenderTests.cs`
> - `tests/satellites/Nx.Connector.Zalo.Tests/`: `ZaloBackfillPolicyTests.cs`, `ZaloContentClassifierTests.cs`, `ZaloFriendCommandTests.cs`, `ZaloMediaSnifferSelectionTests.cs`, `ZaloMentionMapTests.cs`, `ZaloMessageActionTests.cs`, `ZaloOutboundDeliveryContractTests.cs`, `ZaloOutboundPartsTests.cs`, `ZaloOutboundRecoveryTests.cs`, `ZaloOutboundSenderTests.cs`, `ZaloReactionMapTests.cs`
> - `tests/satellites/Nx.FCM.Tests/PushOutcomeBatchingTests.cs`, `tests/satellites/Nx.FCM.Tests/PushWorkerResilienceTests.cs`
> - `tests/satellites/Nx.Satellites.Media.Tests/MediaSnifferTests.cs`, `tests/satellites/Nx.Satellites.TestDoubles/OutboundDeliveryContractTests.cs`
> - `satellites/Nx.Connector.Zalo/Outbound/ZaloOutboundSender.cs` (only the forwarder `ProviderFileName`)
> - `tests/server/Nx.Application.Tests/`: `AccountAccessPolicyTests.cs`, `ChatReadVisibilityTests.cs`, `FriendRequestTransitionsTests.cs`, `InboundMessageFanOutTests.cs`, `InputCapsServiceTests.cs`, `MemberTargetAuthorityGuardTests.cs`, `MessageMutationPolicyTests.cs`, `RoomAccessLookupCountTests.cs`, `RoomInvitationAcceptServiceTests.cs`, `RoomInvitationTransitionsTests.cs`, `RoomLifecycleCharacterizationTests.cs`, `RoomPresenceServiceTests.cs`, `RoutingSettingsRulesTests.cs`, `SessionResumeReadBatchTests.cs`, `SidecarStoredObjectInspectorTests.cs`, `SignInHardeningServiceTests.cs`
> - `tests/server/Nx.Host.Tests/`: `HostOptionsIdentityKeyTests.cs`, `InboundEventApplierTests.cs`, `InboundEventProcessorTests.cs`, `InboundRetryPolicyTests.cs`, `MessengerInboundMediaTests.cs`, `NotificationListenerErrorObserverTests.cs`, `OmnichannelEventRelayMarkerTests.cs`, `OmnichannelFriendRequestHandlerTests.cs`, `OmnichannelInboundMediaTests.cs`, `OmnichannelInboundWorkerIsolationTests.cs`, `OmnichannelWebSocketIntegrationTests.cs`, `PrivacyNoticeWebSocketIntegrationTests.cs`, `ResumeAdmissionSizingTests.cs`
> - `tests/server/Nx.Host.Tests/Realtime/`: `ChatRealtimeNotifierTests.cs`, `RealtimeFailureLoggingTests.cs`, `RealtimePublisherFacadeTests.cs`
> - `tests/socket/Nx.Socket.Sessions.Tests/`: `ReconnectBackoffTests.cs`, `ReconnectStormModelTests.cs`, `SessionLifecycleReconnectCharacterizationTests.cs`
> - `tests/socket/Nx.Socket.Tests/`: `PushDeviceSocketClientTests.cs` (delete), `SocketSessionAgentAvailabilityTests.cs`, `SocketSessionChannelFriendTests.cs`, `SocketSessionChatMessageActionTests.cs`, `SocketSessionInboxTests.cs`, `SocketSessionOmnichannelAccountTests.cs` (delete), `SocketSessionQuickReplyTests.cs`, `SocketSessionReactMessageTests.cs`, `SocketSessionTagsTests.cs`
> - `tests/wasm/Nx.Web.Tests/`: `ChannelAccountsScreenTests.cs`, `ChannelManagerPickerTests.cs`, `CspGuardTests.cs`, `CustomerBookPageTests.cs`, `DialogBehaviorTests.cs`, `LoadSequenceTests.cs`, `OrganizationSettingsScreenTests.cs`, `OrganizationUnitsScreenTests.cs`, `ServiceWorkerTests.cs`

## Context

The owner wants the tests cleaned up: pointless ones deleted, the rest faster. This prompt deletes tests whose mistake another test already catches, or that no production mistake can fail. Its gain is less code to read and maintain, not CI time: about 188 test cases of a suite with more than 11,000 test methods. Expect seconds, mostly from six PostgreSQL tests, four headless renders and one loop of 50 key races. The CI time is the work of the other prompts of this series.

## Findings

Verified on `master` at `ebde0f2c`, by reading most of the listed tests beside their covers, and by a trial with every deletion below: the 13 test projects of `Verification` built without a warning and passed, and `--list-tests` fell by exactly the number in each heading. Integration tests were not run, and no production rule but that of task 5 was broken on purpose; tasks 2 and 3 are yours.

- Every deletion below falls under one of: **same** (another test makes the same call with the same or stricter assertion), **fixed** (a golden file or a full decision table holds the same value), **empty** (null object, constant, null guard the compiler already enforces, or the test's own expression or fake).
- Leftovers that a search finds: `NewRoom`, `NewTicket`, `NoDeviceJobs`, `VideoUrl`, `s_pdf`, `s_allowedConnectSources`, `RevisionPattern`, `Build` in `ChannelMentionContractTests`, `SeedCrowdAsync` in `RoomLifecycleCharacterizationTests`, and `Save` in `QuickReplyInsertionHeadlessTests`. The build does **not** name `SeedCrowdAsync`, a public member of a nested class. IDE0051, IDE0052, CA1823 and IDE0005 are errors and name the rest, but IDE0005 only the first line of each block of usings, and a project that does not compile hides its own: build again until it is clean.
- `NotNow_OffersTheReminderOfTheCareCard_ThirtyDaysAhead` (in `CustomerPipelineViewModelTests.cs`, part of the class `CustomerListViewModelTests`) has a hole. In `CustomerCloseDealViewModel.WriteAsync`, `_asked = null` must come before `_closed(closed)`; otherwise `OnDeal` takes the member's own answer for a colleague's change, closes the dialog and tells `CareStale`. `IsReminding` and `TaskForm.IsOpen` are still true then, so the test passes on that bug. With both assertions of task 5 it fails on it (tried).

## Deletions

The first column names the class; its file has the same name unless the row says otherwise, and is in `Declared paths`. "Cover" is in the same class unless another one is named. Where rows are named, only those rows go.

### `tests/app/Nx.UI.Tests` (33 cases)

| Class | Delete | Cover |
|:--|:--|:--|
| RoomInChatSearchViewModelTests | `Execute_WithNoActiveRoom_DoesNotSearch` | `Execute_WithoutActiveRoom_DoesNothing` |
| RoomSharingBlockedViewModelTests | `CanToggle_DirectRoomWithoutManageRights_IsEnabled` | `CanToggle_DirectRoomMember_IsTrueRegardlessOfRoles` (false, false) |
| | `CanToggle_PlainMember_IsFalse`, `CanToggle_ModeratorNotOrganizationAdmin_IsTrue` | `CanToggle_GroupRoom_FollowsManageRights`, both rows |
| TagSessionServiceTests | `LoadLabels_WithoutRead_NeverCallsSocket` | `OmnichannelTagsWiringTests.LoadLabels_WithoutRead_NeverCallsServer` |
| | `UpsertLabel_UsesLivePermissions_NotACachedCopy` | `UpsertLabel_GatesAreCheckedInOrder_AssignThenName_ThenHandleForRoomChanges` |
| | `RaiseLabelsChanged_NoSubscriber_DoesNotThrow` | nullable event, an error for the compiler; `RaiseLabelsChanged_WithSubscriber_RaisesOnceWithCatalogAndRoomIds` |
| ChannelRoomStoreTests | `RaiseRoomChanged_NoSubscriber_DoesNotThrow` | the same; `RaiseRoomChanged_WithSubscriber_RaisesOnTheCallingThread` |
| OmnichannelContactWiringTests | `ContactChangedPush_UpdatesTitleAndPhoneOfMatchingRooms` | `ChannelContactAndAccountBehaviourTests.ContactPush_UpdatesEveryMatchingRoom_PersistsAndRaisesOncePerRoom_BlankNameKeepsTitle` |
| | `UpdateCustomerInfo_EmptyNameOrNoHandle_NeverCallsServer` | `ChannelContactAndAccountBehaviourTests.UpdateCustomerInfo_GatesAreCheckedInOrder_ForbiddenThenInvalidThenNotFound` |
| OmnichannelSupportStatusRemovedTests | `FormerlyPendingAndResolvedConversations_StillAppearAndAreSelectable` | `OmnichannelDetailsAndToolbarTests.OmnichannelConversationChanged_NewRoom_AppearsInOmnichannelSection` |
| DetailsPaneWidthsTests | `Resolve_WideHost_ReturnsPanelForEverySubPane` | `Resolve_ExactlyAtThreshold_IsWide`, **after** you move `Assert.Equal(400, …)` into it |
| MuteConversationModalViewModelTests | `SelectOption_StoresIndex` | `Confirm_FourHours_SendsNowPlusFourHours` |
| IncomingNotificationPolicyTests | `ShouldNotify_PublicChannelDefaultLevel_PlainMessage_IsFalse`, `ShouldNotify_NoneLevel_AtAll_IsFalse`, `ShouldNotify_NoneLevel_DirectMention_IsTrue` | `ShouldNotify_MatchesServerParityMatrix` |
| | `ShouldNotify_MutedOmnichannelRoom_Forever_False` | `ShouldNotify_OmnichannelRoom_ForTheCustomerAndForANote_NotForAReply` |
| LocalStoreSkipUnchangedMembersLabelsTests | `ReplaceMembers_DuplicateIds_{Sqlite,Memory}_LastOccurrenceWinsAndSortsAtItsPosition`, `ReplaceLabels_DuplicateIds_{Sqlite,Memory}_LastOccurrenceWinsAndSortsAtItsPosition` (4) | `LocalStoreDuplicateIdParityTests.ReplaceMembers_BothStores_KeepLastOccurrence_AndAreDeterministic` and `ReplaceLabels_…`, row `s_aba`. Keep the two `…_ThenRepeat_WritesNothing` tests |
| LocalWorkspaceStoreTests | `ApplyRoomSyncAsync_Replace_DropsPreviousRows` | `LocalStoreRoomSyncTransactionTests.ApplyRoomSync_Replace_DropsPreviousRowsAndSetsCursor` |
| FileScopeKeyStoreTests | `AbsentKey_RaceIsDeterministic_Repeated` (a loop of 50) | `AbsentKey_BothCreatorsSeeAbsent_ThenRace_AgreeOnOneKey`, `AbsentKey_LoserWaitsForLock_ThenReadsWinnersKey` |
| | `Characterize_FirstCallCreates32ByteKey_SecondCallReturnsSame` | `LocalStoreEncryptionTests.FileScopeKeyStore_ReturnsSameKeyAcrossInstances_AndFileIsOwnerOnly` |
| ChannelRecallDialogViewModelTests | `Notice_ForCurrentMessage_StillShown` | `Command_Completes_BeforeConfirmationArrives` |
| ComposerLimitsTests | `TheTextLimitNotice_NamesTheLimit_InBothLanguages` (2 rows) | `ComposerTextLimitHeadlessTests.Zalo_KeepsTheGeneralLimit` and its 2000 case; `LocalizationResxTests.StringsResx_VietnameseAndEnglish_HaveExactKeyAndPlaceholderParity` |
| WorkspacePreferencesTests | `Defaults_MatchTheFieldDefaultsOfTheFacade` | empty: `WorkspaceFactory.Create` overwrites them at once; `From_CopiesTheSevenFlags` |
| PushRegistrationCoordinatorTests | `NullPushTokenSource_NeverYieldsAToken` | empty: a null object returns null |
| QuickReplyInsertionHeadlessTests | `Pictures_ShowTheListTheEditorAndTheStoppedSend` (4 rows) | `QuickReplyExpansionTests.SendWithAPlaceholder_IsStopped_AndWorksOnceCorrected`; the rest only writes pictures when `NX_TEST_PICTURES` is set. Do not touch `ViewPictures` |

### `tests/server/Nx.Application.Tests` (38 cases)

| Class | Delete | Cover |
|:--|:--|:--|
| FriendRequestTransitionsTests | `AutoAccept_TargetsAccepted` | `Decide_RecipientAccepts_Pending_Allowed` |
| | `Decide_Disallowed_KeepsCurrentStatus` | `Decide_FullTable_MatchesExpected` |
| RoomInvitationTransitionsTests | `Decide_DeclineByInvitee_Rejected`, `CancelledStatus_IsTerminal_NoActionReaches` | `Decide_FullTable_MatchesExpected` |
| MessageMutationPolicyTests | `DecideEdit_NotAuthorBeatsNotEditable`, `DecideEdit_ExpiresAtEqualToNow_IsNotEditable`, `DecideEdit_SameBody_IsNoOp`, `DecideEdit_NeverReturnsWindowExpiredOrModeratorRemoval` | `DecideEdit_FullTable_MatchesExpected` |
| | `DecideRecall_SystemMessage_IsNotEditableEvenForModerator`, `DecideRecall_AlreadyRecalled_IsNoOpEvenWithoutPermission`, `DecideRecall_AuthorAtExactWindow_IsAllowed`, `DecideRecall_AuthorPastWindowWithOnlyOwnRight_IsWindowExpired`, `DecideRecall_AuthorPastWindowWithRemoveOthers_IsAllowedWithoutModeratorRemoval`, `DecideRecall_AuthorWithoutAnyRight_IsNotAuthor`, `DecideRecall_ModeratorOnOthersMessage_IsAllowedWithModeratorRemoval`, `DecideRecall_OtherWithoutRemoveOthers_IsNotAuthor` | `DecideRecall_FullTable_MatchesExpected` |
| AccountAccessPolicyTests | `EvaluateSignIn_SuspendedOrganizationWinsOverDisabledMember_ReturnsOrganizationSuspended` | `EvaluateSignIn_FullDecisionTable` |
| | `EvaluateSessionResume_InvitedMember_ReturnsAccountDisabled_ButSignInAllowsIt` | `EvaluateSessionResume_FullDecisionTable`, `EvaluateSignIn_FullDecisionTable` |
| SidecarStoredObjectInspectorTests | `Signer_RoundTripsHeadAndDelete`, `Signer_RejectsPatch`, `Signer_MalformedBase64_ReturnsFalseInsteadOfThrowing` | `HmacKeccakStorageTicketSignerTests.Sign_ThenVerify_RoundTripsEveryField`, `.Verify_UnknownMethod_ReturnsFalse`, `.Verify_MalformedInput_ReturnsFalseWithoutThrowing` |
| MemberTargetAuthorityGuardTests | `SetDisabled_LowerPriorityActor_ReturnsForbidden`, `SetDisabled_SoleOwnerTarget_ByAdmin_ReturnsForbidden_NotConflict` | `MemberAdminServiceTests.SetDisabled_HigherPriorityTarget_ReturnsForbidden` |
| RoomAccessLookupCountTests | `SetTyping_Member_DoesNotReadSeparateRoomOrMembership` | `RequireRoomMember_Member_UsesOneRoomWithMembershipLookup` |
| RoomInvitationAcceptServiceTests | `Accept_Accepted_JoinsGroupAndPublishesJoined` | `Accept_Accepted_ReturnsOk_JoinsGroupOnce_PublishesJoined_ThenUpdatedToCallerThenInviter` |
| RoomPresenceServiceTests | `MarkRoomRead_NoAdvance_PublishesNoReceipt` | `RoomMarkReadPriorLookupTests.MarkRoomRead_SmallRoom_PerformsOneLookupPerCall_AndPublishesReceiptOnlyWhenSeqAdvances` |
| | `MarkRoomRead_LargeRoom_PublishesNoReceipt` | `RoomMarkReadPriorLookupTests.MarkRoomRead_LargeRoom_PerformsOneRoomLookup_AndPublishesNoReceipt`; the limit of 20 by `GetRoomReadStates_RoomOfTwentyOne_IsAggregateWithNoMemberIds` |
| SessionResumeReadBatchTests | `SignIn_LockedAccount_StillZeroStoreCalls` | `SessionResumeCharacterizationTests.SignIn_LockedAccount_ReturnsRateLimited_WithZeroStoreCalls` |
| SignInHardeningServiceTests | `DisabledAccount_WithCorrectPassword_ReturnsAccountDisabled` | `SignInAccountStateTests.SignIn_DisabledMember_CorrectPassword_ReturnsAccountDisabled_NoSession` |
| | `SuspendedOrganization_WithCorrectPassword_ReturnsOrganizationSuspended` | `SignInAccountStateTests.SignIn_SuspendedOrganization_CorrectPassword_ReturnsOrganizationSuspended_NoSession` |
| InputCapsServiceTests | `CreateChannelAsync_InitialMemberIds200_IsAccepted`, `CreateChannelAsync_InitialMemberIds201_ReturnsInvalidAndCreatesNoRoom`, `AddRoomMembersAsync_MemberIds200_IsAccepted`, `AddRoomMembersAsync_MemberIds201_ReturnsInvalid` | `MemberTargetValidationCharacterizationTests.TwoHundredCandidates_Pass_TwoHundredAndOne_AreInvalid`. Keep `AddRoomMembersAsync_AsOtherOrganization_CapDoesNotDependOnOrLeakTheOtherTenant` |
| RoomLifecycleCharacterizationTests | `AddRoomMembers_TwoHundredAndOne_IsInvalid_AndCreateChannel_TwoHundredIsAccepted` | the same test, and `CreateChannel_WithDuplicateAndSelfInitialIds_StoresCreatorOwnerAndDistinctMembersOnce` for the member count |
| ChatReadVisibilityTests | `InMemoryChatStore_SystemClock_StillWorks` | empty: reads back what it seeded into the double |
| InboundMessageFanOutTests | `Constructor_NullRequiredPort_Throws` | empty: null guards on non-nullable parameters |
| RoutingSettingsRulesTests | `IsValid_NullArguments_Throw` | the same |

### `tests/server/Nx.Host.Tests` (24 cases; those marked D need PostgreSQL)

| Class | Delete | Cover |
|:--|:--|:--|
| HostOptionsIdentityKeyTests | `MigrateOnly_DefaultsToFalse` | empty: the loader always assigns it |
| InboundRetryPolicyTests | `DelayAfterAttempt_NeverExceedsTheCapOrOverflows`, the rows with attempt 1 and 7 | `DelayAfterAttempt_FollowsTheDefaultSchedule` |
| NotificationListenerErrorObserverTests | `ListenerErrorObserver_NullArguments_Throw` | empty: null guards |
| ResumeAdmissionSizingTests | `ResolvePoolMax_DoesNotEchoTheConnectionString` | `ResolvePoolMax_NoKeyBlankOrInvalid_Returns100`, row with `notanumber`; the method returns an int |
| OmnichannelEventRelayMarkerTests | `Constructor_NullMarkerStore_Throws` | empty: null guard |
| InboundEventApplierTests | `Process_TokenAccountReplay_DoesNotFanOut` | `InboundEventProcessorTests.Process_Replayed_DoesNoFanOut` |
| | `Process_TokenAccountOnLastAttempt_DeadLettersRetryExhausted` | `InboundEventProcessorTests.Process_TransientFailureOnTheLastAttempt_DeadLettersAsRetryExhaustedWithTheTypeName`; platforms by `Process_EveryPlatform_AppliesTheSamePayloadAndFansOut` |
| InboundEventProcessorIngestTests (in `InboundEventProcessorTests.cs`) | `Process_Replayed_NeverCallsTheFanOut` | `InboundEventProcessorTests.Process_Replayed_DoesNoFanOut` |
| | `Process_Created_CallsTheFanOutOnceAfterMarkProcessed` | `InboundEventProcessorTests.Process_Created_RunsMarkProcessedThenRouteThenReadsThenPublishes_InOrder` |
| | `Process_FanOutThrowsOperationCanceled_Propagates_AndTheEventStaysProcessed` | `InboundEventProcessorTests.Process_FanOutCancellation_Propagates_AndTheEventStaysProcessed` |
| OmnichannelInboundWorkerIsolationTests | `ProcessOrganization_TwoCallsForOneOrganization_StillDoNotOverlap` | it only calls `ProcessOrganization_TwoCallsForTheSameOrganization_DoNotOverlap` |
| | `ProcessOrganization_StoreThrows_PropagatesToTheCaller` | `ProcessOrganization_StoreThrowsMidBatch_StopsTheBatchAndPropagates`, `Sweep_OrganizationAClaimThrows_StillProcessesOrganizationB_AndLogsA` |
| MessengerInboundMediaTests (D) | `RehostedPayload_AttachesCommittedOmniMedia_ToTheInboxMessage` | `AttachmentSurvivesPayloadRedaction`; `OmnichannelInboundMediaTests.CommittedOmniMediaObject_IsLinkedToTheMessage`; `InboundMessageMapperTests.VerifiedMedia_SetsAttachmentFields_AndAnEmptyBody` |
| | `RehostedPayload_WithEmptyObjectId_KeepsPlaceholder` | `OmnichannelInboundMediaTests.UnstoredAttachment_IsProcessedWithPlaceholderAndNoObject` |
| OmnichannelInboundMediaTests (D) | `MissingObject_IsIgnoredAndThePlaceholderIsKept` | `ObjectOfAnotherOrganization_IsIgnoredAndThePlaceholderIsKept`, which must stay |
| OmnichannelWebSocketIntegrationTests (D) | `InboundWorker_UnknownPayloadVersion_IsMarkedFailedWithoutAMessage`, `InboundWorker_Version2Payload_IsDeadLetteredAsUnsupported` | `OmnichannelInboundRetryIntegrationTests.InboundWorker_PoisonPayload_IsDeadLetteredOnceAndNeverReclaimed`; version 2 by `InboundPayloadReaderTests.TryRead_AnyOtherVersion_IsUnsupported`, whose rows all stay |
| PrivacyNoticeWebSocketIntegrationTests (D) | `ListAuditLog_AsPlainMember_ReturnsForbidden` | the test of the same name in `AuditLogWebSocketIntegrationTests`, which must stay |
| OmnichannelFriendRequestHandlerTests | `Find_OversizedPhone_FailsValidation` | `C2SBoundsTests.EveryBoundedField_AtMax_Validates_AtMaxPlusOne_Fails` |
| RealtimePublisherFacadeTests | `RealtimePublisher_ImplementsEveryRealtimeInterface` | empty: the compiler |
| RealtimeFailureLoggingTests | `ConversationHistoryFetchFinished_SendFails_LogsItsOwnOperation` | `OmnichannelMemberSend_Fails_LogsTheCallersOperation`, its row |
| ChatRealtimeNotifierTests | `PublishRoomListChanged_BroadcasterThrows_IsSwallowed` | `RealtimeFailureLoggingTests.RoomListChanged_BroadcasterThrows_LogsWarning` |
| | `PublishRoomMessageCreated_SameRoom_DeliversInEnqueueOrder` | `RoomTimelineDispatchTests.SameRoom_GatedFirstItem_DeliversAllItemsInEnqueueOrder` |

### `tests/contracts` (5 cases) and `tests/socket` (17 and 6 cases)

"Wire goldens" are `wire-manifest.v1.txt` (opcodes) and `wire-dto-manifest.v1.txt` (enum numbers). "Bounds" is `c2s-bounds.v1.txt` with `C2SBoundsTests.EveryBoundedField_AtMax_Validates_AtMaxPlusOne_Fails`. "Round trip" is `PacketRoundTripTests.AllPackets_RoundTripThroughSerializeAndDeserialize_PreserveEveryProperty`.

| Class | Delete | Cover |
|:--|:--|:--|
| RoomNotifyLevelContractTests | `NotifyLevel_Values_AreDefault0All1Mentions2None3` | wire goldens |
| ChannelMentionContractTests | `Validate_RejectsMoreThanMaxMentions`, `Validate_AcceptsExactlyMaxMentions`, `Validate_RejectsAnOverlongProviderUserId` | bounds |
| ChannelFriendRequestContractTests | `Validators_RejectOversizedText` | bounds (24 and 184) |
| SocketSessionOmnichannelAccountTests | the whole file: `ListChannelAccountsReply_MapsAccountsAndCallerCanManage`, `CopyChannelAccounts_Null_IsEmpty`, `ChannelAccountStatusChangedEvent_MapsEveryField` | `SocketSessionQrLoginTests.ListChannelAccounts_MapsReply`, `.ChannelAccountStatusChangedEvent_MapsAccount`; `CallerCanManage` by round trip |
| SocketSessionQuickReplyTests | `QuickRepliesChangedEvent_CarriesScope` (2 rows) | round trip |
| SocketSessionTagsTests | `TagsChangedEvent_MapsTags` | `ListTags_PopulatesAndMapsReply` |
| SocketSessionInboxTests | `ARequestOverABound_IsMalformed` | bounds |
| SocketSessionReactMessageTests | `ReactMessage_Populate_RoundTripsAllSixKinds`: keep `Heart`, delete the other 5 rows, make it a `[Fact]` with an honest name | the value is copied without a branch |
| PushDeviceSocketClientTests | the whole file: `RequestAndReplyPackets_MapToTheIdentityPushOpcodes`, `WireEnums_KeepTheServerNumericValues` | wire goldens |
| SocketSessionAgentAvailabilityTests, SocketSessionChannelFriendTests | `Opcodes_MatchContract` in each | wire goldens |
| SocketSessionChatMessageActionTests | `SubscribeRoomTimeline_Edit_SurfacesModSeq` | round trip; the mapping by `SocketSessionChatReactionTests.SubscribeRoomTimeline_ReactionsChanged_SurfacesModSeqAndReactions` |
| ReconnectBackoffTests | `DelayFor_JitterBounds_AreMinDelayAndCeiling`, the rows with attempt 6, 7 and 8 | `CeilingFor_Doubles_FromFirstWindow_AndCapsAtMaxDelay`, `DelayFor_IsNeverBelowMinDelay_ForAnyAttemptAndJitter`, the row with attempt 5 |
| ReconnectStormModelTests | `SustainedLoad_InLongOutage_IsNotHigherThanBefore` | `SessionLifecycleTests.Reconnect_BackoffSchedule_FollowsCeilings_4_8_16_32_60_60` |
| SessionLifecycleReconnectCharacterizationTests | `Resume_ColdStart_FirstAttemptIsImmediate` | `Resume_UnreachableOnce_RetriesOnlyAfterTheBackoffDelay` |
| | `Resume_TransientReply_BacksOffAndKeepsToken` | `SessionLifecycleReconnectTests.TransientReplies_RateLimitedUnavailableFault_EscalateTheBackoff` |

### `tests/satellites` (Zalo 33, Messenger 10, FCM 4, Media 1 cases)

| Class | Delete | Cover |
|:--|:--|:--|
| PushOutcomeBatchingTests | `ProcessOrganization_CallCountIsIndependentOfBatchSize` (2 rows) | `ProcessOrganization_FullBatch_RecordsAllOutcomesInOneStoreCall`, `ProcessOrganization_TimedOutJob_IsNotRecorded_OthersAre` |
| | `ProcessOrganization_NoJobs_DoesNotCallRecord` | `PushWorkerResilienceTests.ProcessOrganization_IdleOrganization_UsesExactlyOneStoreCall` |
| PushWorkerResilienceTests | `ProcessOrganization_DispatchPastDeadline_LeavesClaimAndCompletesTurn` | `PushOutcomeBatchingTests.ProcessOrganization_TimedOutJob_IsNotRecorded_OthersAre` |
| MediaSnifferTests | `Sniff_IgnoresDeclaredContentType` | `Sniff_RecognisesTheMagicBytes`, PNG row; the method takes no declared type |
| OutboundDeliveryContractTests | `Kind_IsStable` (runs for both connectors), with `DeclaredKind` in the interface and both harnesses | `Kind` selects the capability row: `MessengerOutboundAttachmentTests.WebpDeclared_FailsKindNotSupported`, the group rows of `ZaloGroupOutboundTests` |
| ZaloBackfillPolicyTests | `Select_StillDropsGroupEntries` | `Select_DropsGroupEntries` |
| ZaloMediaSnifferSelectionTests | `Rehost_Mp4Body_ForAVideoAttachment_StoresVideoMp4` | `ZaloMediaKindTests.Rehost_VideoMp4_StoredAsVideoMp4`; the type of the stored blob by `Rehost_PngBytes_AreStoredAsImagePng`, which must stay |
| ZaloReactionMapTests | `TryMap_SixKinds_MapToSameNamedZaloType` (6 rows), `TryMap_None_ReturnsNull` | `ZaloMessageActionTests.ReactJob_CallsReactionApiWithMappedType_AndSetsAgentReaction`, `.ReactJob_WithNoneReaction_FailsPermanently_WithoutCallingZalo` |
| ZaloMentionMapTests | `From_MapsIdOffsetAndLengthVerbatim`, `From_CountsUtf16Units` | `ZaloMentionOutboundTests.GroupText_WithMentions_UsesSendMentionTextAsync_WithTheSameSession_ThreadType_AndExactMentions` |
| ZaloMessageActionTests | `RecallCommand_WithoutKind_IsTreatedAsDirect_NeverGroup` | `RecallCommand_CallsUndoOnce_ThenMarksMessageRecalledByProviderId` |
| | `SeenCommand_WithoutKind_IsTreatedAsDirect_NeverGroup`, `ThreadActionRequest_DeserialisesOlderPayloadWithoutKindAsDirect` | `SeenCommand_CallsSeenOnce_WithoutRetryOnFailure`. Say in one short comment in both covers that their JSON has no kind on purpose: an older command is direct |
| ZaloOutboundSenderTests | `ProviderFileName_ForcesTheExtensionFromTheSniffedType` (8 rows), `ProviderFileName_CapsAThreeHundredCharStemAtOneHundred`, then the unused forwarder `ZaloOutboundSender.ProviderFileName` (the one of `ZaloMessageSender` stays) | `MediaFileNameTests` (`Forced_…`); the wiring by `PdfJob_IsSentThroughSendImageWithPdfExtension` and `ImageJob_WithNonImageStoredName_IsSentWithImageExtension` |
| | `TransportFailure_FailsAsOutcomeUnknown_AndDoesNotStrandTheBatch` | `ZaloOutboundAtMostOnceTests.UnprovenFailure_CallsZaloOnce_AlsoAfterASecondPass`, row (message, http) |
| | `AccountNotActive_FailsWithoutCallingZalo` | `JobOfAccountA_WhenANeedsRelogin_IsNeverSentWithAccountBsSession`, which must stay |
| | `FailPending_FailsEveryClaimedJob_WithoutTouchingZalo` | `OutboundDeliveryContractTests.FailPending_FailsAllInOneBatchedCallWithoutTouchingTheProvider`, `OutboundDeliveryLoopTests.FailPending_ClaimsThenFailsOnceInOneCall`, `ZaloConnectorSupervisorTests.Sweep_UnmanagedAccountLoggedOut_FailsItsPendingJobs_AndStartsNothing` |
| | `FailPending_WithNoClaimedJobs_MakesNoFailCall` | the test of the same name in `MessengerOutboundSenderTests`, which must stay: the loop is shared |
| ZaloOutboundPartsTests | `ImageWithCaptionWhole_StillUsesOneSendImageCall` | `ZaloOutboundSenderTests.ImageJob_SendsTheBytesFromTheBucket_WithBodyAsCaption` |
| ZaloOutboundRecoveryTests | `ClaimLost_SkipsSend_WithoutFailing` | `OutboundDeliveryContractTests.LostSendFence_DoesNotCallTheProviderAndDoesNotFailTheJob` |
| | `ProcessAccount_CallsReclaimBeforeClaim` | `OutboundDeliveryLoopTests.Pass_TakesBackWhateverTheHoldSays_AndAsksForJobsOnlyWhenItMayDeliver`; the numbers by `OutboundDeliveryPolicyTests.Constants_AreTheValuesTheConnectorsShipped`, which must stay |
| ZaloContentClassifierTests | `CallText_NeverContainsProviderValues` | `Classify_Rows`, the `recommened.misscall` row with `Sentinel`, which must stay |
| ZaloFriendCommandTests | `Find_PassesBareDigitsToTheApi` | `Find_WithUid_SetsRowFound_WithProviderUserId_AndResultHasNameButNoPhone`; one call by `ZaloShutdownTests.ASucceededCallWhoseWriteFails_IsNotReportedFailed_NorMadeAgain` |
| MessengerOutboundPumpTests | the whole file: `SignalBurst_CoalescesIntoOneFollowUpPass`, `PassFault_IsSwallowedAndNextSignalStillRuns`, `Signal_DoesNotAwaitTheSend` | `AccountPassPumpTests` (`Signal_Burst_RunsOnePassAtATimeAndOneFollowUp`, `Signal_PassThrows_CallsOnFaultAndKeepsPumping`, `WhenIdleAsync_CompletesAfterLastPass`); the wiring by `MessengerConnectorSupervisorTests.Notification_ForManagedAccount_SignalsWithoutAwaitingTheSend` |
| MessengerOutboundSenderTests | `NoStoredToken_FailsPageTokenMissing_AndDoesNotCallGraph` | `MissingPageToken_FailsWithoutGraphCall` |
| | `FenceLost_DoesNotCallGraph` | `OutboundDeliveryContractTests.LostSendFence_DoesNotCallTheProviderAndDoesNotFailTheJob` |
| | `FailPending_FailsEveryClaimedJobAndNeverCallsGraph` | the contract and loop tests named for Zalo, and `MessengerConnectorSupervisorTests.Sweep_FailsPendingJobsOfNeedsReloginAccounts` |
| MessengerOutboundPartsTests | `AttachmentPartFails_NeverCallsGraphForText` | `MessengerOutboundAttachmentTests.PngDeclaredButPdfBytes_FailsContentMismatchAndCallsNoGraph`, `AttachmentPart_SendsOnlyTheFile_IgnoresBody` |
| MessengerConnectorOptionsTests | `SweepInterval_Unset_Is30Seconds` | `Load_AppliesDefaults` |
| MessengerLogExceptionTests | `ErrorDescription_AddsSqlStateAndHttpStatus_ButNoMessage` | the test of the same name in `ZaloLogExceptionTests`, which must stay: one shared class |

### `tests/architecture` (5 cases) and `tests/wasm` (12 cases)

| Class | Delete | Cover |
|:--|:--|:--|
| DbBackupDeploymentWiringTests | `ShellTests_AreWiredIntoCi` | `CiTestShardTests.EachDeployTestRunsInOneShardThatExists`, row `tests/deploy/run.sh` |
| OptionalFeatureDeploymentTests | `CiRunsFeatureResolutionTests` | the same, row `resolve-features.test.sh` |
| DeployHardeningTests | `CiRunsDeployScriptTests_InSatellitesShardOnly` | the same, row `remote-deploy.test.sh` |
| NoLineBudgetTests | `ArchitectureTests_ContainNoMeasuredOrPinnedLineComments`, with `CommentIdioms`, `CommentIdiom`, the `commentsOnly` parameter and the comment case in `LineBudgetScan_FlagsASyntheticOffender` | the rule (no line budget) by `ArchitectureTests_ContainNoLineCountBudget`; a comment breaks nothing |
| GroupOutboundPolicyParityTests | `Seen_IsAcceptedForAZaloGroup_AndRefusedForOtherGroups` | the `Seen` rows of `ConversationOutboundPolicyTests`: `ZaloGroup_IsAcceptedForSendReactionRecallAndSeen`, `Direct_IsAcceptedForEveryActionOnEveryRow`, `FacebookGroup_IsRefusedForEveryAction`, `GroupWithUnsupportedCapabilities_IsRefused`, `UndefinedKind_FailsClosedOnEveryRow` |
| DialogBehaviorTests | `TheShellLoadsTheDialogScript` | `CrmAccessTests.EveryScript_IsLoadedByThePage` |
| CspGuardTests | `Headers_ConnectSrc_AllowsSelfAnyWssAndLoopbackWebSocket` | `Headers_ConnectSrc_IsExactlyTheDecidedString` |
| | `Headers_CspHasFormActionSelfAndFrameAncestorsNone` | `Headers_OtherDirectivesUnchanged`, the whole policy |
| OrganizationUnitsScreenTests | `AuditText_MapsOrganizationUnitActions` | `AuditTextTests.EveryAuditAction_IsKnown`, `.KnownAction_HasItsOwnNameAndSentence` |
| OrganizationSettingsScreenTests | `AuditText_KnownActions_IncludeBothChatReceiptsActions` | the same two |
| ChannelAccountsScreenTests | `LoadAsync_NoToken_BehavesAsBefore` | `LoadAsync_FirstCallerCancels_LaterCallerStillGetsFollowUp`, `Load_Forbidden_SetsForbiddenErrorAndKeepsRows` |
| LoadSequenceTests | `Begin_ReturnsIncreasingTickets` | `IsCurrent_OnlyForNewestTicket` |
| ChannelManagerPickerTests | `SetQuery_AccentInsensitive_FindsNguyenForNguyễn`, `SetQuery_MatchesEmail` | empty: the test's `FakeDirectory` does the matching; sending the query by `SetQuery_ThenClear_RestoresAllMembersInNameOrder` |
| CustomerBookPageTests | `TheNumberFound_IsWrittenWithAPlusWhenThereAreMore`: the two rows of 1,000 go; the row of 7 stays as a `[Fact]` on `CrmText.Amount(7)` with an honest name | the test adds the plus itself; the dot by `CustomersPageTests.ASumOfAStep_IsOnlyInTheStepFilter` |
| ServiceWorkerTests | `Published_Revision_IsAtLeastTwo` | `LegalPagesTests.ServiceWorker_BypassesLegalPages_AndExcludesThemFromManifest`, which asks for at least 3 |

## Tasks

1. Before you change anything, build each project in `Verification` and record its number of tests with `dotnet test <csproj> -c Release --no-build --list-tests`, and the time of a normal run. When you merge `origin/master` later, count its new tests apart: they are not part of "expected".
2. For **every** row, read the deleted test and its cover side by side. The cover must exist, pass on the unchanged tree, and fail on every production mistake that the deleted test would catch. (Integration covers: see the Definition of done.) If it does not, **keep the test** and put it under "Kept" in the PR with one sentence of reason. That is a correct result, not a blocker.
3. For the rows below, reading is not enough. Delete the test, break the named production rule by hand, see the cover fail, restore it, and list the result in the PR:
   - rights: `CanToggle`; the read gate of `LoadOmnichannelLabelsAsync`; the handle gate of `UpdateOmnichannelCustomerInfoAsync`; the moderator branch of `MessageMutationPolicy.DecideRecall`; `AccountAccessPolicy`; the check of the target's authority in `SetDisabledAsync`;
   - privacy: `ErrorDescription.Of` with the message added; the missed-call text of `ZaloContentClassifier` with the title added;
   - guards: one directive of the policy in `wasm/Nx.Web/wwwroot/_headers`; one of the three deploy steps in `ci.yml`.
4. Delete the tests and everything only they used: helpers, fields, fakes, usings, empty files. Remove code, never suppress a finding. If a dead-code guard then names a production member outside `Declared paths`, that test was its only user: keep the test and report the member.
5. In `CustomerPipelineViewModelTests.cs`, `NotNow_OffersTheReminderOfTheCareCard_ThirtyDaysAhead`, directly after `LoseCommand`, assert that `vm.Customers.Closing.IsOpen` is true and `vm.Customers.Notice` is empty. Show that it fails with `_asked = null` moved below `_closed(closed)` in `CustomerCloseDealViewModel.WriteAsync`, and restore the file.

## Constraints

- **The most likely fault:** deleting a pair that cover each other. Check each cover against the whole list. The audit had one such pair, `OutboundDeliveryPolicyTests.Constants_…` with `ProcessAccount_CallsReclaimBeforeClaim`; only the second may go.
- Delete nothing that is not listed, however similar. No test is skipped, weakened, or moved to a category to make this green.
- Tests of tenant isolation, permissions, privacy, key pinning, wire, migrations and fixed bugs go only where the cover makes the same statement. In doubt, keep.
- Do not touch `C2SBoundsTests.cs` (724), or `LegalPagesTests.cs`, `AccountCheckPageTests.cs`, `StaffPageTests.cs` and `DeadMemberAllowList.cs` (715), even where they hold a cover.
- Golden files do not change.
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue, not an ad-hoc change.

## Definition of done

- [ ] Every listed test is gone, or is under "Kept" in the PR with its reason.
- [ ] The PR has a table with the number of tests per project (`--list-tests`; a run without the integration tests shows fewer) before, after and expected (the counts in the headings above, less what was kept), and the measured seconds before and after. After must equal expected; one test fewer means that something unlisted went.
- [ ] The PR lists the ten checks of task 3, each with the cover that failed.
- [ ] `CustomerListViewModelTests.NotNow_OffersTheReminderOfTheCareCard_ThirtyDaysAhead` holds both new assertions and failed on the change of task 5.
- [ ] The six deletions marked D: their covers ran on a local PostgreSQL (`NX_TEST_POSTGRES_ADMIN_CONNECTION`, skill `testing`), or the PR links the green `server` shard of its own CI run. That log names failed tests only, so say as well that each cover is still in the tree and has no `Skip`.
- [ ] The PR gives the duration of the four Linux shards on its run and on the last `master` run. No gain is claimed that these numbers do not show.
- [ ] `git diff --stat origin/master...HEAD` shows two files outside `tests/`: this prompt and `ZaloOutboundSender.cs`.
- [ ] Every Verification command ends with 0 warnings and 0 errors.

## Verification

Build each project, then test it, one command at a time; the same pair for each `.csproj`:

```bash
dotnet build tests/contracts/Nx.Contracts.Tests/Nx.Contracts.Tests.csproj -c Release
dotnet test tests/contracts/Nx.Contracts.Tests/Nx.Contracts.Tests.csproj -c Release --no-build --verbosity minimal
```

In this order: `tests/contracts/Nx.Contracts.Tests`, `tests/socket/Nx.Socket.Tests`, `tests/socket/Nx.Socket.Sessions.Tests`, `tests/satellites/Nx.FCM.Tests`, `tests/satellites/Nx.Satellites.Media.Tests`, `tests/satellites/Nx.Satellites.Runtime.Tests`, `tests/satellites/Nx.Connector.Zalo.Tests`, `tests/satellites/Nx.Connector.Messenger.Tests`, `tests/server/Nx.Application.Tests`, `tests/server/Nx.Host.Tests`, `tests/wasm/Nx.Web.Tests`, `tests/app/Nx.UI.Tests`, `tests/architecture/Nx.Architecture.Tests`. `Nx.UI.Tests` ran for more than five minutes here: run it in the background.

## Out of scope

Looked at and left in on purpose; do not add them:

- Defaults and round trips of wire types with no identical test: `ChannelAccountWire_DefaultManagerMemberId_IsEmpty`, `SearchRoomMessages_CursorFields_DefaultToNone`, `RoomSummaryWire_NotifyLevel_DefaultsToDefault`, `RoomSummaryWire_ManagedUnitKind_DefaultsToNone`, `SetOrganizationUnitMembers_Serialize_Deserialize_5001Ids_RoundTripsThenValidateFails`, `ConversationWire_Markers_RoundTripAndDefaultToNone`, `SendChannelMessage_Mentions_RoundTripsAndEmptyByDefault`, `CopyConversation_DefaultWire_HasNoMarkers`, `CopyChannelAccount_NoManager_IsEmptyGuid`, `ToWire_DirectConversation_HasKindDirectAndEmptySender`.
- `ConversationAudienceFanOutTests`: who may see a conversation; the other test does not go through the fan-out.
- `InMemoryInboundContactNameTests`: it keeps the store double in step with the SQL.
- `TrackingTimeProviderTests`: it holds the order of timers that the lifecycle tests rely on.
- Fixed waits, fixtures, test parts, `ci.yml`, analyzers and line endings: the other prompts of this series.
