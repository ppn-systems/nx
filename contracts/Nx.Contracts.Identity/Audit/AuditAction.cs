// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Contracts.Identity.Audit;

/// <summary>
/// Append-only audit action recorded for identity and session lifecycle events.
/// </summary>
public enum AuditAction : byte
{
    /// <summary>No action (used as "any" in filters).</summary>
    None = 0,

    /// <summary>One or more device sessions were revoked.</summary>
    SessionRevoked = 3,

    /// <summary>Retired token reuse was detected and triggered session revocation.</summary>
    TokenReuseDetected = 4,

    /// <summary>A pre-provisioned member completed password sign-in.</summary>
    PasswordSignInSucceeded = 6,

    /// <summary>A member changed their own password.</summary>
    PasswordChanged = 7,

    /// <summary>An organization administrator pre-provisioned a member account.</summary>
    MemberProvisioned = 8,

    /// <summary>An organization administrator created or updated a custom RBAC role.</summary>
    CustomRoleUpserted = 9,

    /// <summary>An organization administrator deleted a custom RBAC role.</summary>
    CustomRoleDeleted = 10,

    /// <summary>An organization administrator updated a member's assigned RBAC roles.</summary>
    MemberRolesUpdated = 11,

    /// <summary>An organization and initial owner were bootstrapped on the server.</summary>
    OrganizationBootstrapped = 12,

    /// <summary>An organization administrator disabled a member account.</summary>
    MemberDisabled = 13,

    /// <summary>An organization administrator re-enabled a disabled member account.</summary>
    MemberEnabled = 14,

    /// <summary>An organization administrator edited a member's display name or email.</summary>
    MemberUpdatedByAdmin = 15,

    /// <summary>An organization administrator reset a member's password.</summary>
    PasswordResetByAdmin = 16,

    /// <summary>An administrator appointed or replaced the manager of a channel account.</summary>
    ChannelAccountManagerSet = 17,

    /// <summary>An administrator cleared the manager of a channel account.</summary>
    ChannelAccountManagerCleared = 18,

    /// <summary>An administrator connected (or reconnected) a Facebook Page channel account.</summary>
    ChannelAccountConnected = 19,

    /// <summary>An administrator disconnected a Facebook Page channel account.</summary>
    ChannelAccountDisconnected = 20,

    /// <summary>An administrator re-logged a Zalo account in, replacing its session.</summary>
    ChannelAccountRelogin = 21,

    /// <summary>An administrator replaced the access token of a connected Facebook Page account.</summary>
    ChannelAccountTokenUpdated = 22,

    /// <summary>A password sign-in was rejected for the organization; the actor is the member when the address matched one, otherwise unset.</summary>
    PasswordSignInFailed = 23,

    /// <summary>Repeated failures locked sign-in for an account key temporarily (automatic, not an administrator action).</summary>
    SignInLockedOut = 24,

    /// <summary>An auditor listed non-member channels in read-only oversee mode.</summary>
    ChatOverseeRoomsListed = 25,

    /// <summary>An auditor read a page of a non-member channel's history in read-only oversee mode.</summary>
    ChatOverseeRoomRead = 26,

    /// <summary>An agent merged one or more omnichannel contacts into a surviving contact.</summary>
    ContactsMerged = 27,

    /// <summary>A room moderator or administrator recalled another member's message.</summary>
    ChatMessageRemovedByModerator = 29,

    /// <summary>An administrator created an organization unit and its managed room.</summary>
    OrganizationUnitCreated = 31,

    /// <summary>An administrator renamed an organization unit.</summary>
    OrganizationUnitUpdated = 32,

    /// <summary>An administrator deleted an organization unit (its room is archived).</summary>
    OrganizationUnitDeleted = 33,

    /// <summary>An administrator changed the assigned members of an organization unit.</summary>
    OrganizationUnitMembersChanged = 34,

    /// <summary>An administrator requested a member data export.</summary>
    DataSubjectExportRequested = 35,

    /// <summary>A member data export zip was generated.</summary>
    DataSubjectExportGenerated = 36,

    /// <summary>An administrator obtained a download URL for a member data export.</summary>
    DataSubjectExportDownloaded = 37,

    /// <summary>A member's personal data was irreversibly erased (messages stay anonymised).</summary>
    MemberErased = 38,

    /// <summary>A customer contact's personal data was irreversibly erased.</summary>
    ContactErased = 39,

    /// <summary>An erasure request was blocked by an organization legal hold.</summary>
    DataSubjectRequestBlocked = 40,

    /// <summary>An administrator requested the erasure of a member's or customer contact's personal data.</summary>
    DataSubjectErasureRequested = 41,

    /// <summary>An administrator turned typing indicators and read receipts on for the organization.</summary>
    ChatReceiptsEnabled = 42,

    /// <summary>An administrator turned typing indicators and read receipts off for the organization.</summary>
    ChatReceiptsDisabled = 43,

    /// <summary>A group sender's identity was irreversibly anonymised; messages stay.</summary>
    GroupSenderErased = 44,

    /// <summary>An agent started a find-by-phone lookup on a channel account.</summary>
    FriendLookupStarted = 45,

    /// <summary>An agent started a friend request on a channel account.</summary>
    FriendRequestStarted = 46,

    /// <summary>An agent asked to withdraw a sent friend request.</summary>
    FriendRequestWithdrawn = 47,

    /// <summary>A lookup, friend request or withdrawal was refused by the daily cap, the cooldown or the account pause.</summary>
    FriendAttemptRefused = 48,

    /// <summary>The replacement of a rotated session token was given out again within the overlap window.</summary>
    SessionTokenReissued = 49,

    /// <summary>A conversation tag was created.</summary>
    TagCreated = 50,

    /// <summary>A conversation tag was renamed or recoloured.</summary>
    TagChanged = 51,

    /// <summary>A conversation tag was archived.</summary>
    TagArchived = 52,

    /// <summary>An archived conversation tag was restored.</summary>
    TagRestored = 53,

    /// <summary>A shared (organization) quick reply was created.</summary>
    QuickReplyCreated = 54,

    /// <summary>A shared (organization) quick reply was changed.</summary>
    QuickReplyChanged = 55,

    /// <summary>A shared (organization) quick reply was deleted.</summary>
    QuickReplyDeleted = 56,

    /// <summary>A member changed whether another member receives customers.</summary>
    AgentAvailabilityChanged = 57,

    /// <summary>An egress proxy was created.</summary>
    EgressProxyCreated = 58,

    /// <summary>An egress proxy was changed.</summary>
    EgressProxyChanged = 59,

    /// <summary>An egress proxy was deleted.</summary>
    EgressProxyDeleted = 60,

    /// <summary>The egress proxy of a channel account was assigned or removed.</summary>
    ChannelAccountProxyChanged = 61,

    /// <summary>An administrator appointed or demoted a room owner.</summary>
    RoomRoleChangedByAdministrator = 63,

    /// <summary>An administrator added a member to a channel.</summary>
    RoomMemberAddedByAdministrator = 64,

    /// <summary>An administrator removed a member from a channel.</summary>
    RoomMemberRemovedByAdministrator = 65,

    /// <summary>An administrator closed or reopened a channel.</summary>
    RoomClosedStateChanged = 66,

    /// <summary>An administrator opened the member list of a private channel.</summary>
    PrivateRoomMembersViewed = 67,

    /// <summary>The organization's storage limit was set, changed or removed.</summary>
    StorageLimitChanged = 68,

    /// <summary>The organization was renamed (the row carries no name).</summary>
    OrganizationRenamed = 69,

    /// <summary>The organization logo was set, replaced or removed.</summary>
    OrganizationLogoChanged = 70,

    /// <summary>An announcement was created (the row carries no title or text).</summary>
    AnnouncementCreated = 71,

    /// <summary>A planned announcement was corrected.</summary>
    AnnouncementChanged = 72,

    /// <summary>An announcement was ended or withdrawn.</summary>
    AnnouncementEnded = 73,

    /// <summary>An administrator changed the organization's sign-in rules.</summary>
    SignInRulesChanged = 74,

    /// <summary>
    /// A room's history was cleared for every member: by its owner or an organization administrator, in a direct chat by either
    /// of its two members.
    /// </summary>
    RoomHistoryClearedForEveryone = 75,

    /// <summary>A room owner or an organization administrator dissolved a room.</summary>
    RoomDeleted = 76,

    /// <summary>A step of the sales plan was created, changed, archived, restored or moved in the order.</summary>
    DealStagesChanged = 77,

    /// <summary>The customer list was saved as a file, full phone numbers included (the row carries counts and filter kinds only).</summary>
    CustomerListExported = 78,

    /// <summary>Customers were added from a file (the row carries the number added only).</summary>
    CustomersImported = 79,

    /// <summary>A pipeline of deals was created, changed, archived, restored, made default or given to other members.</summary>
    DealPipelinesChanged = 80,

    /// <summary>A staff record was created.</summary>
    StaffRecordCreated = 82,

    /// <summary>A staff record was changed (the row names fields or the kind of row, never a value).</summary>
    StaffRecordChanged = 83,

    /// <summary>A protected value of a staff record was opened (the row says which, never the value).</summary>
    StaffValueRevealed = 84,

    /// <summary>A staff record was deleted.</summary>
    StaffRecordDeleted = 85,

    /// <summary>The retention term of staff records was set, changed or removed.</summary>
    StaffRetentionChanged = 86,

    /// <summary>A file was added to a staff record (the row names the file and its kind, never its name).</summary>
    StaffFileAdded = 90,

    /// <summary>A link to look at a file of a staff record was given.</summary>
    StaffFileOpened = 91,

    /// <summary>A link to save a file of a staff record was given.</summary>
    StaffFileDownloaded = 92,

    /// <summary>A file of a staff record was changed (the row names fields and kinds).</summary>
    StaffFileChanged = 93,

    /// <summary>A file of a staff record was deleted.</summary>
    StaffFileDeleted = 94,

    /// <summary>A reminder of a staff record was hidden for a while or shown again.</summary>
    StaffReminderChanged = 95,

    /// <summary>A vote was sent to a poll of a channel group (ids and codes only, never the question, an option or the choice).</summary>
    ChannelPollVoted = 96,

    /// <summary>A poll of a channel group was asked to end.</summary>
    ChannelPollEnded = 97,

    /// <summary>A poll was asked to be created in a channel group.</summary>
    ChannelPollCreated = 98,

    /// <summary>A poll act was refused by a limit or a pause (the row carries the refusal code).</summary>
    ChannelPollActionRefused = 99,

    /// <summary>A received friend request was asked to be accepted (ids only).</summary>
    FriendInviteAccepted = 100,

    /// <summary>A received friend request was asked to be declined (ids only).</summary>
    FriendInviteDeclined = 101,

    /// <summary>A card of a received friend request was closed without asking the provider (ids only).</summary>
    FriendInviteDismissed = 102,

    /// <summary>A page of the file library was shown (the row carries the filters as ids and counts).</summary>
    FileListViewed = 103,

    /// <summary>Links to the originals of one sender's files were given, or refused by the hour's limit.</summary>
    FileLinksGiven = 104,

    /// <summary>A link to look at one file of the library was given.</summary>
    FileOpened = 105,

    /// <summary>A link to save one file of the library was given.</summary>
    FileDownloaded = 106,

    /// <summary>A file of a chat message was deleted by an administrator, or the hour's limit of deletions was reached.</summary>
    FileDeleted = 107,

    /// <summary>The figures of the file library were shown.</summary>
    FileFiguresViewed = 108,

    /// <summary>The warning shown before a sign-in of a channel account was accepted (the row carries the platform, the version of the text and the id of a known account).</summary>
    ChannelAccountWarningAccepted = 109,
}
