# 788 — Fewer and shorter tests: portal, connector, contract and architecture tests

> **Type:** test
> **Scope:** tests
> **Depends on:** none. 782 and 783 change portal tests, 753 and 775 connector tests: leave the methods they touch. 753, 762, 764, 765, 772, 774, 775 and 778 to 784 are in flight and add or change tests: leave a class they touch until they are on master, or merge it carefully
> **Declared paths:**
> - `tests/wasm/**`
> - `tests/satellites/**`
> - `tests/contracts/**`
> - `tests/architecture/**`
> - `scripts/test-seconds.json` (only entries of removed classes, if a guard asks for it)

Read the `testing` and `csharp-conventions` skills, and the skill of each area whose tests you change, first.

The owner asked on 2026-12-31 to delete the tests that have no effect, because the test code keeps growing. A test has no effect when no realistic fault of the production code makes it fail, when a named other test fails for every fault it would catch, or when it guards something that no longer exists. Merging and sharing set-up count as much as deleting.

## Items (read at `d49a80e6`, about 2,516 lines)

A second reader defended every test; where they agreed only in part, **Condition** is binding. Line numbers and totals are estimates.

### Delete

- **web-sat-1** (36 lines). Nx.Web.Tests CspGuardTests: Headers_CspKeepsSameOriginStyleAndNoUnsafeInline, Headers_ConnectSrc_IsExactlyTheDecidedString (with regex ConnectSrcDirective), Headers_CspStillAllowsWasmCompilationOnly. Also drop the CSP line inside LegalPagesTests.Headers_KeepCspAndDoNotNoindexLegalPages; the rest of that test stays.
  - Why: All read the same _headers file. The keeper asserts the complete policy string from default-src to form-action, so any changed, added or removed source in style-src, script-src, connect-src, img-src or manifest-src breaks it. The deleted tests assert substrings of that string. This is a security rule, so the keeper must never be weakened. Prompt 728 named ConnectSrc_IsExactly as a cover; the full string contains it.
  - Kept by: CspGuardTests.Headers_OtherDirectivesUnchanged (rename it to say it pins the whole policy)
  - **Condition:** The substring checks on the global policy are covered by the full string. But that string is only searched with Contains. Two removed asserts look at the whole _headers file: DoesNotContain "unsafe-inline" and DoesNotContain "'unsafe-eval'". A second, looser Content-Security-Policy added under a path block such as /privacy/ or /index.html leaves the global line intact, so only those asserts fail. Move both into Headers_OtherDirectivesUnchanged, or assert there that exactly one Content-Security-Policy line exists. After that the three tests and the CSP line in LegalPagesTests can go.
- **web-sat-2** (6 lines). LegalPagesTests.LegalPages_SpellOutOrganizationInFull (2 rows)
  - Why: The repository-wide test scans every committed text file, including both legal pages, for the same abbreviation.
  - Kept by: NamingTests.NoOrgAbbreviation_AnywhereInTheRepository
- **web-sat-5** (4 lines). ThemeTests.Render_ChecksTheStoredChoice
  - Why: The row ("nx.admin.lang", "light", "dark") of the keeper renders through the same path and fails if the stored choice is not read.
  - Kept by: ThemeTests.SecondTab_IsFollowed
- **web-sat-8** (8 lines). DealStagesScreenTests.Navigation_PutsThePageBesideTheTags
  - Why: The keeper asserts the full ordered result of the same NavItem.For call with every permission; it contains "tags", "deal-stages" next to each other. Do NOT delete CrmAccessTests.TheCrm_HoldsCustomersTasksFiguresAndSteps_InThatOrder: it tests NavArea grouping.
  - Kept by: ChannelsNavigationTests.ChannelsItem_SitsBetweenUnitsAndAudit
- **web-sat-20** (36 lines). ZaloConversationMarkerFlusherTests: Flush_CompleteIsGuardedByTheClaimedIntentVersion, HttpTooManyRequests_IsTreatedAsBlock, HttpTextWithStatus_IsBlock_ButABare429InTheMessageIsNot
  - Why: Intent version: let the Row helper default to IntentVersion 3, then the Pin_Direct test, which asserts CompleteMarkerPushAsync, proves the same thing; make sure that it asserts the version argument. 429 rule: the flusher has one branch, ZaloMarkerAccountThrottle.LooksLikeBlock(failure) (confirmed in ZaloConversationMarkerFlusher.cs). The throttle tests cover every form of a block; the flusher tests below cover both sides of the branch.
  - Kept by: Flusher Pin_Direct_CallsApiWithUserThreadType_ThenCompletes, RateLimit_ReleasesRemainingRows*, ApiError_FailsWithRetryDelay*; ZaloMarkerAccountThrottleTests.LooksLikeBlock_*
  - **Condition:** The intent-version test and the HttpRequestException test can go as described. HttpTextWithStatus uses the real shape of a Zalo.Net block, ZaloApiException("HTTP 429 Too Many Requests", null). The throttle tests check that text only on InvalidOperationException. If LooksLikeBlock returned Code == 429 for every ZaloApiException, a real block would count as a failed attempt and only this test would fail. First add two ZaloApiException rows with a null code to the throttle theory: "HTTP 429 Too Many Requests" is a block and "job 14290 failed" is not. Then all three tests can go.
- **web-sat-21** (27 lines). ZaloMarkerAccountThrottleTests: RegisterBlock_Doubles_FromTwoMinutes_CappedAtThirty and Clear_ResetsTheCounter. Then merge the LooksLikeBlock_TooManyRequestsText*, *BareNumber* and *ApiCode429* tests into one theory, keeping every row.
  - Why: The flusher tests drive the same throttle and assert the pause it returns, including the cap at 30 minutes and the reset after a success.
  - Kept by: ZaloConversationMarkerFlusherTests.Flush_SecondConsecutiveBlock_PausesForFourMinutes_CappedAtThirty and Flush_AfterSuccess_ResetsBlockCounter
- **web-sat-22** (13 lines). ZaloBackfillPolicyTests.NextBlockBackoff_Sequence_Is2_4_8_16_30_30Minutes
  - Why: The coordinator test runs six blocked passes and waits for PendingDelay to equal exactly 2, 4, 8, 16, 30 and 30 minutes, which is the same sequence through the real caller.
  - Kept by: ZaloBackfillCoordinatorTests.Blocked_BacksOffExponentially_2_4_8_16_30_30Minutes
- **web-sat-26** (14 lines). ZaloMessageActionTests.InboundMapper_DoesNotEmitRecallOrReactionPayloads_BecauseZaloNetDoesNotSurfaceThem
  - Why: Its premise is no longer true: the mapper now handles customer recalls (ZaloRecallTests has 30 tests). The body maps one plain text message and checks only the version and ClientMessageId, so it says nothing about recall or reaction. The version is asserted elsewhere. ClientMessageId is asserted only here in the Zalo tests (grep), so move Assert.Equal("c1", payload.ClientMessageId) into a mapper test before deleting.
  - Kept by: ZaloInboundMapperTests (payload test at line 68, with the ClientMessageId assertion added) and ZaloRecallTests
- **web-sat-27** (14 lines). ZaloOutboundDeadlineMappingTests: private helper WrapVoidAsync
  - Why: grep finds only its declaration (line 127); nothing calls it.
  - Kept by: not needed: dead helper, no test is lost
- **web-sat-35** (126 lines). WireNamingConventionTests: RemovedIdentityMembers_StayRemoved, RemovedIdentityParallelArrays_StayRemoved, RetiredChatWireMemberNames_StayRetired, RetiredOmnichannelPackets_StayRetired, RemovedUnreadFields_StayRemoved, SyncReplies_ExposeBooleanHasMore and the helper Collect
  - Why: The two golden files list every packet and wire DTO with order:Name:Type, so a re-added packet, DTO or member, or a changed HasMore:Boolean, fails them. A property without an order attribute fails the ProtocolContractGuard tests. One nuance: the deleted tests also stop someone who updates the golden on purpose; after deletion that is left to review of the golden diff. The S2C and C2S naming tests stay.
  - Kept by: WireManifestGoldenTests.WireManifest_MatchesCheckedInGoldenFile, WireDtoManifestGoldenTests.WireDtoManifest_MatchesCheckedInGoldenFile, ProtocolContractGuardTests.AllPackets_HaveUniqueStaticOpCodesAndContiguousExplicitSerializeOrders and WireDtos_HaveContiguousSerializeOrdersAndNoUnmarkedProperties
  - **Condition:** Keep RetiredChatWireMemberNames_StayRetired. It is a rule over all packets and DTOs (no SenderId, AuthorId or Limited), not a record of old types. A new packet with an AuthorId needs a new golden line anyway, so its author regenerates the golden and every keeper passes; only this test fails. The other five tests and Collect name fixed existing types or removed types whose return changes a golden line, so they can go.
- **web-sat-37** (21 lines). OrganizationUnitContractTests.AuditAction_OrganizationUnitValues_AreUniqueAndAfterChannelAccountTokenUpdated
  - Why: wire-dto-manifest.v1.txt lists every name and number of AuditAction and AuditTargetKind, so any renumbering or insertion fails the golden test. The compiler cannot give two names one value without the golden line changing.
  - Kept by: WireDtoManifestGoldenTests.WireDtoManifest_MatchesCheckedInGoldenFile
- **web-sat-38** (62 lines). PortalChannelKindGuardTests: Portal_DoesNotBranchOnChannelKind_OutsideThePresentationTable, Scanner_DetectsRazorShapes, Scanner_DetectsCastAndArgumentShapes_InRazor, Scanner_IgnoresRazorNonComparisons (9 rows). Move Portal_NamesNoPlatformMember_OutsideThePresentationTable into ChannelKindProductionGuardTests and delete the file.
  - Why: The production guard scans the same EnumeratePortalFiles() and has no exception for the presentation table, so it is strictly stronger. The scanner is purely textual, and its shapes (==, !=, is, case, cast, Contains, constructor argument, plain assignment) are rows of the general scanner tests.
  - Kept by: ChannelKindProductionGuardTests.ProductionAssemblies_DoNotBranchOnChannelKind; ChannelKindSwitchGuardTests.ChannelKindUsageScanner_DetectsEveryComparisonShape and ChannelKindUsageScanner_IgnoresPlainAssignments
  - **Condition:** The comparison scan and the scanner rows are covered by the production guard and the general shapes. One thing is not: this test asserts that the file list contains named .cs and .razor files, while the production guard only asserts NotEmpty(portal). If EnumeratePortalFiles stopped returning .razor files, the D15 guard would pass without scanning any page. Move the Contains checks for wasm/Nx.Web/Pages/Channels.razor and one .cs file into the production guard, then delete the rest.
- **web-sat-41** (38 lines). LayerDependencyTests.Satellites_UseOnlySourceGeneratedLogging_NoDirectLogCallsOrCa1873Pragma, with regex DirectLogCallRegex. Move only its CA1873 pragma check into SatelliteLogExceptionTests.
  - Why: The keeper scans the same satellite tree with a wider DirectCallRegex, which also matches .Log( and LoggerMessage.Define. The pragma check is the only part that it lacks.
  - Kept by: SatelliteLogExceptionTests.Satellites_LogCalls_NeverTakeAnException, plus the moved pragma check
- **web-sat-45** (100 lines). NoLineBudgetTests, whole file (ArchitectureTests_ContainNoLineCountBudget, LineBudgetScan_FlagsASyntheticOffender)
  - Why: It scans only the text of tests/architecture/Nx.Architecture.Tests for line-budget wording, so no fault in production code can make it fail. The rule is written in .agents/skills/testing/SKILL.md. What is lost is the automatic reminder for someone who writes such a test again, so this is a judgement call for the coordinator or owner.
  - Kept by: No test. The rule in the testing skill and review.

### Drop rows

- **web-sat-9** (21 lines). RefusalTextTests: AuditLog_Refused_ShowsTheStatusText, GroupSenderAccounts_Refused_ShowsTheStatusText, Routing_Refused_ShowsTheStatusText, AccessToken_Refused_ShowsTheStatusText, QrLogin_Refused_ShowsTheStatusText go from the 5 rows of Refusals to one Fact (RATE_LIMITED). ChannelAccounts_Refused_ShowsTheStatusTextAndForbiddenState keeps FORBIDDEN and RATE_LIMITED. Also merge Routing_MemberListRefusedForNow_ShowsTheStatusText with Routing_MemberListRefused_DisablesTheAddControlAsAFailedStatusDoes into one theory.
  - Why: The reason-to-text mapping is one function (ScreenErrors.ForException, used by RoutingScreen, QrLoginFlow, ChannelAccountsScreen, LoadSequence and ScreenCommand). Every row of it is proved by the two keepers. One row per screen still proves that the screen uses the mapping. About 23 cases fewer.
  - Kept by: RefusalTextTests.Command_Refused_ShowsTheStatusText and ListLoad_Refused_ShowsTheStatusText (all 5 rows)
  - **Condition:** The mapping is one function, but FORBIDDEN is not just another row. The screens have separate IsForbidden branches that make a refusal silent, for example AuditLogScreen 325, DataRequestsScreen 700 and RoutingScreen 541. Copying that filter onto the audit feed, the group sender account list or the routing settings load would hide the error, and only the FORBIDDEN row of that screen's test fails. Keep FORBIDDEN and RATE_LIMITED for AuditLog, GroupSenderAccounts and Routing, as proposed for ChannelAccounts. One row is enough for AccessToken and QrLogin, which have no such branch. The routing member-list merge is fine if both expected values, MembersUnavailable and ErrorKey, stay per row.

### Merge

- **web-sat-4** (13 lines). StaffFilesScreenTests.EveryTextKeyOfTheFiles_IsInBothLanguages
  - Why: The parity test already scans composed and returned keys by prefix (regex CatalogKey). Adding the prefix StaffFile proves the same thing. Check that the literals of all the listed keys match the regex before deleting.
  - Kept by: LocalizationParityTests.CatalogScreens_EveryComposedOrReturnedTextKey_ExistsInBothResx, with StaffFile added to CatalogKey
- **web-sat-6** (35 lines). ChannelManagerAssetsTests, whole file
  - Why: It checks that 12 Channels_Manager_* keys exist in both resx files. Eight are used as L["..."] in razor and are covered by Razor_LocalizerKeys_ExistInBothResx. The other four are NOT covered today: Appoint and Change sit in a ternary (Channels.razor:131), Saved and Removed in Toasts.Show (ChannelManagerDialog.razor:98 and 106), and ResourceLiteral matches only the prefixes Toast_ and State_. So first add Channels_Manager to the ResourceLiteral regex, which reads razor files, then delete the file.
  - Kept by: LocalizationParityTests.Razor_LocalizerKeys_ExistInBothResx (extended ResourceLiteral) and Resx_VietnameseAndEnglish_HaveIdenticalKeySets (identical keys, no blank value)
- **web-sat-7** (12 lines). OrganizationSettingsScreenTests.Resx_AuditKeys42And43_ExistInBothCultures_WithoutTargetPlaceholder (2 rows)
  - Why: Existence of name and sentence for every audit action is covered by the keepers. The only extra fact is that sentences 42 and 43 contain no {0}; move those two assertions into AuditTextTests.
  - Kept by: AuditTextTests.KnownAction_HasItsOwnNameAndSentence and EveryAuditAction_IsKnown, plus the two moved assertions
- **web-sat-11** (55 lines). AccountCheckPageTests: Members_WithARunInProgress_AsksBeforeLeavingThePage_NotOnAChangeOfChoice and Members_WithARunInProgress_AReaderChangesTheFilterFreely_AndIsAskedOnLeaving into one theory on the permissions. The five HtmlRenderer tests share one HtmlAsync<TPage>(address, permissions) helper.
  - Why: Two 37-line bodies that differ only in the permission set (EveryNode.ButStaffRecords against ["*"]). Both permission cases stay as rows.
  - Kept by: the merged theory with both rows
- **web-sat-12** (78 lines). AdminSessionTests: (1) Restore_ServerRejects_ClearsVault + Restore_AuthFails_ClearsStore into one theory; (2) Restore_RotatedTokenWriteFails_StaysSignedInAndFlagsNotice into Restore_RotatedTokenWriteFails_ReconnectPresentsRotatedTokenNotStaleToken; (3) SignIn_RememberWriteFails_StaysSignedInWithNotice into SignOut_AfterFailedWrite_ClearsNotice; (4) ChangePassword_Refused_ShowsTheStatusText, ChangePassword_TooShortForTheOrganization_NamesTheNeededLength and ChangePassword_Conflict_SaysItWasNotSavedAndToSignInAgain use one arrangement helper; (5) the UnavailableConfiguration, InvalidConfiguration and MissingKey tests use a Create(options) overload
  - Why: Each pair repeats the same arrangement up to the last assertions. Every assertion moves into the surviving test, including both the local and the session store in (1). Token storage is security relevant, so no assertion may be dropped.
  - Kept by: the surviving test of each pair, with all assertions moved
- **web-sat-15** (18 lines). ChannelAccountsScreenTests: Poll_ResponseStartedBeforePush_DoesNotRevertPushedRow + Poll_ResponseStartedAfterPush_AppliesServerState into one theory (pushDuringRequest, expected state, attention count). CanReconnect_FacebookDegraded_IsFalse becomes a row of CanReconnect_OnlyWhenDegraded (add a kind argument).
  - Why: Same 18-line arrangement; only the order of the push and the clock step differs, plus the expected values. Both orders stay as rows.
  - Kept by: the merged theories
- **web-sat-16** (48 lines). ZaloMediaSnifferSelectionTests, whole file
  - Why: The avatar test already stores PNG bytes through the same rehost path. Move the assertion that the stored blob type is image/png there. Prompt 728 named Rehost_PngBytes_AreStoredAsImagePng as a cover, so that assertion must move and not vanish.
  - Kept by: ZaloMediaKindTests.Rehost_Avatar_PngBytes_StoredAsImagePng, with the moved assertion
- **web-sat-17** (26 lines). MediaSnifferTests: Sniff_HtmlBody_IsOctetStream, Sniff_EmptyBody_IsOctetStream, Sniff_AdtsAac, Sniff_Mp3FrameSync_StaysMpeg become rows of the Samples table
  - Why: All call the same Sniff(bytes) and compare one content type. The html, empty, two ADTS and 0xFA rows move; the 0xFB row is already in Samples and drops.
  - Kept by: the MediaSnifferTests theory over Samples
- **web-sat-18** (12 lines). MediaRehosterTests.FailedInsert_IsATransientResult_NotAnException
  - Why: Same path as the null row of the keeper. Add its IsTransient and empty ObjectId assertions there.
  - Kept by: MediaRehosterTests.UnsettledOutcome_KeepsTheFileAndLogsItsIds
- **web-sat-19** (15 lines). ZaloMediaKindTests: Rehost_VideoDeclaredButJpegBytes*, Rehost_PhotoDeclaredButMp4Bytes*, Rehost_VoiceDeclaredButPngBytes* into one theory
  - Why: Same body; only the declared kind, the bytes and the expected type differ. All three rows stay.
  - Kept by: the merged theory
- **web-sat-23** (80 lines). ZaloFriendCommandTests: Send_Ok_SetsRowSent into Send_PassesNullGreeting_WhenNoneWasGiven; Processor_WithoutFriendStore_FinishesUndoCommandUnsupported into the *FinishesUnsupportedCommand test as a theory on the kind; Processor_WithFriendStore_RoutesUndoKind into the *RoutesBothKinds test through the existing Processor(...) helper
  - Why: 73 lines of this file sit in identical blocks of 10 or more lines. Same arrangement; only the command kind or the final assertion differs. All Logs_* tests stay (personal data).
  - Kept by: the three surviving tests, with the assertions and kinds moved in
- **web-sat-24** (6 lines). ZaloFriendErrorMapTests: the two LooksLikeBlock_* tests into one theory
  - Why: Same call, different input and expected value.
  - Kept by: the merged theory
- **web-sat-25** (39 lines). ZaloMessageActionTests: the 7 or 8 tests that build the processor themselves use the class's own RunAsync(kind, json); RecallCommand_WithDirectKind_* and SeenCommand_WithDirectKind_* become rows of RecallCommand_CallsUndoOnce* and SeenCommand_CallsSeenOnce*
  - Why: The helper already exists and the repeated setup is the same. The direct and group kinds stay as rows.
  - Kept by: the same tests on RunAsync, and the two theories
- **web-sat-32** (37 lines). MessengerOutboundSenderTests: MissingAccount_FailsAccountNotActive, NonFacebookAccount_FailsAccountNotActive and InactiveAccount_* into one theory; ServerError_IsUnknownOutcomeAndNeverRetried becomes a row of ClientError_IsARefusalOnlyWhenTheErrorCanBeRead (add the status). MessengerOutboundPartsTests.PartMetadata_UsesEachJobId goes; TextPart_SendsOnlyText_NeverReadsTheBlob gets its metadata assertion.
  - Why: The account tests differ only in the returned account. The ServerError test has the same call and assertion with another HTTP status. The file half of PartMetadata is asserted by AttachmentPart_SendsOnlyTheFile_IgnoresBody. FailPending_WithNoClaimedJobs* is not touched.
  - Kept by: the merged theories, AttachmentPart_SendsOnlyTheFile_IgnoresBody and the extended TextPart_SendsOnlyText_NeverReadsTheBlob
- **web-sat-33** (33 lines). ZaloOutboundSenderTests: PdfJob_BytesAreHtml*, ImageJob_BytesArePdf* and PdfJob_Over25MiB* into one theory; ImageJob_SendsTheBytesFromTheBucket*, ImageJob_BucketReadFailure* and VideoAndAudioJobs* use the existing QueueAttachmentJob; ZaloFailure_AfterFourAttempts* becomes a row of ZaloFailure_SchedulesRetry
  - Why: Same arrangement; only bytes, type, size, attempt count and expected code differ. Every case stays as a row.
  - Kept by: the merged theories
  - **Condition:** The mismatch, size and retry theories are fine. Two of the moves onto QueueAttachmentJob would change what is tested, because that helper always stores the blob. ImageJob_BucketReadFailure needs the object to be missing. VideoAndAudioJobs has no object today, which proves that the kind is refused before the bucket is read. Give the helper an option to store nothing and use it for both, or leave these two as they are.
- **web-sat-34** (95 lines). ProtocolContractGuardTests: SharedOpCode_StaysWithinSharedBandAndBindsEveryConstant and the same test for IdentityOpCode, StorageOpCode, ChatOpCode and OmnichannelOpCode into one theory (type, start, end)
  - Why: Five 25-line bodies that differ only in the opcode type and the band limits. Five rows remain, so the wire protection is unchanged.
  - Kept by: the merged theory with 5 rows
- **web-sat-36** (62 lines). ChannelCapabilitiesTableTests: fold Zalo_Row_HasGroups, Facebook_Row_HasNoGroups, Unsupported_HasNoGroups, the 3 *FriendRequests, the 3 *ThreadMarkers, ZaloRow_Mentions_IsTrue, FacebookRow_Mentions_IsFalse, UnsupportedKind_Mentions_IsFalse, Quotes_*, ReplyWindow_Is24HoursOnFacebookOnly, OnlyZaloIsConnectedWithoutAnOfficialInterface and OnlyZaloExpectsSignInsFromOneCountry into the three row tests. Fold Facebook_RejectsSvgVideoAndAudio into Facebook_Attachments_AreFourRulesNoCaption by asserting the exact list of types there.
  - Why: Each is one property of one table row, and the row already has a test. Every flag stays asserted for Zalo, Facebook and the undefined kind. Capabilities_AreImmutable stays; it could go as a compile-time shape, but I left it out.
  - Kept by: ChannelCapabilitiesTableTests.Zalo_Row_IsRecall24h_NoTextCap_QrLinking, Facebook_Row_IsNoRecall_TextCap2000_AccessTokenLinking, UndefinedKind_ReturnsUnsupported_WithNoRecallNoRulesAndNoQrLinking and Facebook_Attachments_AreFourRulesNoCaption
- **web-sat-39** (25 lines). ZaloGroupReceiveStructureTests, whole file (ZaloConnector_CallsNoGroupAdministrationApi)
  - Why: Same text scan and same rule (D16). The keeper scans all of satellites, which is wider. Add CreateGroup, AddUserToGroup, RemoveUserFromGroup, ChangeGroupName, DisperseGroup, UpdateGroupSettings and ChangeGroupOwner to its forbidden list. I did not check that these shorter names are absent from the other satellites; if one is there, scan them only in Nx.Connector.Zalo.
  - Kept by: GroupParticipantsStructureTests.ZaloConnector_HasNoRosterSweepAndNoGroupAdministration, with the seven names added
- **web-sat-40** (75 lines). One privacy scan class with a table (files, forbidden tokens) in place of GroupParticipantsPanelStructureTests (2 tests), ChannelMentionComposerStructureTests.MentionPickerAndDraft_NeverLogOrStoreMemberNames, GroupParticipantsStructureTests.ParticipantFiles_NeverLogOrPersist and ChannelFriendRequestClientStructureTests.PhoneNumber_IsNeverLoggedStoredOrFormattedByTheClient
  - Why: Five loops of "read these files, none contains these tokens". This is a privacy rule: every file and every token must be in the table, and nothing is dropped. The behaviour (nothing logged) cannot be seen from outside. ChannelFriendRequestClientStructureTests keeps its other two tests.
  - Kept by: the new table test, one row per old file and token set
  - **Condition:** A files and tokens table fits only part of these privacy tests. ParticipantNames_AreNeverPersistedByTheLocalStore scans the whole ui/Nx.UI.Storage folder. PhoneNumber_IsNeverLogged also has three regexes (phone ToString, interpolation, exception), a line rule over Core/Models and a scan of the storage folder for FriendRequest. A plain table would drop those, and a new storage file that keeps a phone number would pass. Merge the token loops only, and keep the folder scans and the regex checks as separate tests.
- **web-sat-42** (53 lines). LayerDependencyTests: ServerProjects_RespectCleanArchitectureDag, SatelliteProjects_StayIsolatedFromHostHandlersAndEachOther and ClientProjects_RespectMvvmAndHeadDag call one DagViolations(layers, allowed) helper. SatelliteHttpLibrary_*, SatelliteRuntimeLibrary_* and SatelliteMediaLibrary_* become one theory.
  - Why: Three bodies of 33 or 34 lines with the same loop and different tables, and three 8-line tests with the same two assertions. Every table stays.
  - Kept by: the same tests, with their tables, on the helper
- **web-sat-46** (8 lines). ClientInterfaceNoDefaultMembersStructureTests.EachAssembly_HasInterfacesToScan (4 rows)
  - Why: It only guards the main test against scanning nothing. An Assert.NotEmpty per assembly inside the main test does the same.
  - Kept by: ClientInterfaceNoDefaultMembersStructureTests.Interfaces_DeclareNoDefaultMembers, with Assert.NotEmpty

### Share the set-up (no test goes)

- **web-sat-3** (17 lines). PortalLimitGuardTests: helper PagePath and its file reading
  - Why: It is a copy of PortalAssets.ReadSource in the same project.
  - Kept by: the same PortalLimitGuardTests methods, reading through PortalAssets.ReadSource
- **web-sat-10** (45 lines). MembersAdminScreenTests, MemberExportDialogTests, MemberDialogGateTests: NewClient, LoadedAsync, s_self, s_other (variants in MembersScreenCacheTests and EraseMemberDraftTests)
  - Why: Identical lines in three files, differing only in how many members the client lists.
  - Kept by: the same tests on one MembersTestSupport class
- **web-sat-13** (45 lines). AdminSessionTests, AdminSessionReconnectTests, PrivacyNoticeGateTests: QueueSignIn, Create, AuthOk
  - Why: QueueSignIn has 3 copies (59 lines) and AuthOk 3 copies.
  - Kept by: the same tests on one AdminSessionFixture
- **web-sat-14** (250 lines). All Nx.Web.Tests page tests with a private harness: Services (8 copies), SignInAsync (8), FixedNavigation (8), Enqueue (3), RecordingJs (3), PageRenderer (2), UntilAsync (7), TimerSignalingTimeProvider (2)
  - Why: 608 lines of private helpers counted by grep. CustomerBookHarness and CrmHarness show that the shape works as a base class. The saving is an estimate: some copies register different services and need parameters.
  - Kept by: the same tests on one PortalPageHarness
- **web-sat-28** (130 lines). Private CapturingLogger in ZaloMentionOutbound, MarkerPuller, MarkerFlusher, HistoryCommandHandler, ContentShapeLog, FriendCommand, GroupDirectory and Poll tests; RecordingLogger in ZaloBackfillCoordinator, OutboundTimeout and ConnectorConcurrency tests
  - Why: Nx.Satellites.TestDoubles.CapturingLogger exists. It appends only exception.Message, while the ZaloPoll and BackfillCoordinator copies append the whole exception, so extend the shared one to the full exception text (and an error count) so that the privacy assertions do not get weaker. ZaloLogExceptionTests and MessengerLogExceptionTests keep their own logger because they examine the exception argument.
  - Kept by: the same tests on the shared CapturingLogger
  - **Condition:** Sharing is fine for the string-only copies once the shared logger appends the full exception text and has an error count. Leave the RecordingLogger of ZaloConnectorConcurrencyTests out: ListenerErrorObserver_LogsExceptionTypeOnly_NeverTheMessage asserts Assert.Null(entry.Exception), a privacy check on the exception argument that a list of lines cannot express. It belongs with the two LogException classes that the proposal already keeps.
- **web-sat-29** (260 lines). ZaloOutboundSender, OutboundTimeout, OutboundDeadlineMapping, OutboundParts, OutboundRecovery, OutboundAtMostOnce, MentionOutbound and GroupOutbound tests: the 7 to 8 substitute fields, constructor stubs, sender construction, Queue/QueueJob/NewJob. Same shape for MessengerOutboundSender, OutboundParts, OutboundAttachment and UnsentSend tests.
  - Why: The fields and the account, session and send-started stubs are the same text in the classes read. Queue has 8 copies (122 lines), Job 5 (44), NewJob 3 (41). Estimate: about 200 lines for Zalo and 60 for Messenger.
  - Kept by: the same tests on one ZaloOutboundFixture and one MessengerOutboundFixture
- **web-sat-30** (115 lines). Satellite tests: ConnectorCommandRecord Command(...) (7 classes), Written() (3), WaitForAsync (5), HangAsync (3)
  - Why: 116 + 20 + 48 + 18 lines of near-identical helpers by grep.
  - Kept by: the same tests through TestData.Command and one Wait helper
- **web-sat-31** (18 lines). ZaloFailureLogTests: RefusedLoginAfterTheScan_IsLogged and RefusedScan_LogsWhereItEndedAndNoText build client and handler through one helper
  - Why: About 22 identical lines. Both privacy assertions stay.
  - Kept by: the same two tests
- **web-sat-43** (170 lines). All hand-written "enumerate *.cs without bin and obj" loops in tests/architecture, tests/contracts and tests/wasm (46 places in 29 files), moved to one RepositoryLayout.SourceFiles(...)
  - Why: ChannelKindUsageScanner.EnumerateSourceFiles and CommittableFiles already do this. Some loops use other folders or patterns, so each replacement must return the same file set. Compare the counts before and after, because a scan that finds no file passes silently.
  - Kept by: the same guard tests, each with a non-empty check on its file list
- **web-sat-44** (115 lines). Compose and workflow parsing: Service, EnvironmentKeys and NextServiceLine in DbBackupDeploymentWiringTests, MessengerDeploymentWiringTests and OptionalFeatureDeploymentTests; Job and Workflow (4 copies each) in CiAnalyzerRun, AndroidReleaseBuild, CiDailyReport and CiTestShard tests; Read (11 copies); the shared preamble of three DockerBuildContextStructureTests closure tests as DotnetDockerfiles()
  - Why: Same parsing written again in each class, counted by grep.
  - Kept by: the same tests on ComposeFile, WorkflowFile and DotnetDockerfiles helpers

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

Build and test `tests/wasm/Nx.Web.Tests`, each project of `tests/satellites`, `tests/contracts/Nx.Contracts.Tests` and `tests/architecture/Nx.Architecture.Tests`, and `tests/architecture/Nx.Architecture.Tests`.

## Out of scope

- Production code, CI, and which tests a pull request runs (790).
