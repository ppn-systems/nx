# 785 — Fewer and shorter tests: client tests (customers, session, contacts, rooms)

> **Type:** test
> **Scope:** tests
> **Depends on:** none. 786 works in the other folders of the same project; `Fixtures/` belongs to both, so add there and change nothing the other may use. 753, 762, 764, 765, 772, 774, 775 and 778 to 784 are in flight and add or change tests: leave a class they touch until they are on master, or merge it carefully
> **Declared paths:**
> - `tests/app/Nx.UI.Tests/{Omnichannel,Session,Contacts,Rooms,Theme,Settings,Fixtures}/**`
> - `scripts/test-seconds.json` (only entries of removed classes, if a guard asks for it)

Read the `testing` and `csharp-conventions` skills, and the skill of each area whose tests you change, first.

The owner asked on 2026-12-31 to delete the tests that have no effect, because the test code keeps growing. A test has no effect when no realistic fault of the production code makes it fail, when a named other test fails for every fault it would catch, or when it guards something that no longer exists. Merging and sharing set-up count as much as deleting.

## Items (read at `d49a80e6`, about 2,402 lines)

A second reader defended every test; where they agreed only in part, **Condition** is binding. Line numbers and totals are estimates.

### Delete

- **ui-con-1** (49 lines). Contacts.MemberDirectoryBehaviourTests.SetAssignees_AllNamesKnown_ListsTheDirectoryOnce_AcrossTwoCalls; Contacts.MemberDirectoryBehaviourTests.GetMemberNames_DirectoryThrows_FallsBackToTheCachedMapOrTheAccountOnly
  - Why: Both repeat, through the session facade, the cache-once rule and the fallback rule of MemberDirectoryService, which are tested directly on the service.
  - Kept by: MemberDirectoryServiceTests.GetMemberNames_AllKnown_ListsTheDirectoryOnce and the MemberDirectoryServiceTests.GetMemberNames_DirectoryThrows_... test, which also covers cancellation
- **ui-con-2** (45 lines). Contacts.MemberDirectoryServiceTests.CachedNames_BeforeALoad_ReturnsTheSameEmptyInstanceEveryTime; Contacts.ContactAndManagementBehaviourTests.AddRoomMembers_NullIds_ThrowsSynchronously; Contacts.RoomManagementSessionServiceTests.AddRoomMembers_EmptyIds_SendsEmptyArray; also the unused static RoomManagementSessionServiceTests.PassThroughCases (line 67; the one in ContactAndManagementBehaviourTests is used, keep it)
  - Why: The first checks that an empty map is the same object, which no user-visible fault depends on. The second checks a null guard on a non-nullable parameter that no caller can reach with null. The third (reason b) is one more pass-through case.
  - Kept by: MemberDirectoryServiceTests.CachedNames_EmptyBeforeALoad...; ContactAndManagementBehaviourTests.RoomManagement_PassThroughs...
  - **Condition:** The same-instance test, the null-guard test and the unused PassThroughCases of RoomManagementSessionServiceTests can go. The third proof is wrong: AddRoomMembersAsync is NOT in RoomManagementPassThroughCases.Names. AddRoomMembers_EmptyIds_SendsEmptyArray is the only test that checks the room id reaching the socket for this call; RefusedRequestTests uses ForAnyArgs and all others stub the session. Fault: ids swapped or dropped in the service. Add an AddRoomMembersAsync case with a non-empty id to InvokeAndVerify first, then delete it. That class is in Rooms/, not Contacts/.
- **ui-ses-1** (54 lines). Session.SocketWorkspaceSessionContractTests: Session_ImplementsEveryWorkspaceInterface, DisposeAsync_IsIdempotent_AndDisposesEachSubscriptionOnce, Constructor_SubscribesInTheSameOrder
  - Why: The first is a compile-time fact (reason a): the clients would not compile without those interfaces. The other two are contained in the kept test, which asserts the exact reversed subscription list and that a second dispose changes nothing.
  - Kept by: SocketWorkspaceSessionContractTests.DisposeAsync_DisposesSubscriptionsInReverseSubscribeOrderBeforeTheSocket
  - **Condition:** The dispose and constructor-order tests are contained in the reverse-order test. The interface test is not wholly a compile-time fact. ISessionConnectionWorkspaceSession and IPushRegistrationWorkspaceSession are not part of IWorkspaceSession, and production finds them only with 'session is I...' (PrivacyGateCoordinator, WorkspaceScopeRegistry, AppShellViewModel.LocalData). Dropping one from the partial class still compiles, and sign-out then silently skips push unregistration and token or connection handling. The other view-model tests use substitutes that implement both. Keep the test cut to these two types (about 5 lines).
- **ui-ses-3** (23 lines). Session.SocketWorkspacePushCursorTests.PushWithModSeqGap_CursorDoesNotAdvance_UntilDeltaSync
  - Why: Same path (a push that skips a sequence leaves the cursor in place until delta sync); the kept test also checks that the lost message is recovered. Data-loss area: delete only with this named test present.
  - Kept by: SocketWorkspacePushCursorTests.PushSeq6Only_Seq5Lost_CursorStaysAt4_AndDeltaSyncRecoversSeq5
- **ui-omni-1** (72 lines). Omnichannel.OmnichannelContactWiringTests: SaveCustomerInfo_Success_SendsUpdateContactWithContactIdNamePhone, LoadContact_CallsGetContactAndReturnsPhone, MergeStrings_ExistAndAreNonEmpty_InBothResxFiles; and trim UpdateCustomerInfo_ServerRefuses_PassesStatusThrough from 3 rows to 1. Keep LoadContact_TypedForbidden_IsReturned.
  - Why: The service tests stub the socket only for the exact contact id, trimmed name and trimmed phone, so a wrong argument changes the result there too. MOVE FIRST: the assertion that saving raises no OmnichannelConversationChanged (Assert.Null(changed)). The string test repeats the tree-wide resx parity test, which requires every key non-empty in both cultures. ChannelContactSessionService branches only on Ok and Conflict, so the three refusal rows take one path.
  - Kept by: ChannelContactSessionServiceTests.UpdateCustomerInfo_Success_TrimsAndWritesTheRoom_RejectionIsItsStatus_NoAnswerThrows; ChannelContactSessionServiceTests.LoadContact_NotFoundOkAndFault; Text.LocalizationResxTests.StringsResx_VietnameseAndEnglish_HaveExactKeyAndPlaceholderParity
  - **Condition:** The save and load tests can go once Assert.Null(changed) is moved; a name/phone swap in the facade is still caught by the gates test. The three refusal rows do take one path. MergeStrings is not fully covered: the parity test compares the two resx files with each other, so a key missing from both passes it, and LocalizationService.Get then shows the raw key. Add one tree-wide test that every localized string property resolves in both cultures, then delete this and the similar string tests.
- **ui-omni-2** (76 lines). Omnichannel.ChannelContactAndAccountBehaviourTests: UpdateCustomerInfo_Unanswered_Throws_AndKeepsTheRoom, LoadContact_SocketThrows_MapsToFault, AccountPush_RaisesConversationChangedPerAffectedRoomThenNoticesOnce; Omnichannel.ChannelAccountRegistryTests.RefreshAsync_Ok_ReplacesStates_AndRaisesNoticesOnce
  - Why: Facade repeats of service and registry branches. MOVE FIRST: the cancellation assertion of LoadContact_SocketThrows_MapsToFault (OperationCanceledException propagates) into LoadContact_NotFoundOkAndFault, which lacks it. Optionally add a second affected room to the kept OnPush test, which has one where the deleted one has two.
  - Kept by: ChannelContactSessionServiceTests.UpdateCustomerInfo_Success_TrimsAndWritesTheRoom_RejectionIsItsStatus_NoAnswerThrows; ChannelContactSessionServiceTests.LoadContact_NotFoundOkAndFault; ChannelAccountRegistryTests.OnPush_RaisesRoomChangedPerAffectedRoomThenNoticesOnce_AndPersistsEach; ChannelContactAndAccountBehaviourTests.RefreshAccounts_NotOk_KeepsPreviousStates_AndRaisesNoNotices
  - **Condition:** Agree on the deletes, after moving the cancellation assertion. The second affected room must be mandatory, not optional: the kept OnPush test has one matching room, so a loop in ChannelAccountRegistry.OnPush that stops after the first match, or raises notices per room, would be caught only by the deleted facade test, which has two.
- **ui-omni-3** (71 lines). Omnichannel.ChannelRoomStateBehaviourTests: UpdateRoom_UnknownRoom_NoStoreWrite, UpdateRoom_StoreThrows_IsSwallowedAndMemoryStillUpdated; Omnichannel.ChannelRoomStoreTests: Indexer_Missing_ThrowsKeyNotFound, Clear_RemovesEveryRoom, RoomIdsOfTag_ReturnsOnlyRoomsCarryingTheTag
  - Why: The first two repeat store tests that make the same two checks (no write for an unknown room; memory updated although the store throws). Indexer_Missing tests the dictionary of the framework (reason a). Clear and RoomIdsOfTag are used and asserted by the two other kept tests.
  - Kept by: ChannelRoomStoreTests.UpdateAsync_UnknownRoom_DoesNothing; ChannelRoomStoreTests.UpdateAsync_StoreThrows_IsSwallowed; ChannelRoomStateBehaviourTests.LoadRooms_OmnichannelForbidden_ClearsRooms...; TagSessionServiceTests.RaiseLabelsChanged_WithSubscriber...
- **ui-omni-5** (92 lines). Omnichannel.TagBehaviourTests: UpsertLabel_NoSubscriber_DoesNotThrow, SetRoomLabels_DuplicateIds_AreSentDistinct_AndWithoutHandleNeverCallSocket; Omnichannel.OmnichannelTagsWiringTests: NoHandle_SetRoomLabelsAndBulkNeverCallServer, DeleteLabel_SendsArchiveTagTrue; Omnichannel.TagSessionServiceTests.OnPush_ArchivedTagsLeaveTheCatalog_AndLabelsAreRaisedOnce
  - Why: DeleteLabel_SendsArchiveTagTrue: the kept test stubs ArchiveTagAsync only for (tag, true) and checks Ok. The two no-handle checks are permission tests; the identical statements are in the two named TagSessionServiceTests, so do not delete these without them. UpsertLabel_NoSubscriber only exercises a null-conditional event call, which the other upsert tests also run without a subscriber.
  - Kept by: TagSessionServiceTests.SetRoomLabels_WithoutHandle_NeverCallsSocket_WithHandleSendsDistinct; TagSessionServiceTests.UpsertLabel_GatesAreCheckedInOrder...; OmnichannelTagsWiringTests.SetRoomLabels_SendsFullReplaceAndUpdatesLabels; TagBehaviourTests.DeleteLabel_Success_RoomsKeepTheArchivedTagAsTheServerDoes_AndRaisesOnce; OmnichannelTagsWiringTests.TagsChangedEvent_RaisesLabelsChanged_AndArchivedTagsDisappear
  - **Condition:** Four of the five can go. SetRoomLabels_DuplicateIds has one check nobody else makes: that the ids SENT to the socket are distinct. The kept service test stubs SetConversationTagsAsync with any list and asserts only the local room tags, and SetRoomLabels_SendsFullReplace sends a single id. Fault: passing labelIds instead of distinct to the socket. Add a Received check with SequenceEqual([s_tag]) to TagSessionServiceTests.SetRoomLabels_WithoutHandle_NeverCallsSocket_WithHandleSendsDistinct first, then delete.
- **ui-omni-7** (20 lines). Omnichannel.OmnichannelQuickReplyWiringTests.Delete_SendsIdAndRelists; and trim Upsert_ServerRefuses_PassesStatusThroughWithoutRelist from 3 rows to 1
  - Why: The kept test also deletes by id and relists. QuickReplySessionService has a single `!outcome.IsOk` branch, so three refusal rows take one path.
  - Kept by: UpsertAndDelete_RelistFails_KeepMutation... in the quick-reply service/behaviour tests
- **ui-omni-8** (120 lines). Omnichannel.ChannelFriendRequestSessionServiceTests.Service_HoldsNoState; Omnichannel.GroupParticipantSessionServiceTests.Get_PassesTheConversationIdThrough; Omnichannel.OmnichannelDeliveryStateMappingTests.DeliveryPillPartiallySentLabel_IsLocalizedInBothCultures; Omnichannel.AgentStatusRowAndDialogHeadlessTests.TheStrings_ResolveInBothCultures with its s_keys array (line 62, used only there); Omnichannel.ChannelFriendRequestModalViewModelTests.Workspace_WithShowcaseSession_HidesTheEntry; Omnichannel.ChannelRecallSessionServiceTests.Recall_WithoutPush_ConfirmsFalseAfterWindow; Omnichannel.GroupConversationMapperTests: MapConversation_Direct_IsNotGroup, MapConversation_Group_WithoutAvatar_HasEmptyAvatarObjectId
  - Why: Service_HoldsNoState reflects over fields and guards no behaviour (a). The two string tests repeat the tree-wide resx test. The Showcase test asserts the fake's null client. Recall_WithoutPush is contained in the kept recall test, which makes the same wait and the same assertion after one irrelevant push. The two mapper tests assert default values that the class's other mapping tests also cover; confirm that when editing.
  - Kept by: GroupParticipantSessionServiceTests.Get_Ok_MapsItemsAndCounts; Text.LocalizationResxTests.StringsResx_VietnameseAndEnglish_HaveExactKeyAndPlaceholderParity; ChannelFriendRequestModalViewModelTests.CanOpen_FollowsPermissionCapabilityAndClient; ChannelRecallSessionServiceTests.OnChannelMessage_NotRecalled_DoesNotConfirm; the remaining GroupConversationMapperTests
  - **Condition:** Two must stay. Service_HoldsNoState is a deliberate privacy guard: prompt 326 asks for it, and the class comment says the service keeps nothing, least of all the phone number (D16/D17). A field remembering the last phone or lookup would fail only this test, and the named keeper is about another class. MapConversation_Direct_IsNotGroup is the only mapper test asserting IsGroup false for a direct conversation; the other direct test checks only the title, so IsGroup set to true for all would pass. The two string tests need the tree-wide 'every property resolves' check of ui-omni-1 first. The other deletes are fine.
- **ui-omni-10** (220 lines). Omnichannel.OmnichannelDetailsAndToolbarTests: Omnichannel_CompactSvgToolbarAndDetailsDrawer_RenderCleanlyInBothModes, Omnichannel_QuickReplySearchAndCrud_UpdatesToolbarFlyoutAndComposerAutocomplete, Omnichannel_CopyAndEditCustomerInfo_UpdateStateAndClipboard, Omnichannel_MultiAssigneeAddRemoveAndUnassignAll_PersistAcrossSession. Keep Omnichannel_OrganizationLabels_... and OmnichannelConversationChanged_NewRoom....
  - Why: The first asserts only that a frame exists and flags it has just set (a). The other three run against the Showcase fake, so 'persists' means the fake's own list; the view-model behaviour is in the named tests. MOVE FIRST: the exact clipboard text into the MergedCustomerAndRemovedTagTests copy test (about line 288), and 'the group welcome entry is absent in a customer room' into OmnichannelAssignmentViewModelTests or DetailsDrawerViewModelTests.
  - Kept by: InboxErrorTests; OmnichannelSendGuardViewModelTests; Composer.QuickReplyLibraryViewModelTests (Save_Success, Delete_Success, Rebuild_FoldsDiacritics, OpenNewEditor_Resets); Composer.QuickReplyExpansionTests.ShortcutSuggestion_ShowsAndInsertsTheNames; OmnichannelContactWiringTests.SaveCustomerInfo_Success_UpdatesHeaderAndClosesEditor; OmnichannelAssignmentViewModelTests (AssignToMe, CandidateSelect_TogglesMemberOnAndOff, AssignedAgentRemove, UnassignAll); Rooms.DetailsDrawerViewModelTests.Toggle_EachExpander_FlipsOnlyItsOwnFlag
- **ui-omni-14** (171 lines). Omnichannel.CustomerPipelinePictureTests (whole class); Omnichannel.InboxFilterPictureTests.WithoutAnAnswer_TheDeviceRowsStayUnderTheStrip; and drop the phone390 row of Omnichannel.CustomerCarePictureTests.EveryState_OfTheShowcaseCustomers_IsOnTheCard. Do not touch Fixtures/ViewPictures.cs.
  - Why: ViewPictures.Save writes nothing in a normal run, and the remaining assertions repeat the named tests. CAVEAT: these classes are also the tool that produces the pictures for a PR. If the owner still wants that, keep them; this is the weakest delete in the list.
  - Kept by: CustomerPipelineViewModelTests (TheChooser_...); CustomerSectionHeadlessTests: CtrlRight_FromTheLastStep_Asks_AndEscapeSendsNothing, TheMembersOwnPipelines_AreAPage_LeftStepByStepWithEscape, TheCareCardAndLine_NameThePipeline_AndMoveTheDeal; InboxFilterViewModelTests: UntilTheServerAnswers_WhatTheDeviceCanDecideShows_AndStaysWithARetryWithoutAnAnswer, WithNothingToShow_...
- **ui-room-1** (191 lines). Rooms.ProfileAndRoomDetailsTests: ProfileModalAndDetailsViews_RenderWithoutBindingErrors, ConversationDetails_CollapsibleSectionsAndFileBadges_ToggleAndRenderCleanly, WorkspaceViewModel_GroupDetailsSubPanesMuteBoardAndSearch_Work. Keep ProfileModalViewModel_UpdatesOwnProfileAndUploadsImages, CreateGroupModal_CreatesInviteOnlyGroup... (the only success path of creating a group) and LabelTagAndAvatarControls....
  - Why: The first asserts only Bounds.Width > 0, so despite its name no binding error fails it (a). The second toggles expanders and reads Showcase data; the PDF badge rule is tested on the classifier. The third walks through five features, each of which has its own view-model test.
  - Kept by: DetailsDrawerViewModelTests: Defaults_StartOnOverviewWithEveryExpanderOpen, Toggle_EachExpander_FlipsOnlyItsOwnFlag; Text.FileBadgeClassifierTests; SharedMedia.RoomSharedMediaViewModelTests; MuteConversationModalViewModelTests; RoomActionsViewModelTests.ToggleHide_Ok_...; Conversations.ConversationListEmptyStateTests.OnlyHiddenConversations_AreSaidToBeHidden_AndShowingThemListsThem; RoomBoardViewModelTests (Create_Ok, EntryDelete_Ok); RoomInChatSearchViewModelTests.Execute_SearchesTheActiveRoomAndMapsHits
- **ui-room-2** (91 lines). Rooms.HeadlessChatSearchFlowTests: SearchPane_StaleResponse_DoesNotOverwriteNewerSearch, SearchPane_LoadMore_AppendsNextPage_AndHidesButtonWhenShortPage, SearchPane_HasNoScopeSelector_AndOnlyReturnsActiveRoomHits; Rooms.RoomInChatSearchViewModelTests.Execute_AlwaysSearchesTheActiveRoom_NeverTheEmptyRoomId
  - Why: The Showcase answers at once, so the stale-response test never has a stale response (a). The scope selector it looks for was removed (c). Paging and 'only the active room' are asserted on the request in the view-model tests.
  - Kept by: RoomInChatSearchViewModelTests: Execute_StaleResponse_DoesNotOverwriteNewerSearch, LoadMore_PassesTheLastHitAsCursor_AndHidesButtonOnShortPage, Execute_SearchesTheActiveRoomAndMapsHits
- **ui-room-3** (35 lines). Rooms.RoomActionsViewModelTests: Delete_WithoutManagePermission_DoesNothing, Delete_Manager_Ok_RemovesTheRoomFromTheList, Leave_Group_Ok_RemovesTheRoomFromTheList. Keep ClearHistory_* and Leave_DirectRoom....
  - Why: The first is a permission test: the named 'member' row checks the same refusal and more. The other two are contained in the kept test, which checks both the room in the request and its removal from the list.
  - Kept by: DangerConfirmationTests.Dissolve_IsOfferedOnlyToThoseTheServerLetsDoIt (row "member"); DangerConfirmationTests.AnotherRoomOpenedMeanwhile_TheRequestIsStillForTheAskedRoom_AndTheMemberStays
- **ui-room-7** (61 lines). Rooms.RoomManagementViewModelTests.Toggle_WhenSessionRejects_AppliesNothing; Rooms.EditRoomProfileModalViewModelTests.Save_ManagedRoomRenamedByItsUnit_SendsTheNewNameForAnUntouchedOne; Rooms.MuteEndTextTests.MuteEnds_TheTextGoesAway; Rooms.RoomNotifyLevelLocalStoreTests.ConversationRoomItem_NotifyLevel_RoundTripsThroughLocalStoreJson (keep the legacy-JSON test)
  - Why: The first three are contained in stronger tests of the same class. The fourth round-trips one property through the source-generated serializer, which no realistic fault breaks for this property alone (a); the risky case, an old row without the field, stays.
  - Kept by: RoomManagementViewModelTests.Save_Refused_ShowsWhatSomebodyElseSet...; EditRoomProfileModalViewModelTests: Save_ManagedRoom_SendsExactlyTheNameTheRoomHolds_WhateverTheFieldSays, Save_RenamedElsewhereAndTopicTypedHere_KeepsBoth; MuteEndTextTests.MidnightInTheUsersZone_DropsTheDay_AndTheEndStillClearsTheText; the legacy-JSON test of RoomNotifyLevelLocalStoreTests

### Drop rows

- **ui-con-4** (9 lines). Contacts.ContactsFriendsProjectionTests.Search_Matcher_ParityTable: drop the 9 rows that repeat accent, case and separator matching. Keep the empty and blank name with email rows, the no-match row and the 'Lê Đình' rows (dinh, dình).
  - Why: The expected value is computed with the production function VietnameseTextFolder.ContainsFolded, so a fault in folding cannot fail these rows. The two kept tests use literal expectations.
  - Kept by: ContactsFriendsProjectionTests.Search_Unaccented_AccentedAndCase_MatchSameFriends; ContactsFriendsProjectionTests.Search_SeparatorNames_MatchSpaceQuery
- **ui-omni-9** (15 lines). Omnichannel.ChannelRecallSessionServiceTests.Recall_NonOkStatus_ReturnsStatus_AndConfirmedFalse (5 rows to 1); Omnichannel.ChannelReactionSessionServiceTests.Toggle_ServerErrorStatus_ReturnsUnchangedList (3 rows to 1); delete Omnichannel.OmnichannelReactionMappingTests.MapMessage_EachAgentKind_RendersItsOwnEmojiReactedByMe
  - Why: Both services have one `status != Ok` branch for these rows (read in app/Nx.Shell/Services). In reactions, Unavailable is a separate branch and is not among the rows. The mapping test repeats the kind-to-emoji table that the customer-kind theory covers, and the agent side is in the two-chip test.
  - Kept by: the remaining row of each; OmnichannelReactionMappingTests.MapMessage_CustomerAndAgent_RenderTwoChips and its EachCustomerKind theory
- **ui-omni-15** (3 lines). Omnichannel.AgentStatusRowAndDialogHeadlessTests.TheRow_OpensTheDialog_WhichClosesAndGivesTheFocusBack: drop the rows (touch, escape), (touch, back), (touch, outside)
  - Why: How the dialog closes does not depend on how it was opened. The remaining 7 rows still cover every way to open and every way to close.
  - Kept by: the other 7 rows of the same theory

### Merge

- **ui-con-5** (15 lines). Contacts.ContactsRebuildGateTests: IncomingMessage_InDirectRoom_DoesNotRebuildContacts, IncomingMessage_InNewestChannel_DoesNotRebuildContacts, UnreadAndMentionChange_DoesNotRebuildContacts into one test
  - Why: Same arrangement and the same 'no rebuild' assertion; only the change applied differs. Keep all three changes, asserting after each.
  - Kept by: the merged test
  - **Condition:** Merging is fine, but not as a plain sequence. The first and third tests both push Incoming(s_dm, 2). In one scene the second push of seq 2 is a repeat and may be ignored, so the mention case would prove nothing. Push the mention as seq 3 and assert that unread or mention really changed, or use a theory with a fresh scene per row.
- **ui-ses-2** (95 lines). Move Session.SocketWorkspaceMessageActionTests.OfflineEditDeliveredBySyncRoomDelta_UpdatesStoredRowAndCursor into Session.SocketWorkspaceDeltaSyncTests, using that class's CreateSocket/CreateSession/Snap. Then delete SocketWorkspaceDeltaSyncTests.DeltaEdit_ReplacesLocalBody and the file SocketWorkspaceMessageActionTests.cs.
  - Why: DeltaEdit_ReplacesLocalBody has the same arrangement and strictly fewer assertions than the moved test. This is data-loss territory, so the stronger test must be moved first and kept whole.
  - Kept by: the moved OfflineEditDeliveredBySyncRoomDelta_UpdatesStoredRowAndCursor
- **ui-ses-4** (55 lines). Session.SocketWorkspaceOmnichannelTests: PermissionsChanged_UpdatesSetAndRaisesEvent, PermissionsPush_SameGrants_RaisesNothingAndKeepsTheSet, PermissionsPush_ChangedGrants_RaisesExactlyOncePerChange, PermissionsPush_EmptyOverFailClosedStart_RaisesNothing (about lines 879-969) into one test, or keep four and share the push capture (ChannelSessionFixture.PushPermissions)
  - Why: The four repeat an identical 8-line arrangement. They are permission tests: keep every assertion. If one merged test reads badly, sharing the capture saves about half.
  - Kept by: the merged test, with every statement of the four
- **ui-ses-5** (18 lines). Session.SocketWorkspaceOmnichannelTests: ChannelAccountPush_ToNeedsRelogin_RaisesConversationChangedWithSendUnavailable + ChannelAccountPush_BackToActive_ClearsIt into one test
  - Why: The second starts by repeating the first and then pushes Active.
  - Kept by: the merged test (relogin, then active)
- **ui-ses-7** (10 lines). Session.WorkspaceModelMapperMuteTests: the MapRoomSummary tests for future, expired, minus-one sentinel and zero sentinel MutedUntil into one theory
  - Why: One mapping, four inputs, one boolean result. All four inputs stay as rows.
  - Kept by: the merged theory
  - **Condition:** Merge, but the result is not just one boolean. The expired case also asserts that MutedUntilUtc keeps the timestamp, and the zero case that it is null. The theory needs an expected MutedUntilUtc for those two rows, or those two asserts are lost.
- **ui-omni-4** (22 lines). Omnichannel.ChannelRoomStateBehaviourTests: LoadRooms_SyncFails_... + LoadRooms_ConversationSyncThrows_... into one theory (failing answer, throwing answer)
  - Why: Same arrangement and same outcome, with two ways for the sync to fail. Both stay as rows.
  - Kept by: the merged theory
- **ui-omni-6** (20 lines). Omnichannel.TagSessionServiceTests.UpsertLabel_SendsUpsertThenBulkAddThenBulkRemove_InThatOrder into Omnichannel.OmnichannelTagsWiringTests.UpsertLabel_Success_SendsUpsertTagThenBulkTagWithDiff
  - Why: Both send one add and one remove. The target already checks the arguments; it lacks the order of the three calls (use Received.InOrder) and label.RoomIds equal to the target rooms. Move both.
  - Kept by: OmnichannelTagsWiringTests.UpsertLabel_Success_SendsUpsertTagThenBulkTagWithDiff with those two assertions
- **ui-omni-11** (56 lines). Omnichannel.OmnichannelAccountManagerAssignTests: CanAssignActiveRoom_AssignHolder_IsTrueForEveryAccount, _AgentWithoutAssign_IsFalse, _ManagerOfTheRoomsAccount_IsTrue, _ManagerOfAnotherAccount_IsFalse into one theory (permissions, managed account, expected); and move IsChannelAccountManager_UsesManagerFromListAndPush onto SessionHarness
  - Why: One property, four inputs. These are permission tests: all four cases stay as rows and no assertion is dropped. The last test keeps its assertions and loses only its hand-made socket set-up.
  - Kept by: the merged theory and the shortened test
- **ui-omni-12** (22 lines). Omnichannel.OmnichannelPermissionsReconnectViewModelTests: PermissionsPush_SameGrants_DoesNotRebuildQuickReplyLibrary + PermissionsPush_ChangedGrants_RebuildsQuickReplyLibraryExactlyOnce
  - Why: Same 20-line arrangement; push the same grants (0 rebuilds), then changed grants (1 rebuild).
  - Kept by: the merged test with both assertions
- **ui-omni-13** (17 lines). Omnichannel.InboxErrorTests.TheSameActionSucceeding_RemovesItsError into InboxErrorTests.EveryWriter_ShowsItsErrorInTheOpenConversation
  - Why: Both run over the same 9 writers, and the first must begin by failing the action, which is the other test. One theory: fail, error shown, succeed, error gone.
  - Kept by: InboxErrorTests.EveryWriter_ShowsItsErrorInTheOpenConversation, extended
- **ui-room-4** (42 lines). Rooms.SharingBlockedActionsTests: drop IsActiveRoomSharingBlocked_InternalBlockedRoom_IsTrue (IsActiveRoomSharingBlocked_CompactLayoutOnConversationList_IsFalse asserts True after opening the room); MessageEntry_CustomerRoomWithTheFlag_IsNotBlocked into IsActiveRoomSharingBlocked_OmnichannelRoom_IsFalse; OpenShareModal_ActiveRoomBlocked_DoesNotOpen + OpenShareModal_FileMessage_ActiveRoomBlocked_DoesNotOpen; ForwardMessageToRooms_SourceRoomBlocked_SendsNothing + ForwardMessageToRooms_FileMessageSourceRoomBlocked_SendsNothing
  - Why: Each pair differs only in the kind of message or in one extra check. This rule restricts sharing of content: keep the text and file cases both, as rows.
  - Kept by: the merged tests with every statement
- **ui-room-5** (24 lines). Rooms.RoomSharingBlockedLivePushTests: CanToggle_FollowsAdminPromotionPush_WithoutRoomChange and AdminPush_RaisesCanToggleChangeNotification into CanToggle_FollowsAdminDemotionPush_WithoutRoomChange
  - Why: One scene: not an admin (False), promoted (True, one notification), demoted (False, second notification). Permission test: keep every assertion.
  - Kept by: the merged test
- **ui-room-6** (35 lines). Rooms.DetailsDrawerViewModelTests: SubPane_Change_SetsExactlyOneFlag, IsMediaStorage_IsTrueOnlyForTheThreeMediaSubPanes, HeaderTitle_PerSubPane_UsesTheLocalizedTitle into one theory over DetailsSubPane
  - Why: Three tables over the same enum; one row per value with flag, media yes/no and title key covers all three.
  - Kept by: the merged theory
- **ui-room-8** (48 lines). Rooms.RoomNotifyLevelViewModelTests.Confirm_RefreshesCurrentLevelText into Confirm_Ok_AppliesRoom...; Rooms.PostingRestrictionTests.ReplyIsNotOffered_AndComesBack + EditIsNotOffered_AndRecallStays; Rooms.RoomListMuteTests.ApplyPreferences_KeepsUnreadLastSeqAndPreview into ApplyPreferences_ChangedLevelMutePinHide_UpdatesOnlyThoseFieldsAndReturnsTrue; Rooms.RoomActionsViewModelTests.DisappearingConfirm_Ok_AppliesRoomAndRaisesDisappearingText into RoomDisappearingViewModelTests.Confirm_SendsExactlyTheChosenValueOnce
  - Why: Each pair performs the same action on the same scene and checks another part of the result. Move the assertions; drop only the second arrangement.
  - Kept by: the merged tests with every statement

### Share the set-up (no test goes)

- **ui-ses-6** (300 lines). The 21 files of the six folders with `new ServerAccountDescriptor` and the 10 with their own SubscribeRoomTimeline socket double (OmnichannelAccountManagerAssign, OmnichannelTagsWiring [ChannelSessionFixture], MergedCustomerAndRemovedTag, HiddenHistory, SocketWorkspaceDeltaSync, SocketWorkspaceOmnichannel, SocketWorkspaceMessageAction, the Poll and RoomPreferencesPush classes, SocketWorkspacePushCursor). Add one TestAccounts.Descriptor(memberId, name) to Fixtures/SessionTestDoubles.cs, or extend NewAccount(params string[] permissions) there, and use SessionHarness where it fits. Keep ChannelSessionFixture as a thin adapter.
  - Why: Set-up only, no assertion changes. The descriptor blocks alone are about 13 lines each. NSubstitute returns a substitute for an IDisposable result by default, so most of the 50 explicit Returns lines can go; keep those whose disposal is asserted.
  - Kept by: all tests stay
- **ui-omni-16** (60 lines). Snapshot/Map builders of Omnichannel.OmnichannelReactionMappingTests, OmnichannelDeliveryStateMappingTests and GroupConversationMapperTests into one builder; and merge InboxFilterHeadlessTests.OnAPhone_RetryIsTallEnoughToTouch into OnAPhone_TheLineAndThePanelAreTallEnoughToTouch
  - Why: Set-up only; the phone test adds one height check to a scene the other already opens. Keep that check.
  - Kept by: all assertions stay
- **ui-room-9** (120 lines). Private Pump()/RunAsync headless scaffolding in Rooms.HeadlessChatSearchFilterTests, HeadlessChatSearchFlowTests, the two other HeadlessChatSearch classes (Offered, Failed), the MuteEndText, DangerConfirm and RoomSharingBlocked headless classes, and the Contacts.ContactsFriendsListView headless class: one helper in Fixtures
  - Why: Copies of about 25-30 lines each; set-up only. The helper must keep to the headless collection rules that Fixtures/HeadlessDispatchGuardTests enforces.
  - Kept by: all tests stay
- **ui-theme-1** (25 lines). Theme.SearchFieldAlignmentHeadlessTests and Theme.FieldFrameHeadlessTests: Detach, Fields/Collect and Show into one helper
  - Why: Copied helpers. The other Theme and Settings tests were all read and should stay as they are.
  - Kept by: all tests stay
  - **Condition:** Detach can be shared as it is. Fields/Collect select differently ('search' against a list of class sets), so the helper needs a predicate. Show differs on purpose: one sets the render scaling, the other the theme variant and the palette, and sets the content after the resources. Leave Show in each class, so the saving is below 25 lines.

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

Build and test `tests/app/Nx.UI.Tests`, and `tests/architecture/Nx.Architecture.Tests`. `Nx.UI.Tests` runs in parts (`scripts/test-in-parts.py`); if memory is short, run the parts one after another.

## Out of scope

- Production code, CI, and which tests a pull request runs (790).
