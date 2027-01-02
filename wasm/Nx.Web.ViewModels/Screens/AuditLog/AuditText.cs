// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Collections.Generic;
using System.Globalization;
using System.Linq;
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
    // One row for each action, in the order the filter offers them: its mark, and whether it has a sentence of its own
    // for a target without a name.
    private static readonly (AuditAction Action, AuditCategory Category, bool HasUnnamedSentence)[] s_actions =
    [
        (AuditAction.StaffRecordCreated, AuditCategory.Data, false),
        (AuditAction.StaffRecordChanged, AuditCategory.Data, false),
        (AuditAction.StaffValueRevealed, AuditCategory.Data, false),
        (AuditAction.StaffRecordDeleted, AuditCategory.Data, false),
        (AuditAction.StaffRetentionChanged, AuditCategory.Data, false),
        (AuditAction.StaffFileAdded, AuditCategory.Data, false),
        (AuditAction.StaffFileOpened, AuditCategory.Data, false),
        (AuditAction.StaffFileDownloaded, AuditCategory.Data, false),
        (AuditAction.StaffFileChanged, AuditCategory.Data, false),
        (AuditAction.StaffFileDeleted, AuditCategory.Data, false),
        (AuditAction.StaffReminderChanged, AuditCategory.Data, false),
        (AuditAction.SessionRevoked, AuditCategory.Security, false),
        (AuditAction.TokenReuseDetected, AuditCategory.Security, false),
        (AuditAction.PasswordSignInSucceeded, AuditCategory.RoutineSecurity, false),
        (AuditAction.PasswordChanged, AuditCategory.Security, false),
        (AuditAction.MemberProvisioned, AuditCategory.Access, false),
        (AuditAction.CustomRoleUpserted, AuditCategory.Access, false),
        (AuditAction.CustomRoleDeleted, AuditCategory.Access, false),
        (AuditAction.MemberRolesUpdated, AuditCategory.Access, false),
        (AuditAction.OrganizationBootstrapped, AuditCategory.Access, false),
        (AuditAction.MemberDisabled, AuditCategory.Access, false),
        (AuditAction.MemberEnabled, AuditCategory.Access, false),
        (AuditAction.MemberUpdatedByAdmin, AuditCategory.Data, false),
        (AuditAction.PasswordResetByAdmin, AuditCategory.Security, false),
        (AuditAction.ChannelAccountManagerSet, AuditCategory.Access, false),
        (AuditAction.ChannelAccountManagerCleared, AuditCategory.Access, false),
        (AuditAction.ChannelAccountConnected, AuditCategory.Access, false),
        (AuditAction.ChannelAccountDisconnected, AuditCategory.Access, false),
        (AuditAction.ChannelAccountRelogin, AuditCategory.Access, false),
        (AuditAction.ChannelAccountTokenUpdated, AuditCategory.Access, false),
        (AuditAction.PasswordSignInFailed, AuditCategory.Security, false),
        (AuditAction.SignInLockedOut, AuditCategory.Security, false),
        (AuditAction.ChatOverseeRoomsListed, AuditCategory.Data, false),
        (AuditAction.ChatOverseeRoomRead, AuditCategory.Data, false),
        (AuditAction.ContactsMerged, AuditCategory.Data, false),
        (AuditAction.ChatMessageRemovedByModerator, AuditCategory.Data, false),
        (AuditAction.OrganizationUnitCreated, AuditCategory.Access, true),
        (AuditAction.OrganizationUnitUpdated, AuditCategory.Access, true),
        (AuditAction.OrganizationUnitDeleted, AuditCategory.Access, true),
        (AuditAction.OrganizationUnitMembersChanged, AuditCategory.Access, true),
        (AuditAction.DataSubjectExportRequested, AuditCategory.Data, false),
        (AuditAction.DataSubjectExportGenerated, AuditCategory.Data, false),
        (AuditAction.DataSubjectExportDownloaded, AuditCategory.Data, false),
        (AuditAction.MemberErased, AuditCategory.Data, false),
        (AuditAction.ContactErased, AuditCategory.Data, false),
        (AuditAction.DataSubjectRequestBlocked, AuditCategory.Data, false),
        (AuditAction.DataSubjectErasureRequested, AuditCategory.Data, false),
        (AuditAction.ChatReceiptsEnabled, AuditCategory.None, false),
        (AuditAction.ChatReceiptsDisabled, AuditCategory.None, false),
        (AuditAction.GroupSenderErased, AuditCategory.Data, false),
        (AuditAction.FriendLookupStarted, AuditCategory.Data, false),
        (AuditAction.FriendRequestStarted, AuditCategory.Data, false),
        (AuditAction.FriendRequestWithdrawn, AuditCategory.Data, false),
        (AuditAction.FriendAttemptRefused, AuditCategory.Data, false),
        (AuditAction.SessionTokenReissued, AuditCategory.Security, false),
        (AuditAction.TagCreated, AuditCategory.Data, true),
        (AuditAction.TagChanged, AuditCategory.Data, true),
        (AuditAction.TagArchived, AuditCategory.Data, true),
        (AuditAction.TagRestored, AuditCategory.Data, true),
        (AuditAction.QuickReplyCreated, AuditCategory.Data, true),
        (AuditAction.QuickReplyChanged, AuditCategory.Data, true),
        (AuditAction.QuickReplyDeleted, AuditCategory.Data, true),
        (AuditAction.AgentAvailabilityChanged, AuditCategory.Access, false),
        (AuditAction.EgressProxyCreated, AuditCategory.Access, false),
        (AuditAction.EgressProxyChanged, AuditCategory.Access, false),
        (AuditAction.EgressProxyDeleted, AuditCategory.Access, false),
        (AuditAction.ChannelAccountProxyChanged, AuditCategory.Access, false),
        (AuditAction.StorageLimitChanged, AuditCategory.Data, false),
        (AuditAction.OrganizationRenamed, AuditCategory.Access, false),
        (AuditAction.OrganizationLogoChanged, AuditCategory.Access, false),
        (AuditAction.SignInRulesChanged, AuditCategory.Security, false),
        (AuditAction.RoomRoleChangedByAdministrator, AuditCategory.Access, false),
        (AuditAction.RoomMemberAddedByAdministrator, AuditCategory.Access, false),
        (AuditAction.RoomMemberRemovedByAdministrator, AuditCategory.Access, false),
        (AuditAction.RoomClosedStateChanged, AuditCategory.Access, false),
        (AuditAction.PrivateRoomMembersViewed, AuditCategory.Data, false),
        (AuditAction.AnnouncementCreated, AuditCategory.Data, false),
        (AuditAction.AnnouncementChanged, AuditCategory.Data, false),
        (AuditAction.AnnouncementEnded, AuditCategory.Data, false),
        (AuditAction.RoomHistoryClearedForEveryone, AuditCategory.Data, false),
        (AuditAction.RoomDeleted, AuditCategory.Access, false),
        (AuditAction.FileListViewed, AuditCategory.Data, false),
        (AuditAction.FileLinksGiven, AuditCategory.Data, true),
        (AuditAction.FileOpened, AuditCategory.Data, true),
        (AuditAction.FileDownloaded, AuditCategory.Data, true),
        (AuditAction.FileFiguresViewed, AuditCategory.Data, false),
        (AuditAction.FileDeleted, AuditCategory.Data, true),
        (AuditAction.DealStagesChanged, AuditCategory.Data, false),
        (AuditAction.CustomerListExported, AuditCategory.Data, false),
        (AuditAction.CustomersImported, AuditCategory.Data, false),
        (AuditAction.DealPipelinesChanged, AuditCategory.Data, false),
        (AuditAction.ChannelPollVoted, AuditCategory.Data, false),
        (AuditAction.ChannelPollEnded, AuditCategory.Data, false),
        (AuditAction.ChannelPollCreated, AuditCategory.Data, false),
        (AuditAction.ChannelPollActionRefused, AuditCategory.Data, false),
        (AuditAction.FriendInviteAccepted, AuditCategory.Data, false),
        (AuditAction.FriendInviteDeclined, AuditCategory.Data, false),
        (AuditAction.FriendInviteDismissed, AuditCategory.Data, false),
        (AuditAction.ChannelAccountWarningAccepted, AuditCategory.Access, false),
    ];

    private static readonly Dictionary<AuditAction, (AuditCategory Category, bool HasUnnamedSentence)> s_byAction =
        s_actions.ToDictionary(static a => a.Action, static a => (a.Category, a.HasUnnamedSentence));

    // The word of each stored field name: the one the form of the person uses for that field.
    private static readonly Dictionary<(AuditAction Action, string Name), string> s_fields = new (AuditFieldName Field, string Key)[]
    {
        (AuditFieldName.MemberDisplayName, "Provision_Name"),
        (AuditFieldName.MemberEmail, "Provision_Email"),
        (AuditFieldName.StaffAccount, "Member_AccountTitle"),
        (AuditFieldName.StaffName, "Staff_Name"),
        (AuditFieldName.StaffGender, "Staff_Gender"),
        (AuditFieldName.StaffBirthDate, "Staff_BirthDate"),
        (AuditFieldName.StaffNationality, "Staff_Nationality"),
        (AuditFieldName.StaffResidence, "Staff_Residence"),
        (AuditFieldName.StaffPhone, "Staff_Phone"),
        (AuditFieldName.StaffEmergencyName, "Staff_EmergencyName"),
        (AuditFieldName.StaffEmergencyRelation, "Staff_EmergencyRelation"),
        (AuditFieldName.StaffEmergencyPhone, "Staff_EmergencyPhone"),
        (AuditFieldName.StaffEmail, "Person_ContactEmail"),
        (AuditFieldName.StaffPaperKind, "Staff_PaperKind"),
        (AuditFieldName.StaffIdNumber, "Staff_IdNumber"),
        (AuditFieldName.StaffIssueDate, "Staff_IssueDate"),
        (AuditFieldName.StaffIssuePlace, "Staff_IssuePlace"),
        (AuditFieldName.StaffPaperExpiry, "Staff_PaperExpiry"),
        (AuditFieldName.StaffEmployeeCode, "Staff_Code"),
        (AuditFieldName.StaffPosition, "Staff_Position"),
        (AuditFieldName.StaffDepartment, "Staff_Department"),
        (AuditFieldName.StaffStartDate, "Staff_StartDate"),
        (AuditFieldName.StaffQualification, "Staff_Qualification"),
        (AuditFieldName.StaffSkillGrade, "Staff_SkillGrade"),
        (AuditFieldName.StaffManager, "Staff_Manager"),
        (AuditFieldName.StaffSocialInsurance, "Staff_SocialInsurance"),
        (AuditFieldName.StaffSocialInsuranceSince, "Staff_SocialInsuranceSince"),
        (AuditFieldName.StaffTaxCode, "Staff_TaxCode"),
        (AuditFieldName.StaffBank, "Staff_Bank"),
        (AuditFieldName.StaffAccountNumber, "Staff_AccountNumber"),
        (AuditFieldName.StaffLeavingDate, "Staff_LeavingDate"),
        (AuditFieldName.StaffLeavingReason, "Staff_LeavingReason"),
        (AuditFieldName.FileName, "StaffFile_Edit_Name"),
        (AuditFieldName.FileKind, "StaffFile_Edit_Kind"),
        (AuditFieldName.FileLink, "Audit_Field_link"),
    }.ToDictionary(static f => (f.Field.Action, f.Field.Name), static f => f.Key);

    /// <summary>The audit actions offered in the filter dropdown.</summary>
    public static readonly AuditAction[] KnownActions = [.. s_actions.Select(static a => a.Action)];

    /// <summary>Resource key of the sentence template; <c>{0}</c> is the target name, <c>{1}</c> the action number.</summary>
    public static string SentenceKey(AuditAction action)
        => IsKnown(action) ? $"Audit_Sentence_{(byte)action}" : "Audit_Sentence_Unknown";

    /// <summary>
    /// Resource key of the sentence used when the non-member target of <paramref name="action"/> has no name (it is gone, for
    /// example), or <see langword="null"/> when the action has no such sentence.
    /// </summary>
    public static string? UnnamedSentenceKey(AuditAction action)
        => s_byAction.TryGetValue(action, out (AuditCategory Category, bool HasUnnamedSentence) known) && known.HasUnnamedSentence
            ? $"Audit_SentenceUnnamed_{(byte)action}"
            : null;

    /// <summary>Resource key of the dropdown label of a known action.</summary>
    public static string NameKey(AuditAction action) => $"Audit_Name_{(byte)action}";

    /// <summary>
    /// Resource key of the label of a known detail key. The same key says something else under some actions.
    /// </summary>
    public static string LabelKey(AuditAction action, string detailKey) => detailKey switch
    {
        // A count of people for a staff group, yes or no for a proxy.
        AuditDetailKeys.Removed when action == AuditAction.ChannelAccountProxyChanged => "Audit_Detail_proxyRemoved",
        // The retention term is stored as two bare numbers of months.
        AuditDetailKeys.After when action == AuditAction.StaffRetentionChanged => "Audit_Detail_termMonths",
        // The list of changed fields of a file calls this by the form's word, and so do its two values.
        AuditDetailKeys.FileKind when action == AuditAction.StaffFileChanged => "StaffFile_Edit_Kind",
        _ => "Audit_Detail_" + detailKey,
    };

    /// <summary>Resource key of a friend refusal code stored in the detail, or <see langword="null"/> for a code with no text.</summary>
    public static string? RefusalKey(string code) => code switch
    {
        "4" => "Audit_Refusal_4",
        "5" => "Audit_Refusal_5",
        "6" => "Audit_Refusal_6",
        "11" => "Audit_Refusal_11",
        "12" => "Audit_Refusal_12",
        "13" => "Audit_Refusal_13",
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
        AuditDetailKeys.Reason => value switch { "8" => "Audit_SessionReason_8", "moderator_remove" => "Audit_Reason_moderator_remove", _ => null },
        AuditDetailKeys.Via => value == "operatorAddOwner" ? "Audit_Via_operatorAddOwner" : null,
        AuditDetailKeys.Fields => FieldKey(action, value),
        AuditDetailKeys.Removed => action == AuditAction.ChannelAccountProxyChanged ? TruthKey(value) : null,
        AuditDetailKeys.Row => value is "contract" or "pay" or "event" or "year" ? "Audit_Row_" + value : null,
        AuditDetailKeys.Value => ProtectedValueKey(value),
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
        AuditDetailKeys.Change => action == AuditAction.StaffReminderChanged
            ? value is "hidden" or "shown" ? "Audit_Reminder_" + value : null
            : value is "added" or "corrected" or "deleted" ? "Audit_Change_" + value : null,
        AuditDetailKeys.Kind => action is AuditAction.OrganizationUnitCreated or AuditAction.OrganizationUnitUpdated or AuditAction.OrganizationUnitDeleted
            ? UnitKindKey(value)
            : RequestKindKey(value),
        _ => null,
    };

    /// <summary>The mark an entry carries, or <see cref="AuditCategory.None"/> where none fits (also for an action the portal does not know).</summary>
    public static AuditCategory CategoryOf(AuditAction action)
        => s_byAction.TryGetValue(action, out (AuditCategory Category, bool HasUnnamedSentence) known) ? known.Category : AuditCategory.None;

    // A name without a word (a newer server, say) is shown as stored.
    private static string? FieldKey(AuditAction action, string name) => s_fields.GetValueOrDefault((action, name));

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

    // A protected value of a staff record is stored by its field name; the record's own word for it is shown.
    private static string? ProtectedValueKey(string field) => field switch
    {
        "idNumber" => "Staff_IdNumber",
        "taxCode" => "Staff_TaxCode",
        "accountNumber" => "Staff_AccountNumber",
        "salary" => "Staff_Salary",
        _ => null,
    };

    private static string? TruthKey(string value) => value switch
    {
        "false" => "Audit_Value_No",
        "true" => "Audit_Value_Yes",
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
    public static bool IsKnown(AuditAction action) => s_byAction.ContainsKey(action);
}
