// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Globalization;
using Nx.Contracts.Identity.Audit;
using Nx.Contracts.Omnichannel;
using Nx.Web.ViewModels.Screens.Access;
using Nx.Web.ViewModels.Screens.Omnichannel;

namespace Nx.Web.ViewModels.Screens.AuditLog;

/// <summary>
/// Maps <see cref="AuditAction"/> values to localization keys without reflection.
/// </summary>
public static class AuditText
{
    /// <summary>The audit actions offered in the filter dropdown.</summary>
    public static readonly AuditAction[] KnownActions =
    [
        AuditAction.StaffRecordCreated,
        AuditAction.StaffRecordChanged,
        AuditAction.StaffValueRevealed,
        AuditAction.StaffRecordDeleted,
        AuditAction.StaffRetentionChanged,
        AuditAction.StaffFileAdded,
        AuditAction.StaffFileOpened,
        AuditAction.StaffFileDownloaded,
        AuditAction.StaffFileChanged,
        AuditAction.StaffFileDeleted,
        AuditAction.StaffReminderChanged,
        AuditAction.SessionRevoked,
        AuditAction.TokenReuseDetected,
        AuditAction.PasswordSignInSucceeded,
        AuditAction.PasswordChanged,
        AuditAction.MemberProvisioned,
        AuditAction.CustomRoleUpserted,
        AuditAction.CustomRoleDeleted,
        AuditAction.MemberRolesUpdated,
        AuditAction.OrganizationBootstrapped,
        AuditAction.MemberDisabled,
        AuditAction.MemberEnabled,
        AuditAction.MemberUpdatedByAdmin,
        AuditAction.PasswordResetByAdmin,
        AuditAction.ChannelAccountManagerSet,
        AuditAction.ChannelAccountManagerCleared,
        AuditAction.ChannelAccountConnected,
        AuditAction.ChannelAccountDisconnected,
        AuditAction.ChannelAccountRelogin,
        AuditAction.ChannelAccountTokenUpdated,
        AuditAction.PasswordSignInFailed,
        AuditAction.SignInLockedOut,
        AuditAction.ChatOverseeRoomsListed,
        AuditAction.ChatOverseeRoomRead,
        AuditAction.ContactsMerged,
        AuditAction.ChatMessageRemovedByModerator,
        AuditAction.OrganizationUnitCreated,
        AuditAction.OrganizationUnitUpdated,
        AuditAction.OrganizationUnitDeleted,
        AuditAction.OrganizationUnitMembersChanged,
        AuditAction.DataSubjectExportRequested,
        AuditAction.DataSubjectExportGenerated,
        AuditAction.DataSubjectExportDownloaded,
        AuditAction.MemberErased,
        AuditAction.ContactErased,
        AuditAction.DataSubjectRequestBlocked,
        AuditAction.DataSubjectErasureRequested,
        AuditAction.ChatReceiptsEnabled,
        AuditAction.ChatReceiptsDisabled,
        AuditAction.GroupSenderErased,
        AuditAction.FriendLookupStarted,
        AuditAction.FriendRequestStarted,
        AuditAction.FriendRequestWithdrawn,
        AuditAction.FriendAttemptRefused,
        AuditAction.SessionTokenReissued,
        AuditAction.TagCreated,
        AuditAction.TagChanged,
        AuditAction.TagArchived,
        AuditAction.TagRestored,
        AuditAction.QuickReplyCreated,
        AuditAction.QuickReplyChanged,
        AuditAction.QuickReplyDeleted,
        AuditAction.AgentAvailabilityChanged,
        AuditAction.EgressProxyCreated,
        AuditAction.EgressProxyChanged,
        AuditAction.EgressProxyDeleted,
        AuditAction.ChannelAccountProxyChanged,
        AuditAction.StorageLimitChanged,
        AuditAction.OrganizationRenamed,
        AuditAction.OrganizationLogoChanged,
        AuditAction.SignInRulesChanged,
        AuditAction.RoomRoleChangedByAdministrator,
        AuditAction.RoomMemberAddedByAdministrator,
        AuditAction.RoomMemberRemovedByAdministrator,
        AuditAction.RoomClosedStateChanged,
        AuditAction.PrivateRoomMembersViewed,
        AuditAction.AnnouncementCreated,
        AuditAction.AnnouncementChanged,
        AuditAction.AnnouncementEnded,
        AuditAction.RoomHistoryClearedForEveryone,
        AuditAction.RoomDeleted,
        AuditAction.FileListViewed, AuditAction.FileLinksGiven, AuditAction.FileOpened, AuditAction.FileDownloaded,
        AuditAction.FileFiguresViewed,
        AuditAction.FileDeleted,
        AuditAction.DealStagesChanged,
        AuditAction.CustomerListExported,
        AuditAction.CustomersImported,
        AuditAction.DealPipelinesChanged,
        AuditAction.ChannelPollVoted,
        AuditAction.ChannelPollEnded,
        AuditAction.ChannelPollCreated,
        AuditAction.ChannelPollActionRefused,
        AuditAction.FriendInviteAccepted,
        AuditAction.FriendInviteDeclined,
        AuditAction.FriendInviteDismissed,
        AuditAction.ChannelAccountWarningAccepted,
    ];

    private static readonly AuditAction[] s_security =
    [
        AuditAction.SessionRevoked, AuditAction.TokenReuseDetected, AuditAction.PasswordChanged, AuditAction.PasswordResetByAdmin,
        AuditAction.PasswordSignInFailed, AuditAction.SignInLockedOut, AuditAction.SessionTokenReissued,
        AuditAction.SignInRulesChanged,
    ];

    private static readonly AuditAction[] s_access =
    [
        AuditAction.MemberProvisioned, AuditAction.CustomRoleUpserted, AuditAction.CustomRoleDeleted, AuditAction.MemberRolesUpdated,
        AuditAction.OrganizationBootstrapped, AuditAction.MemberDisabled, AuditAction.MemberEnabled,
        AuditAction.ChannelAccountManagerSet, AuditAction.ChannelAccountManagerCleared, AuditAction.ChannelAccountConnected,
        AuditAction.ChannelAccountDisconnected, AuditAction.ChannelAccountRelogin, AuditAction.ChannelAccountTokenUpdated,
        AuditAction.OrganizationUnitMembersChanged, AuditAction.AgentAvailabilityChanged,
        AuditAction.EgressProxyCreated, AuditAction.EgressProxyChanged, AuditAction.EgressProxyDeleted,
        AuditAction.ChannelAccountProxyChanged,
        AuditAction.OrganizationRenamed, AuditAction.OrganizationLogoChanged,
        AuditAction.RoomRoleChangedByAdministrator,
        AuditAction.RoomMemberAddedByAdministrator, AuditAction.RoomMemberRemovedByAdministrator, AuditAction.RoomClosedStateChanged,
        AuditAction.RoomDeleted, AuditAction.ChannelAccountWarningAccepted,
    ];

    private static readonly AuditAction[] s_data =
    [
        AuditAction.MemberUpdatedByAdmin, AuditAction.ChatOverseeRoomsListed, AuditAction.ChatOverseeRoomRead,
        AuditAction.ContactsMerged, AuditAction.DataSubjectExportRequested, AuditAction.DataSubjectExportGenerated,
        AuditAction.DataSubjectExportDownloaded, AuditAction.MemberErased, AuditAction.ContactErased,
        AuditAction.DataSubjectRequestBlocked, AuditAction.DataSubjectErasureRequested, AuditAction.GroupSenderErased,
        AuditAction.FriendLookupStarted, AuditAction.ChatMessageRemovedByModerator, AuditAction.TagCreated, AuditAction.TagChanged,
        AuditAction.TagArchived, AuditAction.TagRestored, AuditAction.QuickReplyCreated, AuditAction.QuickReplyChanged,
        AuditAction.QuickReplyDeleted, AuditAction.PrivateRoomMembersViewed, AuditAction.StorageLimitChanged, AuditAction.AnnouncementCreated,
        AuditAction.AnnouncementChanged, AuditAction.AnnouncementEnded,
        AuditAction.RoomHistoryClearedForEveryone, AuditAction.DealStagesChanged,
        AuditAction.CustomerListExported, AuditAction.CustomersImported, AuditAction.DealPipelinesChanged,
        AuditAction.StaffRecordCreated, AuditAction.StaffRecordChanged, AuditAction.StaffValueRevealed,
        AuditAction.StaffRecordDeleted, AuditAction.StaffRetentionChanged,
        AuditAction.StaffFileAdded, AuditAction.StaffFileOpened, AuditAction.StaffFileDownloaded,
        AuditAction.StaffFileChanged, AuditAction.StaffFileDeleted, AuditAction.StaffReminderChanged,
        AuditAction.ChannelPollVoted, AuditAction.ChannelPollEnded, AuditAction.ChannelPollCreated, AuditAction.ChannelPollActionRefused,
        AuditAction.FriendInviteAccepted, AuditAction.FriendInviteDeclined, AuditAction.FriendInviteDismissed,
        AuditAction.FileListViewed, AuditAction.FileLinksGiven, AuditAction.FileOpened, AuditAction.FileDownloaded,
        AuditAction.FileFiguresViewed, AuditAction.FileDeleted,
    ];

    /// <summary>Resource key of the sentence template; <c>{0}</c> is the target name, <c>{1}</c> the action number.</summary>
    public static string SentenceKey(AuditAction action)
        => IsKnown(action) ? $"Audit_Sentence_{(byte)action}" : "Audit_Sentence_Unknown";

    /// <summary>
    /// Resource key of the sentence used when the non-member target of <paramref name="action"/> has no name (it is gone, for
    /// example), or <see langword="null"/> when the action has no such sentence.
    /// </summary>
    public static string? UnnamedSentenceKey(AuditAction action)
        => action is (>= AuditAction.OrganizationUnitCreated and <= AuditAction.OrganizationUnitMembersChanged)
            or (>= AuditAction.TagCreated and <= AuditAction.QuickReplyDeleted)
            or (>= AuditAction.FileLinksGiven and <= AuditAction.FileDeleted)
            ? $"Audit_SentenceUnnamed_{(byte)action}"
            : null;

    /// <summary>Resource key of the dropdown label of a known action.</summary>
    public static string NameKey(AuditAction action) => $"Audit_Name_{(byte)action}";

    /// <summary>Resource key of a friend refusal code stored in the detail, or <see langword="null"/> for a code with no text.</summary>
    public static string? RefusalKey(string code) => code switch
    {
        "4" => "Audit_Refusal_4",
        "5" => "Audit_Refusal_5",
        "6" => "Audit_Refusal_6",
        _ => null,
    };

    /// <summary>Resource key shown instead of a detail value, or <see langword="null"/> when the value is shown as stored.</summary>
    public static string? ValueKey(AuditAction action, string detailKey, string value) => detailKey switch
    {
        // A role held or inherited is stored as its code; a system role has a name of its own.
        AuditDetailKeys.Roles or AuditDetailKeys.Inherits => RoleNaming.SystemKey(value),
        AuditDetailKeys.Refusal => RefusalKey(value),
        AuditDetailKeys.ChannelKind => PlatformKey(value),
        AuditDetailKeys.PollAct => value is "vote" or "end" or "create" ? "Audit_PollAct_" + value : null,
        AuditDetailKeys.PollLimit => value is "paused" or "too_soon" or "group_limit" or "minute_limit" or "daily_limit" ? "Audit_PollLimit_" + value : null,
        AuditDetailKeys.Reason => value == "8" ? "Audit_SessionReason_8" : null,
        AuditDetailKeys.MaxDevices => value == "0" ? "SignInRules_Devices_NoLimit" : null,
        AuditDetailKeys.Failure => FailureKey(value),
        AuditDetailKeys.State => AvailabilityKey(value),
        AuditDetailKeys.Filters => FilterKey(value),
        AuditDetailKeys.Owner or AuditDetailKeys.Closed => YesNoKey(value),
        AuditDetailKeys.FileKind => FileKindKey(value),
        AuditDetailKeys.Sort => value is "1" or "2" ? "Audit_LibrarySort_" + value : null,
        AuditDetailKeys.PlaceKind => value is "1" or "2" or "3" or "4" or "5" or "6" or "7" ? "Audit_LibraryPlace_" + value : null,
        AuditDetailKeys.MediaKind => value is "1" or "2" or "3" or "4" ? "Audit_LibraryKind_" + value : null,
        AuditDetailKeys.Reminder => value is "contract" or "paper" or "retention" ? "Audit_Reminder_" + value : null,
        AuditDetailKeys.Change => action == AuditAction.StaffReminderChanged && value is "hidden" or "shown" ? "Audit_Reminder_" + value : null,
        AuditDetailKeys.Kind => action is AuditAction.OrganizationUnitCreated or AuditAction.OrganizationUnitUpdated or AuditAction.OrganizationUnitDeleted
            ? UnitKindKey(value)
            : RequestKindKey(value),
        _ => null,
    };

    /// <summary>The mark an entry carries, or <see cref="AuditCategory.None"/> (also for an action the portal does not know).</summary>
    public static AuditCategory CategoryOf(AuditAction action)
        => System.Array.IndexOf(s_security, action) >= 0 ? AuditCategory.Security
            : System.Array.IndexOf(s_access, action) >= 0 ? AuditCategory.Access
            : System.Array.IndexOf(s_data, action) >= 0 ? AuditCategory.Data
            : AuditCategory.None;

    private static string? FilterKey(string code) => code switch
    {
        "text" => "Audit_Filter_Text",
        "stage" => "Audit_Filter_Stage",
        "tags" => "Audit_Filter_Tags",
        "assignee" => "Audit_Filter_Assignee",
        "unassigned" => "Audit_Filter_Unassigned",
        "phone" => "Audit_Filter_Phone",
        "channelAccounts" => "Audit_Filter_Channels",
        "bought" => "Audit_Filter_Bought",
        "added" => "Audit_Filter_Added",
        _ => null,
    };

    // The platform of a channel account, stored as its number; the presentation table names it.
    private static string? PlatformKey(string code)
        => byte.TryParse(code, NumberStyles.None, CultureInfo.InvariantCulture, out byte number)
            ? ChannelPresentationTable.For((ChannelKind)number).KindLabelKey
            : null;

    // The kind of a file of a staff record, stored as its code.
    private static string? FileKindKey(string code) => code switch
    {
        "1" or "2" or "3" or "4" or "5" or "6" or "7" or "8" => "Audit_FileKind_" + code,
        _ => null,
    };

    private static string? YesNoKey(string code) => code switch
    {
        "0" => "Audit_Value_No",
        "1" => "Audit_Value_Yes",
        _ => null,
    };

    private static string? AvailabilityKey(string code) => code switch
    {
        "1" => "Availability_State_Available",
        "2" => "Availability_State_Away",
        "3" => "Availability_State_Locked",
        _ => null,
    };

    private static string? FailureKey(string code) => code switch
    {
        "2" => "Login_Error_NotProvisioned",
        "3" => "Login_Error_InvalidCredentials",
        "4" => "Login_Error_AccountDisabled",
        "5" => "Login_Error_OrganizationSuspended",
        "8" => "Login_Error_RateLimited",
        _ => null,
    };

    private static string? UnitKindKey(string code) => code switch
    {
        "1" => "UnitKind_Class",
        "2" => "UnitKind_Campus",
        "3" => "UnitKind_Team",
        _ => null,
    };

    private static string? RequestKindKey(string code) => code switch
    {
        "1" => "Dsr_Kind_Export",
        "2" => "Dsr_Kind_MemberErasure",
        "3" => "Dsr_Kind_ContactErasure",
        "4" => "Dsr_Kind_GroupSenderExport",
        "5" => "Dsr_Kind_GroupSenderErasure",
        "6" => "Dsr_Kind_ContactExport",
        _ => null,
    };

    /// <summary>Returns whether <paramref name="action"/> has its own sentence template.</summary>
    public static bool IsKnown(AuditAction action) => System.Array.IndexOf(KnownActions, action) >= 0;
}
