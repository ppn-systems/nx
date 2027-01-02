# 854 — One check for an active caller with a right, one rule after a commit

> **Type:** refactor
> **Scope:** `server`
> **Depends on:** nothing. 848, 849, 851, 855, 856 and 857 run at the same time; merge `origin/master` when told.
> **Declared paths:**
> - `server/Nx.Application/**`, except `Omnichannel/Accounts/**` (848 works there) and `Identity/DataSubjects/**`
> - `server/Nx.Domain/Omnichannel/Routing/**`, `server/Nx.Domain/Identity/**/EffectivePermissionSet.cs`
> - `server/Nx.Infrastructure/Persistence/Omnichannel/**`, `server/Nx.Handlers/**`: only the places part 2 names
> - `server/Nx.Host/Composition/**`: only what a deleted class or a changed constructor needs
> - `tests/server/**`, `tests/architecture/Nx.Architecture.Tests/**`
> - `.agents/skills/{identity-and-privacy,omnichannel,chat-rules}/**`

**Skills:** `identity-and-privacy`, `omnichannel`, `chat-rules`, `testing`, `csharp-conventions`.

## Context

The owner asked on 2027-01-02 for a second round of refactoring: clear names, one place for one thing, a project that is easy to extend. Seven readers went through the repository at `27fb6de8a`, and a second reader checked every proposal in the code. The check of who asks is security code that stands in many copies, so a new service can take the wrong one.

## Work

Lines and numbers are those of `27fb6de8a`; find a member by its name. Where "What is wrong" and "Do" differ, "Do" holds. One commit for each part.

### 1. One check 'active caller with this right' under seven names and two answers (SC-05)

**What is wrong.** (1) CallerAccessGuard.RequirePermissionAsync, (2) RoutingAccessGuard.RequirePermissionAsync and (3) the static OmnichannelAccess.RequirePermissionAsync are the same call; RoutingAccessGuard is a whole class around one forward, used by two services that hold IMemberDirectoryReader anyway (AgentAvailabilityService.cs:33-36, RoutingSettingsService.cs:27-28). (4) Private GateAsync in EgressProxyService.cs:222 and RoomAdministrationService.cs:314, RequirePermissionAsync and GateChangeAsync in DealService.cs:498-512: prompt 822 renamed Gate to Require but left these. (5) Five private 'static OpStatus Guard(RequestContext)' with the same body and another node: FileLibraryService:274, StorageUsageService:137, AnnouncementService:221, OrganizationSettingsService:216, OrganizationUnitService:334. (6) The empty-identity test followed by HasPermission written out again in MemberAdminService, DataSubjectService and FileDeletionService; the test 'OrganizationId.IsEmpty || MemberId.IsEmpty' stands 27 times in Nx.Application. (7) StaffRecordService.cs:510 and StaffFileService.cs:248 both own MayRead and MayManage. Answers differ for an inactive caller: CallerRoomAccessGuard.cs:52 says Forbidden, OmnichannelAccess.cs:37 and ConversationLabelService.cs:59 (also chat) say Unauthorized. The base check OrganizationMemberValidator is in Nx.Application.Chat though Omnichannel and Storage use it, and StorageService takes its caller check from a class named CallerRoomAccessGuard.

**Checked by a second reader.** The duplicates are real: RoutingAccessGuard is one forward, five identical Guard methods, MayRead/MayManage twice, a base check in the Chat namespace used by Omnichannel. But renaming CallerAccessGuard (33 files), CallerRoomAccessGuard (17) and OmnichannelAccess (14) costs most of the 73 files and removes no duplicate. ConversationAccess beside IRoomAccessStore and RoomAccessCheck is not clearer.

**Do.** New server/Nx.Application/Access/CallerAccess.cs (internal static): RequirePermission(context, node), the synchronous check from the connection's snapshot; RequireActivePermissionAsync(members, context, node), today's OmnichannelAccess.RequirePermissionAsync; GetActiveCallerAsync, moved from OrganizationMemberValidator. Delete RoutingAccessGuard and the five Guard methods, and point GateAsync/GateChangeAsync to it under Require names. OrganizationMemberValidator keeps only the target checks and stays in Chat. Add StaffRecordAccess (MayRead, MayManage, MayReveal) for the two staff services. No rename of the three guard classes, no change of any answer or any added or removed read. About 35 files. The Unauthorized/Forbidden difference is an own later decision.

**Mind.** Security code: no check may become weaker. Identity and storage services today trust the permission snapshot of the connection without a read; keep that, do not silently add or drop reads. OmnichannelCallerGateTests and OrganizationMemberValidatorTests guard the behaviour. 73 counts every file that names one of the five types, tests included; most change one word.

### 2. 'May see every conversation' is spelled as the assign permission in 19 places (SC-13)

**What is wrong.** HasPermission(Permissions.OmnichannelConversationAssign) stands for two different questions. May assign: ConversationAssignmentService, ConversationMarkerService. Sees everything: CallerAccessGuard.cs:42 (AppliesVisibility, an instance method kept only for its call sites, with a CA1822 suppression), OmnichannelAccess.cs:54, MediaAccess.cs:58, ContactService.cs:114, TagService.cs:311, CustomerBookService.cs:78, CustomerListService.cs:114 and 155, FollowUpService.cs:339, 359, 381, PostgresFollowUpStore.cs:474-475, ConnectionGroupMembership.cs:162 and 189, ConversationAudienceFanOut.cs:174. CustomerBookService.Transfer.cs:91 uses it for the right to export.

**Checked by a second reader.** True: one permission answers two questions in Application, Infrastructure and Handlers, and AppliesVisibility is an instance method with a CA1822 suppression kept only for call sites.

**Do.** Extension SeesEveryConversation(this EffectivePermissionSet) in Nx.Domain/Omnichannel/Routing/VisibilityPolicy.cs for the 'sees' places. Leave as the plain permission: ConversationAssignmentService, ConversationMarkerService (may assign), TagService.cs:99 and 129 and DealService.cs:300 and 476 (may manage shared setup), CustomerBookService.Transfer.cs:35 and 91 (transfer rights), and the [RequirePermission] attributes. Look at EffectivePermissionSet.cs:270 too, which neither list names. HasAssign becomes MayAssign; delete AppliesVisibility.

**Mind.** Each place must be sorted by its meaning, not by search and replace. Same result today.

### 3. Best-effort publish after a commit: 24 hand-made try/catch blocks with three rules about cancellation (SC-09)

**What is wrong.** The same block (SuppressMessage CA1031, try, catch, log) is in ConversationEventPublisher (3), RoutingEventPublisher (4), InboundMessageFanOut (7), TagService.cs:322 and 339, ContactService.cs:228 and 252, QuickReplyService.cs:279, DealService.cs:568, DealPublishing.cs:30, FollowUpService.cs:405, ConversationMarkerService.cs:168, OrganizationUnitService.cs:367, MemberAccountService.cs:201. Rules: FollowUpService passes CancellationToken.None ('Committed: the publish is not cancelled with the request'); ConversationEventPublisher passes the caller's token and logs the cancellation; RoutingEventPublisher, TagService, ContactService, QuickReplyService, DealService and DealPublishing pass the caller's token and let the cancellation out. In the last group a request cancelled after the commit throws although the change is stored, and nobody is told. ConversationEventPublisher and RoutingEventPublisher each have PublishConversationChangedAsync and PublishConversationRemovedAsync with the same body.

**Checked by a second reader.** True: FollowUpService uses CancellationToken.None, ConversationEventPublisher swallows cancellation, RoutingEventPublisher and others let it out. The notifiers themselves already swallow every exception, so what escapes today comes from the store read before the publish. Chat already passes None after a commit (RoomAdministrationService), so the rule exists.

**Do.** Internal static AfterCommit.PublishAsync(Func<CancellationToken, Task>, Action<Exception>) in server/Nx.Application/Internal: always CancellationToken.None, swallows all but OutOfMemoryException. Use it in the request services named, including OrganizationUnitService and MemberAccountService. RoutingEventPublisher takes ConversationEventPublisher for the changed and removed events. InboundMessageFanOut stays as it is. One test per service: the caller's token is cancelled after the store write and the publish still happens.

**Mind.** Behaviour changes in the group that lets the cancellation out: intended, needs one test per service kind. During host stop a publish may run a little longer; the token source behind the request was not traced further than PacketContext.

## Constraints

- Behaviour stays as it is, except where a part says that a fault is repaired. A repaired fault gets a test that fails without the repair.
- No packet, opcode, stored value, text a person reads, environment variable or applied migration changes unless a part says so.
- Wrong: a wrapper, alias or second name that keeps the old form alive beside the new one.
- Wrong: widening a part because more could be improved. Write further ideas in the pull request.
- A part whose evidence no longer holds is left out, and the pull request says why.
- No test is deleted or weakened unless a part says so. Instructions in `.agents/skills` that become wrong are corrected in the same pull request.
- Security: no check becomes weaker, no answer to a refused caller changes, no read of the store is added or dropped in parts 1 and 2. The pull request holds a table of every method whose check was moved, with the check before and after.
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue, not an ad-hoc change.

## Definition of done

- [ ] Each part is done as written, or the pull request names what was left out and why
- [ ] Every moved check has a test that refuses a caller without the right; existing ones are named, missing ones added
- [ ] Part 3: for each service a test cancels the token of the caller after the write and the publish still happens
- [ ] The test projects of every changed project and the architecture tests pass on the final code; the pull request names what only CI can run
- [ ] No new member, type or file is unused, and no old name is left: `git grep` for each name that went finds nothing outside `docs/execution/`

## Verification

Build each changed project and run its test project with `-c Release`, one command at a time, then `tests/architecture/Nx.Architecture.Tests`. Without Docker add `--filter "Category!=Integration"` and say so.

## Out of scope

- The other parts of this round; they have prompts of their own. Everything under `wasm/` and `tests/wasm/` unless a part names a file there.
