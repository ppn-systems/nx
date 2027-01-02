// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Infrastructure.Persistence;

/// <summary>
/// Compile-time SQL fragments for enum-valued integer columns. Each constant is named
/// <c>&lt;EnumTypeName&gt;&lt;MemberName&gt;</c> and holds the member's decimal value, so SQL text reads
/// <c>m.status = {MemberStatusActive}</c> instead of a bare integer. A unit test pins every value to its C# enum member;
/// they are <c>const string</c> so interpolating them into a <c>const</c> SQL statement yields identical text with no
/// runtime formatting. Persisted values must never be renumbered.
/// </summary>
internal static class SqlEnumValues
{
    public const string OrganizationStatusActive = "1";

    public const string MemberStatusInvited = "1";
    public const string MemberStatusActive = "2";
    public const string MemberStatusDisabled = "3";

    public const string FriendRequestStatusPending = "1";
    public const string FriendRequestStatusAccepted = "2";
    public const string FriendRequestStatusRejected = "3";
    public const string FriendRequestStatusCancelled = "4";

    public const string RoomInvitationStatusPending = "1";
    public const string RoomInvitationStatusAccepted = "2";
    public const string RoomInvitationStatusCancelled = "4";

    public const string RoomKindDirect = "1";
    public const string RoomKindPublicChannel = "2";
    public const string RoomKindPrivateChannel = "3";

    public const string RoomPostPolicyAllMembers = "0";

    /// <summary><c>RoomMemberRole.Owner</c>.</summary>
    public const string RoomMemberRoleOwner = "3";

    public const string MessageKindUser = "0";

    public const string StorageObjectStatusPending = "1";
    public const string StorageObjectStatusCommitted = "2";
    public const string StorageObjectStatusRecalled = "4";
    public const string StorageObjectStatusPendingDelete = "3";

    public const string StorageObjectPurposeUserAvatar = "1";
    public const string StorageObjectPurposeUserCover = "2";
    public const string StorageObjectPurposeRoomAvatar = "3";
    public const string StorageObjectPurposeOrganizationLogo = "7";
    public const string StorageObjectPurposeChatAttachment = "4";
    public const string StorageObjectPurposeOmniMedia = "5";
    public const string StorageObjectPurposeStaffRecordFile = "8";

    public const string StaffFileKindContract = "1";
    public const string StaffFileKindCv = "5";
    public const string StaffFileKindDecision = "6";

    public const string AuditTargetKindStaffRecord = "14";

    // The rows of the file library: 103 to 108.
    public const string AuditActionFileListViewed = "103";
    public const string AuditActionFileFiguresViewed = "108";

    public const string MessageDirectionInbound = "1";
    public const string MessageDirectionInternalNote = "3";

    public const string MemberGenderUnspecified = "0";

    public const string PeopleSignInFilterAll = "0";
    public const string PeopleSignInFilterNoSignIn = "1";
    public const string PeopleSignInFilterNotYetIn = "2";
    public const string PeopleSignInFilterLocked = "3";
    public const string PeopleSignInFilterUnseen30Days = "4";
    public const string PeopleSignInFilterUnseen90Days = "5";
    public const string PeopleSignInFilterRoleEnding = "6";
    public const string PeopleSignInFilterElevated = "7";

    public const string StaffSocialInsuranceNotAnswered = "0";

    public const string StaffContractTypeProbation = "3";

    public const string StaffReminderKindNotGiven = "0";
    public const string StaffReminderKindContract = "1";
    public const string StaffReminderKindPaper = "2";
    public const string StaffReminderKindRetention = "3";

    public const string CustomerListFilterAll = "0";
    public const string CustomerListFilterOverdue = "1";
    public const string CustomerListFilterToday = "2";
    public const string CustomerListFilterWithoutFollowUp = "3";

    public const string VisibilityModeAll = "1";
    public const string VisibilityModeAssignedAndUnassigned = "2";

    public const string ContactPhoneSourceNone = "0";
    public const string ContactPhoneSourceDetected = "1";
    public const string ContactPhoneSourceAgent = "2";

    public const string ChannelAccountStateActive = "2";
    public const string ChannelAccountStateDegraded = "3";
    public const string ChannelAccountStateNeedsRelogin = "4";
    public const string ChannelAccountStateDisabled = "5";

    public const string ConversationStateOpen = "1";
    public const string ConversationStateResolved = "3";

    /// <summary>Pinned to <see cref="Nx.Contracts.Omnichannel.Conversations.ChannelConversationKind.Direct"/>.</summary>
    public const string ChannelConversationKindDirect = "0";

    /// <summary>Pinned to <see cref="Nx.Contracts.Omnichannel.Conversations.ChannelConversationKind.Group"/>.</summary>
    public const string ChannelConversationKindGroup = "1";

    public const string RoutingModeRoundRobin = "3";
    public const string RoutingModeLoadBalanced = "4";

    public const string OutboundJobKindSend = "1";
    public const string OutboundJobKindReact = "3";

    public const string OutboundJobStatePending = "1";
    public const string OutboundJobStateSending = "2";
    public const string OutboundJobStateSent = "3";
    public const string OutboundJobStateFailed = "4";

    public const string DeliveryStateSent = "2";
    public const string DeliveryStateFailed = "3";
    public const string DeliveryStatePartiallySent = "4";

    public const string DeliveryFailureReasonNone = "0";

    public const string ConnectorCommandStatePending = "1";
    public const string ConnectorCommandStateRunning = "2";
    public const string ConnectorCommandStateExpired = "5";

    public const string ConnectorCommandKindCheckProxy = "41";

    public const string ChannelPollActionKindCreate = "3";

    public const string ChannelPollActionStatusPending = "0";
    public const string ChannelPollActionStatusDone = "1";
    public const string ChannelPollActionStatusRefused = "2";
    public const string ChannelPollActionStatusBlocked = "3";
    public const string ChannelPollActionStatusUnknown = "4";
    public const string ChannelPollActionStatusExpired = "5";

    public const string EgressProxyCheckOutcomeNone = "0";

    public const string PushDeliveryStatePending = "1";
    public const string PushDeliveryStateSending = "2";
    public const string PushDeliveryStateSent = "3";
    public const string PushDeliveryStateFailed = "4";

    public const string QuickReplyScopeOrganization = "1";
    public const string QuickReplyScopePersonal = "2";

    public const string DataSubjectRequestStatusQueued = "1";
    public const string DataSubjectRequestStatusRunning = "2";
    public const string DataSubjectRequestStatusCompleted = "3";
    public const string DataSubjectRequestStatusFailed = "4";
    public const string DataSubjectRequestStatusExpired = "5";
    public const string DataSubjectRequestStatusBlocked = "6";
    public const string DataSubjectRequestKindExport = "1";

    /// <summary>Pinned to <see cref="Nx.Contracts.Identity.DataSubjects.DataSubjectRequestKind.GroupSenderExport"/>.</summary>
    public const string DataSubjectRequestKindGroupSenderExport = "4";
    /// <summary>Pinned to <see cref="Nx.Contracts.Identity.DataSubjects.DataSubjectRequestKind.GroupSenderErasure"/>.</summary>
    public const string DataSubjectRequestKindGroupSenderErasure = "5";
    /// <summary>Pinned to <see cref="Nx.Contracts.Identity.DataSubjects.DataSubjectRequestKind.ContactExport"/>.</summary>
    public const string DataSubjectRequestKindContactExport = "6";
    public const string StorageObjectPurposeDataExport = "6";

    public const string DataSubjectFailureCodeCancelled = "5";

    public const string DealOutcomeOpen = "0";
    public const string DealOutcomeWon = "1";
    public const string DealOutcomeLost = "2";

    public const string DealLostReasonNone = "0";
    public const string DealLostReasonMerged = "6";

    /// <summary><c>omni_friend_invite.state</c> of a card that waits for an answer.</summary>
    public const string ChannelFriendInviteStateWaiting = "1";

    /// <summary><c>omni_friend_invite.state</c> of a card that is being declined, the last of the open states.</summary>
    public const string ChannelFriendInviteStateDeclining = "3";
    public const string ChannelFriendInviteStateNoLongerOpen = "6";

    public const string ChannelFriendRequestStatusPending = "1";

    public const string ChannelFriendRequestKindAccept = "4";
    public const string ChannelFriendRequestKindDecline = "5";

    public const string LibraryPlaceAny = "0";
    public const string LibraryPlaceChannel = "1";
    public const string LibraryPlaceDirect = "2";
    public const string LibraryPlaceCustomer = "3";
    public const string LibraryPlaceProfile = "4";
    public const string LibraryPlaceStaffRecord = "5";
    public const string LibraryPlaceDataExport = "6";
    public const string LibraryPlaceUnused = "7";
    public const string LibraryFileKindPicture = "1";
    public const string LibraryFileKindVideo = "2";
    public const string LibraryFileKindAudio = "3";
    public const string LibraryFileKindDocument = "4";
}
