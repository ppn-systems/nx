# 786 — Fewer and shorter tests: client tests (timeline, composer, shell, workspace and the rest)

> **Type:** test
> **Scope:** tests
> **Depends on:** none. 785 works in the other folders of the same project; `Fixtures/` belongs to both, so add there and change nothing the other may use. 753, 762, 764, 765, 772, 774, 775 and 778 to 784 are in flight and add or change tests: leave a class they touch until they are on master, or merge it carefully
> **Declared paths:**
> - `tests/app/Nx.UI.Tests/**`, except Omnichannel, Session, Contacts, Rooms, Theme and Settings
> - `tests/socket/**`
> - `scripts/test-seconds.json` (only entries of removed classes, if a guard asks for it)

Read the `testing` and `csharp-conventions` skills, and the skill of each area whose tests you change, first.

The owner asked on 2026-12-31 to delete the tests that have no effect, because the test code keeps growing. A test has no effect when no realistic fault of the production code makes it fail, when a named other test fails for every fault it would catch, or when it guards something that no longer exists. Merging and sharing set-up count as much as deleting.

## Items (read at `d49a80e6`, about 3,123 lines)

A second reader defended every test; where they agreed only in part, **Condition** is binding. Line numbers and totals are estimates.

### Delete

- **ui-rest-6** (54 lines). Nx.UI.Tests.Workspace.HeadlessWorkspaceViewTests.Composer_TypingWithIndicatorEnabled_ShowsNoSelfTypingNote
  - Why: It asserts that a self-typing note is not shown. grep finds the text of that note only in this test; no file in ui/ or app/ has it, so the test can never fail.
  - Kept by: Sending the typing signal: SettingsViewModelTests.Settings_AllNineCategories_ExecuteRealRuntimeBehavior and ComposerRoomAttachmentTests.LeavingARoom_StopsTypingForThatRoomAndSwallowsAFailedSignal.
- **ui-rest-8** (65 lines). Nx.UI.Tests.Timeline.MessageActionsAndMentionTests.MessageBubblesShareAndDetailsModals_RenderWithoutBindingErrors
  - Why: Despite its name it captures no binding errors; it opens the share and details dialogs and checks that they are open.
  - Kept by: DialogKeyboardHeadlessTests.EveryDialog_OpensAndCloses_TheFirstAndTheSecondTime and .EveryDialog_HoldsTheKeyboard_AndGivesItBack (both include share and message details); WorkspaceDrawerAndToolsWiringTests.MessageDetails_TimelineEntryViewDetails_OpensTheModalForTheMessage; SharedMediaItemMenuTests.Forward_OpensTheShareModal_UnlessBlocked.
- **ui-rest-9** (85 lines). Nx.UI.Tests.Timeline.MessageActionsAndMentionTests.ComposerMediaPaste_Poll_QuickBoard_And_ContactCard_Work
  - Why: Four unrelated happy paths in one body; each has its own narrower test with the same or stronger assertion.
  - Kept by: Paste: ComposerPasteHeadlessTests.APictureAlone_IsAttached. Poll: PollCardTests.WhatIsTickedInTheDialog_IsWhatIsCreated. Note and reminder: DialogConversationTests.NoteAndReminder_AnotherRoomShown_AreStoredAndAnnouncedInTheirOwnRoom. Quick board and card: WorkspaceDrawerAndToolsWiringTests.QuickBoardModal_Confirm_PostsTheSummaryThroughTheFacadeSendGuard and .SendContactModal_Pick_PostsTheCardThroughTheFacadeSendGuard.
  - **Condition:** Keep the first part. It is the only test in the project that runs RemoveCommand of a pending attachment: two pictures queued, the first removed, one left, and pasted2.png is what gets sent. A fault in ComposerAttachmentTrayViewModel.RemovePendingAttachment, such as no match on ItemId or removing the wrong entry, would send a file the member took out, and nothing named would fail. The named paste test attaches one picture only. The poll, quick board and contact card parts may go; their covers assert as much or more.
- **ui-rest-10** (63 lines). SharedMediaItemMenuTests.BlockedCommands_DoNotInvokeDelegates; SharedMediaItemMenuHeadlessTests.Menu_Forward_ItemOpensShareModal; RoomSharedMediaViewModelTests.NotifySharingBlockedChanged_ReachesEntriesInsideTheGroupedTabs; RoomSharedMediaViewModelTests.Rebuild_SplitsImagesAndFilesNewestFirst; RoomSharedMediaViewModelTests.LinkEntry_OpenExternalLink_InvokesCallbackWithTheUrl
  - Why: Each repeats the arrangement and the assertion of a test in the same folder that checks at least as much. Two of the five concern the sharing block; their covers assert the same refusal.
  - Kept by: In order: SharedMediaItemMenuTests.RowsThatExist_RefuseCopyForwardSaveAndDownload_OnceSharingIsBlocked; SharedMediaItemMenuHeadlessTests.Menu_EveryItem_ReachesItsCommand_InAllThreeLists with SharedMediaItemMenuTests.Forward_OpensTheShareModal_UnlessBlocked; RoomSharedMediaViewModelTests.FilesTab_TypeFilter_KeepsTheSameEntryInstances_SoSharingBlockedStillReachesThem; RoomSharedMediaViewModelTests.Rebuild_ImagesAndVideos_ShareOnePhotosVideosListNewestFirst with .Rebuild_DocumentAttachments_StayInFiles_WithTheirKind; SharedMediaItemMenuTests.OpeningALink_LeavesTheApp_OnlyForALinkRow.
- **ui-rest-13** (32 lines). Nx.UI.Tests.Workspace.WorkspaceRateLimitNoticeTests: RateLimited_SetsIsRateLimited; RateLimited_ClearsAfterNoticeDuration; SessionWithoutRateLimitCapability_LeavesFlagFalse
  - Why: The restart test asserts that the notice is visible after the event and gone at the exact end of the duration, which is both of the first two. The third asserts the default value of a bool that nothing in the test could change.
  - Kept by: WorkspaceRateLimitNoticeTests.RateLimited_RepeatedWithinWindow_RestartsTimer
- **ui-rest-14** (46 lines). WorkspaceNotificationCandidateTests.IncomingMessage_PublicChannelDefaultLevel_Plain_DoesNotRaiseCandidate; .IncomingMessage_NoneLevel_Plain_DoesNotRaiseCandidate; .IncomingMessage_ExpiredTimedMute_RaisesCandidate; IncomingNotificationPolicyTests.Resolve_Default_DirectAndPrivateAreAllPublicIsMentions
  - Why: The level decision lives in IncomingNotificationPolicy, whose matrix has these rows; the wiring from message to candidate is held by another refused case. The policy calls RoomNotifyLevelDefaults.Resolve (checked), so the matrix's Default rows fail when that mapping changes.
  - Kept by: IncomingNotificationPolicyTests.ShouldNotify_MatchesServerParityMatrix; WorkspaceNotificationCandidateTests.IncomingMessage_MentionsLevelChannel_StillIncrementsUnreadCount (asserts no candidate through the same wiring); WorkspaceMuteExpiryTests.IncomingMessage_AfterMuteExpiry_RaisesNotificationCandidate.
- **ui-rest-18** (35 lines). ChatReactionTimelineTests.StaleReactionPushWithLowerModSeq_DoesNotOverwriteNewerSnapshot; ChatReactionTimelineTests.AllowlistGlyphs_EqualReactionCatalogChoicesInOrder; ZaloReactionPickerTests.ZaloRoom_PickingEachChoice_InvokesToggleWithThatEmoji
  - Why: The stale push meets the same ModSeq guard as the message-action test. The glyph order is asserted again by the picker test. The view-model pick is asserted again through the real picker control.
  - Kept by: In order: MessageActionTimelineTests.StalePushWithLowerModSeq_DoesNotOverwriteNewerSnapshot; ChatReactionTimelineTests.InternalRoomSequencedMessage_OffersSixChoicePickerAndHidesQuickReact; ZaloReactionPickerTests.PickerControl_ClickingChoice_ClosesFlyoutAndTogglesOnce. Before deleting the first, confirm with one fault that a reaction push goes through the same guard; if it does not, keep it.
- **ui-rest-21** (33 lines). ConversationHistorySessionServiceTests.FinishEventThatArrivesBeforeTheReply_IsMatchedFromTheBuffer; .FetchingWithEmptyCommandId_AndNothingInFlight_FinishesThrottledWithoutWaiting; and the 10 asserts in the ConversationHistoryViewModelTests.StatusAndActionText_ test that compare a property with its fixed resx text (keep the part where the text follows the language)
  - Why: The third service test runs both sequences and asserts both results. The 10 text asserts repeat the wording of the resx file.
  - Kept by: ConversationHistorySessionServiceTests.EarlyFinishEvent_LeavesNothingInFlight_SoALaterEmptyCommandFetchingIsThrottled; for the texts, the language-following part of the same test and LocalizationResxTests.StringsResx_VietnameseAndEnglish_HaveExactKeyAndPlaceholderParity. Keep an assert if it is the only one that ties a state to its key.
- **ui-rest-25** (28 lines). LocalWorkspaceStoreTests.RoomCursor_IsMonotonic; LocalWorkspaceStoreTests.GetHighestRoomSeqAsync_UnorderedRows_ReturnsTheMaximumRoomSeq; LocalStoreMigrationTests.Schema_StepsCountEqualsCurrentVersion
  - Why: The same assertions exist: seeding cursor 10 then 5 gives 10 in ModSeqScenario; unordered rows 2, 12, 8, 6 for both stores; the step-count assert is the last assert of the migrator test.
  - Kept by: In order: LocalWorkspaceStoreTests.UpsertMessagesAsync_IgnoresOlderModSeq_ReplacesNewerModSeq; LocalWorkspaceStoreTests.GetHighestRoomSeqAsync_AgreesWithLoadMessages_ForBothStores; LocalStoreMigrationTests.Migrator_V1Database_MigratesThroughTestOnlyStep_PreservesRows.
- **ui-rest-27** (35 lines). MediaDiskCacheTests.WriteAsync_Overwrite_ReturnsNewestBytes; MediaDiskCachePresenceTests.Contains_AfterWrite_IsTrue; MediaDiskCachePresenceTests.Contains_AfterTheCacheDeletesACorruptFile_IsFalse (first add its presence and File.Exists assertions to MediaDiskCacheEncryptionTests.TryReadAsync_TamperedByte_ReturnsNullAndDeletesFile)
  - Why: The no-temp-files test writes the same key twice and reads the newest bytes. The write test asserts Contains after a write. The tampered-byte test already corrupts a file and reads it.
  - Kept by: MediaDiskCacheTests.WriteAsync_LeavesNoTempFiles; MediaDiskCacheTests.WriteAsync_ThenContainsAndTryReadAsync_ReturnBytes; MediaDiskCacheEncryptionTests.TryReadAsync_TamperedByte_ReturnsNullAndDeletesFile with the added assertions.
- **ui-rest-28** (9 lines). Nx.Socket.Sessions.Tests.ReconnectBackoffTests.Constants_HaveTheDocumentedValues
  - Why: It compares constants with copies of themselves. A change of a value that matters breaks the behaviour tests, which write the seconds out.
  - Kept by: ReconnectBackoffTests.CeilingFor_Doubles_FromFirstWindow_AndCapsAtMaxDelay (4 s to 60 s); the SessionLifecycleTests.Reconnect_BackoffSchedule_ test (1 s minimum). MonitorInterval and StableUptime are only used symbolically in the tests I read, so if this test holds their values, keep those two asserts.
  - **Condition:** MinDelay, FirstWindow and MaxDelay are written out in seconds by CeilingFor_Doubles and Reconnect_BackoffSchedule. StableUptime (30 s) and MonitorInterval (3 s) are used only by name in every other test in tests/socket, so a StableUptime cut to a few seconds, which lets a flapping connection start again from the first window, would pass all of them. Keep those two asserts.
- **ui-rest-30** (28 lines). Nx.Socket.Sessions.Tests.SessionLifecycleReconnectCharacterizationTests.Resume_UnreachableOnce_RetriesOnlyAfterTheBackoffDelay; merge .Resume_Unauthorized_EndsWithoutRetry into SessionLifecycleTests.Resume_ServerRejects_DeletesOnlyThatEntryAndRaisesEndedRejected by adding its time advance and the assert that no second attempt follows
  - Why: The schedule test does the same unreachable resume and checks seven steps one millisecond before and at the delay. The rejected resume has the same arrangement as the second.
  - Kept by: The SessionLifecycleTests.Reconnect_BackoffSchedule_ test (ceilings 4, 8, 16, 32, 60, 60); SessionLifecycleTests.Resume_ServerRejects_DeletesOnlyThatEntryAndRaisesEndedRejected with the added assert.

### Drop rows

- **ui-rest-29** (65 lines). Nx.Socket.Sessions.Tests.ReconnectStormModelTests: remove LegacyDelayFor, the legacy branches of the simulation and asserts such as legacyWorst >= 2000; delete the FirstAttemptDelays_AcrossClients_ test. Keep the absolute bounds on the current policy (peak at most Clients/3*0.9 at D=0, worst at most 1600).
  - Why: The legacy policy exists only inside the test file; asserts on it test the test's own code. The first-attempt test feeds evenly spaced jitter into a linear function.
  - Kept by: The absolute bounds in ReconnectStormModelTests; ReconnectBackoffTests.DelayFor_JitterBounds_AreMinDelayAndCeiling.
- **ui-rest-33** (49 lines). tests/socket/Nx.Socket.Tests: the 49 lines Assert.Equal(XOpCode.Y, Y.StaticOpCode) in 16 files: SocketSessionQrLoginTests 9, TagsTests 8, AdminTests 6, QuickReplyTests 5, RoutingTests 5, ChannelContactTests 3, IdentityTests 2, ChatMessageActionTests 2, ChatReactionTests 2, and 1 each in RoomNotifyLevel, RecallChannelMessage, Presence, OmnichannelSend, ConversationMarker, ReactMessage and ChannelAccountManager. Keep every mapping assertion in those tests.
  - Why: The golden manifest writes the number of each packet's StaticOpCode next to its type name and compares the whole text. A changed constant or a wrong opcode on a type changes that line.
  - Kept by: WireManifestGoldenTests with wire-manifest.v1.txt, and ProtocolContractGuardTests.AllPackets_HaveUniqueStaticOpCodesAndContiguousExplicitSerializeOrders, both in tests/contracts/Nx.Contracts.Tests. That project must run on every contracts change.

### Merge

- **ui-rest-7** (220 lines). Nx.UI.Tests.Workspace.HeadlessWorkspaceViewTests.RenderedViews_DarkLightMobileAndOmnichannel_AndVietnameseImeGuard_WorkCorrectly (377 lines): split into 3 or 4 small tests and drop the steps that only render. KEEP: Ctrl+Alt+S and Ctrl+Alt+A wiring with the PNG and cloak counts; room switching through ListBox.SelectedIndex with watermark and draft; the organization name absent from the list header; the composer input-method (IME) step.
  - Why: Most steps only do Assert.NotNull(CaptureRenderedFrame()) or save a screenshot, which fails only if the view throws while it opens, and other tests open the same views.
  - Kept by: SplitViewsHeadlessTests.EverySettingsSectionAndContactsTab_OpensWithoutABindingError; DialogKeyboardHeadlessTests.EveryDialog_OpensAndCloses_TheFirstAndTheSecondTime; DialogKeyboardHeadlessTests.Escape_AndEnter_WaitForTheInputMethod (dialogs only). I found no other test that holds composer Enter during composition with no mention list open, so the IME step stays.
  - **Condition:** The split is right and the keep list covers most of what is unique. One more assertion must stay: Assert.NotNull(flyout.FlyoutPresenterTheme) on AvatarMenuButton. The XAML sets it by DynamicResource Nx.FlyoutPresenter.Flush, so a renamed or missing resource gives null without an error, and no other test reads it. Opening the two rail flyouts is held by PhoneShellHeadlessTests, label filter and creation by ConversationListEmptyStateTests and OmnichannelDetailsAndToolbarTests, lock and toast by SettingsViewModelTests, the key confirmation dialog by DialogKeyboardHeadlessTests and BackHeadlessTests.
- **ui-rest-11** (35 lines). SharedMediaItemMenuTests.CopyLink_WritesTheUrl_ToTheClipboardWriter + CopyImage_WritesNonEmptyBytes_ToTheImageWriter; RoomSharedMediaViewModelTests.Rebuild_SetsTheThreeHasFlags into Rebuild_WithNoMessages_EmptiesEverything (seed all three kinds first); RoomSharedMediaViewModelTests.Rebuild_SameRoomKeepsFilters_OtherRoomResetsThem + Rebuild_OtherRoom_ResetsTypeCustomRangeAndSenderQuery
  - Why: Each pair has the same arrangement and differs in one or two assertions.
  - Kept by: The merged tests keep every assertion.
- **ui-rest-17** (18 lines). TimelinePushOrderingTests.PushSeq6ThenSeq5_TimelineShowsSeq5BeforeSeq6 + .PushSeq6ThenSeq5_RoomPreviewStaysOnSeq6 + .PushSeq6ThenSeq5_UnreadCountIsTwo_LastSeqIsSix
  - Why: The same two pushes in the same order, three times, each with one assertion.
  - Kept by: One test with all the assertions.
- **ui-rest-19** (70 lines). ChannelPlaceholderBodyCallSiteTests: the external/internal pairs for RoomListPreview, PinnedPreview with PinnedToggle, SidebarSearchSnippet, InChatSearchHit, and Timeline_Bubble with its InternalRoom twin
  - Why: Each pair differs only in whether the room is external and in the expected text. PinnedBanner_OnRoomOpen_MapsSnapshotPreviewOnlyInExternalRooms in the same class already is such a theory.
  - Kept by: One theory per call site with rows (external, expected); every assertion kept.
- **ui-rest-20** (40 lines). ChannelRecallMenuTimelineTests: the CustomerMessage_, InternalNote_, AlreadyRecalled_, UnsentDeliveryStates_ and OverseeRoom_ facts that end in IsNotOffered into one theory; InternalChat_ModeratorMayRecallOthers into a row of InternalChat_KeepsTodaysRules
  - Why: All open one room with one message and assert that recall is not offered. The moderator parameter of InternalChat_KeepsTodaysRules is never true today, so the extra fact is its missing row. These are permission-like rules: no case may be lost.
  - Kept by: The theory keeps one named row per case.
- **ui-rest-22** (40 lines). ComposerFilePickerInvocationTests: the PickImage_WhilePickerOpen_ and PickFile_WhilePickerOpen_ facts into one theory; the PickImage_Cancel_ and PickFile_Cancel_ facts and PickFolder_OpensOnePicker into one
  - Why: The bodies differ only in which pick command is executed.
  - Kept by: Theory rows per command, all assertions kept.
- **ui-rest-23** (38 lines). ComposerOmnichannelAttachmentTests: the facts for ZaloRoom image, ZaloRoom PDF, MessengerRoom WebP, MessengerRoom oversize and OmnichannelRoom video into one theory (channel, file, staged or refused, text)
  - Why: All pick one file in a channel room and assert that it is staged or refused with a text.
  - Kept by: One row per case.
- **ui-rest-24** (32 lines). AttachmentSessionServiceTests: ChannelRoom_Success_UpsertsMessageIntoStore into ChannelRoom_UploadsRoomlessAndSendsThroughOmnichannelPort; the ChannelRoom_UnsupportedKind_, ChannelRoom_OverCap_ and ChannelRoom_MessengerCaptionOver2000_ facts (fails without a network call) into one theory
  - Why: The first pair has the same upload and send arrangement. The three refusals all assert a failure and no network call.
  - Kept by: The merged tests keep every assertion.
- **ui-rest-26** (11 lines). LocalStoreMigrationTests: the OpenAsync_NewerSchema_ThrowsTypedException_ fact + OpenAsync_NewerSchema_LeavesFileUntouched
  - Why: Both write a database with a newer version and open it; one asserts the exception, the other that the file is unchanged.
  - Kept by: One test with both assertions (data-loss guard: neither may be dropped).
- **ui-rest-31** (25 lines). ComposerLimitsTests.MentionLimitExceededFormat_ExistsInBothLocales_WithOnePlaceholder and WorkspaceRateLimitNoticeTests.RateLimitedNotice_IsLocalizedInViAndEn into one theory in Text/LocalizationResxTests over (key, placeholder count) for both languages
  - Why: Both check only that a key has a text in both languages. The parity test does not cover a key missing from BOTH files, because LocalizationService.Get then returns the key, so plain deletion would lose protection.
  - Kept by: The new theory. SignInFailureTextTests.NewText_ExistsInBothLanguages can move into it as rows. Leave ChannelFriendRequestPolicyTests.EveryOutcomeKey_ExistsInBothCultures: its key list also serves KeyForStart_EveryRefusalValueMapsToAKnownKeyOrGeneric.
- **ui-rest-32** (22 lines). Nx.Socket.Tests.SocketSessionRequestOptionsTests.MutationCalls_UseDefaultTimeoutExceptSignOut into .NonIdempotentCalls_FailFastButNeverRetry
  - Why: 11 of the calls are the same in both; the timeout can be an expected column.
  - Kept by: NonIdempotentCalls_FailFastButNeverRetry with a timeout column and any call that only the first test has.

### Share the set-up (no test goes)

- **ui-rest-1** (560 lines). tests/app/Nx.UI.Tests/Shell/SettingsViewModelTests.cs: nested class SettingsViewModelTests.SecondScopeSession (587 lines). Users: SettingsViewModelTests.AppShellViewModel_HasMultipleServers_TogglesWithAttachedScopes; OrganizationProfileTests.Rename_WhileConnected_ShowsTheNewNameEverywhere_AndOnlyForThatOrganization; the rail-logo test in OrganizationProfileTests (around line 187). No test is removed.
  - Why: The class forwards every IWorkspaceSession member to a ShowcaseWorkspaceSession only to give a second Account (ScopeKey second-scope, another OrganizationId and name). All three users need just a second attached account. ConnectedSessionProbe already takes scopeKey, state, organizationId and organization. Every new member of IWorkspaceSession must be added to this double by hand.
  - Kept by: The same three tests, using new ConnectedSessionProbe("second-scope", WorkspaceConnectionState.Connected, organizationId: ..., organization: "Second Organization").Session. Not tried: the shell may need one or two more stubs.
- **ui-rest-2** (480 lines). Copied session stub (Account, rooms, cached rooms, messages, members, contacts) in: TimelinePushOrderingTests, MessageActionTimelineTests, ChatReactionTimelineTests, ChannelRecallMenuTimelineTests, ChannelPlaceholderBodyCallSiteTests, TimelineRowReuseTests, AttachmentSaveTruthTests, ForwardAttachmentViewModelTests, ForwardCurrentMessageTests, DisappearingTimelineTests, Fixtures PhoneRoom, ReadReceiptsPreferenceRemovedTests, RequiredPasswordShellTests, PushTargetShellTests, PrivacyNoticeGateHeadlessTests, WorkspaceLoadStateTests, WorkspaceReloadTests, WorkspaceRateLimitNoticeTests, WorkspaceRoomListReloadTests, WorkspaceReconnectTests, ClosedDataUnsentTests, ComposerMentionTests (MentionHarness and SocketSession_ForwardsMentionAllToSocket), PushRegistrationSignOutTests, SessionRestoreShellTests. No test is removed.
  - Why: grep: session.Account.Returns(new ServerAccountDescriptor in 40 files of the project, the same 12-13 lines with the same host key and public key, followed by the same Load* stubs. NotifyLevelWorkspaceHarness.CreateSession in Workspace/WorkspaceNotificationCandidateTests.cs already is this arrangement.
  - Kept by: All tests stay. Move NotifyLevelWorkspaceHarness.CreateSession to Fixtures with optional member id, rooms, messages and members. About 20 lines per file; check each file's special stubs.
- **ui-rest-3** (110 lines). Private Harness (message builder Msg, Raise, Entry, Bodies, CreateAsync) in TimelinePushOrderingTests, MessageActionTimelineTests and ChatReactionTimelineTests. No test is removed. Do it after ui-rest-2.
  - Why: The three harnesses open one internal room over a substituted session and raise MessageReceived or a change event, with the same helper names and bodies.
  - Kept by: All tests stay, on one Fixtures timeline harness.
- **ui-rest-4** (200 lines). Private static Pump() helpers in about 28 files of this area (43 in the project), for example SharedMediaMultiSelectHeadlessTests, SharedMediaStorageHeadlessTests and ChannelMentionPopupHeadlessTests.Context.Pump. No test is removed.
  - Why: grep: private Pump( in 43 files; each is a loop of Dispatcher.UIThread.RunJobs() and AvaloniaHeadlessPlatform.ForceRenderTimerTick(1). Only the number of rounds differs (6 or 12).
  - Kept by: One Fixtures helper HeadlessPump.Run(int rounds = 12). Keep each file's round count.
- **ui-rest-5** (400 lines). Temp-folder set-up and Dispose in about 45 of the 56 IDisposable and 13 IAsyncLifetime classes (LocalStore, MediaDiskCache*, KeptMessageStore, Updates, Protection and similar). No test is removed.
  - Why: Each class creates a GUID-named folder under Path.GetTempPath() and deletes it in try/catch, 10-14 lines. The 45 is an estimate: I did not open every one of these classes.
  - Kept by: One Fixtures TempFolder : IDisposable (Path, File(name)). Leave classes that also restore environment variables or dispose stores in a fixed order.
- **ui-rest-12** (85 lines). Msg/Att builders and the showcase host in RoomSharedMediaViewModelTests, SharedMediaMultiSelectTests and SharedMediaItemMenuTests; RunAsync (view and window host) and Pump in SharedMediaMultiSelectHeadlessTests and SharedMediaStorageHeadlessTests. No test is removed.
  - Why: Both headless classes build the same room (s_room), the same ConversationDetailsView at DetailsPaneWidths.Panel and the same 1200-high window; only the clipboard writers and the picker differ.
  - Kept by: All tests stay, on one SharedMedia host with optional writers and picker.
- **ui-rest-15** (65 lines). WorkspaceModalWiringTests (4 copies of the 10-line showcase arrangement); RunShowcaseAsync, CreateOwnedGroupAsync and Groups copied in WorkspaceDetailsDrawerWiringTests and WorkspaceDrawerAndToolsWiringTests. No test is removed.
  - Why: The helpers have the same names and bodies in both wiring classes.
  - Kept by: All tests stay, on one shared RunShowcaseAsync.
- **ui-rest-16** (45 lines). MobileZaloLayoutTests: MobileBottomTabBar_StaysOnEverySection_AndRendersContactsFromMeAndTheMeHub; MobileSettings_OpensFromMeTab_NavigatesTwoStepDetail_AndReturnsCleanly; MobileChatStack_PushesTimeline_TogglesToolsGrid_PushesFullScreenInfo_AndReopensSameRoom. No test is removed.
  - Why: All three repeat the same roughly 25 lines: dispatch, FakeTimeProvider, AppShellView, ShowcaseShellFactory.Create(startInWorkspace: true), a dark 390x844 window, show, try, close.
  - Kept by: One private RunPhoneAsync(Func<AppShellView, AppShellViewModel, WorkspaceViewModel, Task>).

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

## Definition of done

- [ ] Every item is done, or listed as kept with the fault it catches
- [ ] The PR gives lines and number of tests before and after for each project, and the time of the runs
- [ ] The ten breaks of step 3 are listed with the test that failed
- [ ] Every command below exits `0`

## Verification

Build and test `tests/app/Nx.UI.Tests`, `tests/socket/Nx.Socket.Tests` and `tests/socket/Nx.Socket.Sessions.Tests`, and `tests/architecture/Nx.Architecture.Tests`. `Nx.UI.Tests` runs in parts (`scripts/test-in-parts.py`); if memory is short, run the parts one after another.

## Out of scope

- Production code, CI, and which tests a pull request runs (790).
