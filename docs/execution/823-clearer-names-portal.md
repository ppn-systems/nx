# 823 — Clearer names in the admin portal

**Skills:** `csharp-conventions`, `testing`, `admin-portal`.
**Depends on:** 817 merged. Prompts for the server (816, 822) and the client (819, 820) may run at the same time; 821 waits for this one.

## Why

The owner decided on 2026-12-31 to correct names (classes, methods, namespaces) after the split of the folders, so that a name says what the thing is and one word means one thing in every layer. This prompt holds 66 of the verified renames. The namespaces are already in order since 812 to 821.

## Findings

- The list below was made at `4e37380a` by reading the code, and each entry was checked by a second reader. "Uses" counts the C#, Razor and AXAML files that name it. The file column gives the place after the split; some folders got another name since (`Staff` became `StaffRecords`), so find a type by its name. The namespace in the old name may be shorter than today's.
- If an old name is gone or a new name is taken by now, leave that entry out and say so. Do not add renames of your own: write further ideas in the pull request.

## Decided

1. **Only names change.** No behaviour, no signature (except where the list says so), no text a person reads, no order of members.
2. **Stay as they are:** everything under `contracts/`, wire and packet names, `[PacketHandler("...")]` strings, permission nodes, audit names, reason codes, log event names and ids, `NOTIFY` channels, SQL objects, environment variables, JSON property names, resx keys, `x:Name` values, element ids, CSS classes, routes, browser storage keys.
3. Rename the symbol, not the text: some old names are part of others that stay (`InboundMessageStore`, `MessageStateStore`, `CustomerClosedCard`). Match whole words, then let the compiler decide.
4. The file takes the name of its type (`git mv`), and so do the test class and the double of a renamed type, also where the list does not name them. A renamed file and its content go in the same commit; git still follows it.
5. One commit for each group below.
6. An unknown Razor tag is only the warning RZ10012 and shows nothing at run time: search for the old tags, and the build log must hold no RZ10012.
7. `_Imports.razor` and the guards `PortalLimitGuardTests`, `PeoplePageWordsTests` and `PortalViewModelStructureTests` follow.

## The renames

### Portal: staff records (9)

`StaffStoredValue` changes a component tag. The CSS class and the resx key stay.

| Kind | Old | New | Uses | File after the split |
|:--|:--|:--|--:|:--|
| type | `Nx.Web.ViewModels.Screens.SignInForm` | `GiveSignInForm` | 3 | `wasm/Nx.Web.ViewModels/Screens/Staff/SignInForm.cs` |
| type | `Nx.Web.ViewModels.Screens.SignInGiving` | `GiveSignInRequest` | 3 | `wasm/Nx.Web.ViewModels/Screens/People/SignInGiving.cs` |
| type | `Nx.Web.ViewModels.Screens.StaffAddresses` | `StaffRoutes` | 15 | `wasm/Nx.Web.ViewModels/Screens/Staff/StaffAddresses.cs` |
| type | `Nx.Web.ViewModels.Screens.StaffRevealed` | `StaffRevealedValue` | 2 | `wasm/Nx.Web.ViewModels/Screens/Staff/StaffRevealed.cs` |
| type | `Nx.Web.Components.StaffPresent` | `StaffStoredValue` | 6 | `wasm/Nx.Web/Components/Staff/StaffPresent.razor` |
| member | `Nx.Web.ViewModels.Screens.StaffFigures.IsDate` | `IsAllowedDate` | 3 | `wasm/Nx.Web.ViewModels/Screens/Staff/StaffFigures.cs` |
| member | `Nx.Web.ViewModels.Screens.StaffSecretForm.Entered` | `IsStored` | 6 | `wasm/Nx.Web.ViewModels/Screens/Staff/StaffSecretForm.cs` |
| member | `Nx.Web.ViewModels.Screens.StaffSecretForm.EnteredAfter` | `IsStoredAfterSave` | 3 | `wasm/Nx.Web.ViewModels/Screens/Staff/StaffSecretForm.cs` |
| member | `Nx.Web.ViewModels.Screens.StaffReminderWatch.OpenedAsync` | `EnsureFreshAsync` | 4 | `wasm/Nx.Web.ViewModels/Screens/Staff/StaffReminderWatch.cs` |

### Portal: customers and CRM (23)

The address parameters `person=`, `channel=` and `step=` stay. `Crm` stays on what all CRM pages share. The namespace is `Screens.Crm` after the split, which makes the prefix double.

| Kind | Old | New | Uses | File after the split |
|:--|:--|:--|--:|:--|
| type | `Nx.Web.ViewModels.Screens.CustomerFile` | `CustomerFileReader` | 7 | `wasm/Nx.Web.ViewModels/Screens/Crm/CustomerBook/CustomerFile.cs` |
| type | `Nx.Web.ViewModels.Screens.CustomerBookAddress` | `CustomerBookQuery` | 9 | `wasm/Nx.Web.ViewModels/Screens/Crm/CustomerBook/CustomerBookAddress.cs` |
| type | `Nx.Web.ViewModels.Screens.CrmNames` | `MemberNames` | 17 | `wasm/Nx.Web.ViewModels/Screens/Crm/CrmNames.cs` |
| type | `Nx.Web.ViewModels.Screens.CrmPipelines` | `DealPipelineCatalog` | 13 | `wasm/Nx.Web.ViewModels/Screens/Crm/CrmPipelines.cs` |
| type | `Nx.Web.Components.CrmPipelineText` | `DealPipelineText` | 7 | `wasm/Nx.Web/Components/Crm/CrmPipelineText.cs` |
| type | `Nx.Web.ViewModels.Screens.CrmMoveDraft` | `DealMoveDraft` | 5 | `wasm/Nx.Web.ViewModels/Screens/Crm/CrmMoveDraft.cs` |
| type | `Nx.Web.ViewModels.Screens.CrmCloseDraft` | `DealCloseDraft` | 3 | `wasm/Nx.Web.ViewModels/Screens/Crm/CrmCloseDraft.cs` |
| type | `Nx.Web.ViewModels.Screens.CrmDay` | `CrmDueState` | 6 | `wasm/Nx.Web.ViewModels/Screens/Crm/CrmDay.cs` |
| type | `Nx.Web.ViewModels.Screens.CrmEditor` | `CustomerRecordEditor` | 3 | `wasm/Nx.Web.ViewModels/Screens/Crm/CrmEditor.cs` |
| type | `Nx.Web.ViewModels.Screens.CrmClients` | `CustomerRecordClients` | 2 | `wasm/Nx.Web.ViewModels/Screens/Crm/CustomerRecordScreen.cs` |
| type | `Nx.Web.ViewModels.Screens.CustomerForm` | `CustomerDetailsForm` | 5 | `wasm/Nx.Web.ViewModels/Screens/Crm/CustomerBook/CustomerForm.cs` |
| member | `Nx.Web.ViewModels.Screens.CustomerBookAddress.PersonId` | `AssigneeMemberId` | 4 | `wasm/Nx.Web.ViewModels/Screens/Crm/CustomerBook/CustomerBookAddress.cs` |
| member | `Nx.Web.ViewModels.Screens.CustomerBookAddress.ChannelIds` | `ChannelAccountIds` | 4 | `wasm/Nx.Web.ViewModels/Screens/Crm/CustomerBook/CustomerBookAddress.cs` |
| member | `Nx.Web.ViewModels.Screens.CrmNames.Known` | `NameOf` | 4 | `wasm/Nx.Web.ViewModels/Screens/Crm/CrmNames.cs` |
| member | `Nx.Web.ViewModels.Screens.CrmNames.Of(Guid)` | `NameOrDash` | 6 | `wasm/Nx.Web.ViewModels/Screens/Crm/CrmNames.cs` |
| member | `Nx.Web.ViewModels.Screens.CrmNames.Of(IReadOnlyList<Guid>)` | `NamesOrDashes` | 6 | `wasm/Nx.Web.ViewModels/Screens/Crm/CrmNames.cs` |
| member | `Nx.Web.ViewModels.Screens.CrmPipelines.Steps` | `ActiveStagesOf` | 6 | `wasm/Nx.Web.ViewModels/Screens/Crm/CrmPipelines.cs` |
| member | `Nx.Web.ViewModels.Screens.CrmPipelines.Stage` | `FindStage` | 5 | `wasm/Nx.Web.ViewModels/Screens/Crm/CrmPipelines.cs` |
| member | `Nx.Web.ViewModels.Screens.CrmPipelines.OfStage` | `FindByStage` | 4 | `wasm/Nx.Web.ViewModels/Screens/Crm/CrmPipelines.cs` |
| member | `Nx.Web.ViewModels.Screens.CrmPipelines.Several` | `HasSeveral` | 5 | `wasm/Nx.Web.ViewModels/Screens/Crm/CrmPipelines.cs` |
| member | `Nx.Web.Components.CrmPipelineText.Step` | `Stage` | 3 | `wasm/Nx.Web/Components/Crm/CrmPipelineText.cs` |
| member | `Nx.Web.ViewModels.Screens.CustomerRecordScreen.StepName` | `StageName` | 3 | `wasm/Nx.Web.ViewModels/Screens/Crm/CustomerRecordScreen.cs` |
| member | `Nx.Web.ViewModels.Screens.CustomerRecordScreen.Steps` | `Stages` | 2 | `wasm/Nx.Web.ViewModels/Screens/Crm/CustomerRecordScreen.cs` |

### Portal: people, roles and sign-in accounts (19)

The component gets the suffix View because the view model has the plain name; this removes the full name the component of the group sender has to write today. File names are text in `PortalLimitGuardTests` 130-132 and 135-140 and `PeoplePageWordsTests` 25. `ListsAccounts` and `MemberReading.CanReadAdminList` have the same body; joining them is a separate small clean-up.

| Kind | Old | New | Uses | File after the split |
|:--|:--|:--|--:|:--|
| type | `Nx.Web.ViewModels.Screens.AccountFile` | `AccountFileReader` | 7 | `wasm/Nx.Web.ViewModels/Screens/People/Bulk/AccountFile.cs` |
| type | `Nx.Web.ViewModels.Screens.AccountChecks` | `AccountCheckRules` | 10 | `wasm/Nx.Web.ViewModels/Screens/People/AccountChecks.cs` |
| type | `Nx.Web.ViewModels.Screens.RoleAddresses` | `RoleRoutes` | 3 | `wasm/Nx.Web.ViewModels/Screens/Access/RoleAddresses.cs` |
| type | `Nx.Web.ViewModels.Screens.RoleCode` | `RoleSlug` | 3 | `wasm/Nx.Web.ViewModels/Screens/Access/RoleCode.cs` |
| type | `Nx.Web.ViewModels.Screens.EraseMemberDraft` | `MemberEraseDraft` | 3 | `wasm/Nx.Web.ViewModels/Screens/People/Dialogs/EraseMemberDraft.cs` |
| type | `Nx.Web.ViewModels.Screens.ProvisionDraft` | `MemberProvisionDraft` | 9 | `wasm/Nx.Web.ViewModels/Screens/People/Dialogs/ProvisionDraft.cs` |
| type | `Nx.Web.Components.EditMemberDialog` | `MemberEditDialogView` | 2 | `wasm/Nx.Web/Components/People/Dialogs/EditMemberDialog.razor` |
| type | `Nx.Web.Components.ProvisionMemberDialog` | `MemberProvisionDialogView` | 3 | `wasm/Nx.Web/Components/People/Dialogs/ProvisionMemberDialog.razor` |
| type | `Nx.Web.Components.ResetPasswordDialog` | `MemberPasswordResetDialogView` | 2 | `wasm/Nx.Web/Components/People/Dialogs/ResetPasswordDialog.razor` |
| type | `Nx.Web.Components.EraseMemberDialog` | `MemberEraseDialogView` | 2 | `wasm/Nx.Web/Components/People/Dialogs/EraseMemberDialog.razor` |
| type | `Nx.Web.Components.ExportMemberDialog` | `MemberExportDialogView` | 1 | `wasm/Nx.Web/Components/People/Dialogs/ExportMemberDialog.razor` |
| type | `Nx.Web.Components.MemberRolesDialog` | `MemberRoleAssignmentDialogView` | 1 | `wasm/Nx.Web/Components/People/Dialogs/MemberRolesDialog.razor` |
| type | `Nx.Web.Components.GroupSenderRequestDialog` | `GroupSenderRequestDialogView` | 2 | `wasm/Nx.Web/Components/GroupSenderRequestDialog.razor` |
| type | `Nx.Web.ViewModels.Screens.SessionsScreen` | `DeviceSessionsScreen` | 8 | `wasm/Nx.Web.ViewModels/Screens/People/SessionsScreen.cs` |
| type | `Nx.Web.ViewModels.Screens.SessionRevokeFailure` | `DeviceSessionRevokeFailure` | 4 | `wasm/Nx.Web.ViewModels/Screens/People/SessionRevokeFailure.cs` |
| member | `Nx.Web.ViewModels.Screens.AdminRights.ListsAccounts` | `CanListAccounts` | 5 | `wasm/Nx.Web.ViewModels/Screens/AdminRights.cs` |
| member | `Nx.Web.ViewModels.Screens.AdminRights.ReadsStaff` | `CanReadStaffRecords` | 5 | `wasm/Nx.Web.ViewModels/Screens/AdminRights.cs` |
| member | `Nx.Web.ViewModels.Screens.AdminRights.ManagesStaff` | `CanManageStaffRecords` | 8 | `wasm/Nx.Web.ViewModels/Screens/AdminRights.cs` |
| member | `Nx.Web.ViewModels.Screens.MembersScreen.TypeAsync` | `SetFilterAsync` | 2 | `wasm/Nx.Web.ViewModels/Screens/People/MembersScreen.cs` |

### Portal: everything else (15)

`Server:Unavailable` and the other configuration keys stay; `Program.cs` fills the properties by hand. `PrivacyNoticeVersionStructureTests` uses the version.

| Kind | Old | New | Uses | File after the split |
|:--|:--|:--|--:|:--|
| type | `Nx.Web.ViewModels.Screens.AnnouncementDraftForm` | `AnnouncementDraft` | 2 | `wasm/Nx.Web.ViewModels/Screens/Organization/AnnouncementDraftForm.cs` |
| type | `Nx.Web.ViewModels.Screens.ConnectPhase` | `AccessTokenConnectPhase` | 4 | `wasm/Nx.Web.ViewModels/Screens/Omnichannel/Linking/AccessTokenConnectFlow.cs` |
| type | `Nx.Web.ViewModels.Screens.ConnectField` | `AccessTokenConnectField` | 3 | `wasm/Nx.Web.ViewModels/Screens/Omnichannel/Linking/AccessTokenConnectFlow.cs` |
| type | `Nx.Web.ViewModels.Abstractions.PortraitLoad` | `PortraitLoadResult` | 5 | `wasm/Nx.Web.ViewModels/Abstractions/IPortraitScript.cs` |
| parameter | `Nx.Web.ViewModels.Abstractions.IServerKeyStore.GetAsync/SaveAsync/ForgetAsync parameter serverKey` | `hostKey` | 4 | `wasm/Nx.Web.ViewModels/Abstractions/IServerKeyStore.cs` |
| member | `Nx.Web.ViewModels.Screens.AgentReadiness.SharesByItself (also RoutingScreen.SharesByItself)` | `AssignsAutomatically` | 4 | `wasm/Nx.Web.ViewModels/Screens/Omnichannel/AgentReadiness.cs` |
| member | `Nx.Web.ViewModels.ReturnAddress.SignedIn` | `TakeAfterSignIn` | 4 | `wasm/Nx.Web.ViewModels/ReturnAddress.cs` |
| member | `Nx.Web.ViewModels.Screens.ListLoad.Arrived` | `MarkLoaded` | 3 | `wasm/Nx.Web.ViewModels/Screens/ListLoad.cs` |
| member | `Nx.Web.ViewModels.Screens.RateLimitPause.Refused` | `IsRateLimited` | 4 | `wasm/Nx.Web.ViewModels/Screens/Crm/CustomerBook/RateLimitPause.cs` |
| member | `Nx.Web.ViewModels.Screens.AuditLogScreen.PickTarget` | `IsPickingTarget` | 3 | `wasm/Nx.Web.ViewModels/Screens/AuditLog/AuditLogScreen.cs` |
| member | `Nx.Web.ViewModels.Screens.AnnouncementsScreen.PendingWithdraw` | `IsPendingWithdrawal` | 2 | `wasm/Nx.Web.ViewModels/Screens/Organization/AnnouncementsScreen.cs` |
| member | `Nx.Web.ViewModels.Configuration.ServerOptions.Unavailable` | `IsUnavailable` | 5 | `wasm/Nx.Web.ViewModels/Configuration/ServerOptions.cs` |
| member | `Nx.Web.ViewModels.Configuration.StorageOptions.Unknown` | `IsUnavailable` | 6 | `wasm/Nx.Web.ViewModels/Configuration/StorageOptions.cs` |
| member | `Nx.Web.ViewModels.Session.PrivacyNoticeText.Version` | `CurrentVersion` | 6 | `wasm/Nx.Web.ViewModels/Session/PrivacyNoticeText.cs` |
| member | `Nx.Web.ViewModels.Screens.MemberSearch.Start (private; found while checking)` | `StartAsync` | 1 | `wasm/Nx.Web.ViewModels/Screens/People/MemberSearch.cs` |

## Glossary (for reading the list; no rename beyond it)

| Word | Meaning | Do not use for it |
|:--|:--|:--|
| Room | an internal chat | conversation |
| Conversation | one customer thread in the inbox | room (exceptions: `ConversationLabel*`, fixed by the wire, and the client's shared list item) |
| Contact | the stored identity of an outside customer: name, phone, merge | friend. Wire names `SyncContacts` and `FriendContactWire` stay |
| Customer | that contact as care and sales see it | |
| Friendship | two members of the organization | contact relationship |
| Member | an account of the organization | user, employee, colleague |
| Staff record, person | the personnel file, with or without an account; one entry of the joined list | member |
| Agent | a member who answers customers. `AgentAvailability` is whether they take work | agent status |
| Assignee | the member in charge of a conversation or customer | person |
| ChannelMessage, ChannelPoll, ChannelFriend... | things on a customer channel. The bare word means internal chat | the prefix Omni |
| Deal, Stage | a deal stands on a stage; a deal is closed, not a customer | step (allowed in visible text) |
| Tag, Label | a tag is the organization's mark, a label is a member's own | each other |
| Phone | a customer's phone number, so that personal data shows in the code | handle |
| Slug | the identifier of a role | code |
| Sign-in | a member enters. QrLogin only for linking a channel account | login |
| StorageObject, StoredObject, Attachment, StaffFile, library file | database row, bytes in the bucket, file on a message, file of a record, file as the portal lists it. Real differences | |
| Follow-up, Task | server and socket say follow-up, app and portal say task (the owner's word in D12). Each side is consistent | |
| WriteStatus, WriteResult | what a store did with a write | UpsertResult |
| Result, Outcome | the server uses mostly Result, the socket library Outcome, for an answer with a status. No mass rename; new code follows its layer | Write, Added, Granted for an answer |
| Require...Async | checks the caller and returns a status | Gate |
| Issue... | hands out a short-lived link and writes an audit row | Get |
| Dialog | a window over the page | Modal |
| Fake..., InMemory..., Recording... | stand-in with behaviour, whole store, records calls | suffix Fake or Double |

## Tasks

1. One group after the other: rename, build the projects concerned with `-c Release`, commit.
2. Then what no compiler sees: search the whole tree outside `docs/execution/` for each old name as a whole word: comments, `DeadMemberAllowList.cs`, `WireHandlerParityTests.cs`, other guards that hold names as strings, `scripts/test-seconds.json` (keep the mark `serial`), `.agents/`, `docs/`. A guard that lists files or names must still find them.
3. Correct a doc comment that repeats the old idea next to a renamed type.

## Declared paths

`wasm/**`, `tests/wasm/**`. Plus: `tests/**` where a renamed name is used, `scripts/test-seconds.json`, `.agents/**` and `docs/**` (not `docs/execution/` apart from this file) only for a renamed name.

## Constraints

- No test is deleted, skipped or loosened; the number of tests before and after is the same (state it).
- No migration script, no contract file, no golden file, no package changes.

## Definition of done

- [ ] Every entry of the list is done, or left out with a reason
- [ ] No old name is left as a whole word outside `docs/execution/`, except where decided 2 keeps it (list those)
- [ ] The golden wire files and the schema snapshot are unchanged
- [ ] `Nx.Web.Tests` passes, and `wasm/Nx.Web/e2e/smoke.mjs` runs green on the final code (plain)
- [ ] The architecture tests pass; `python3 .agents/check_instructions.py` reports nothing that the base commit does not (issue 1088)
