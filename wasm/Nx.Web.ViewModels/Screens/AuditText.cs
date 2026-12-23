// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nx.Contracts.Identity.Audit;

namespace Nx.Web.ViewModels.Screens;

/// <summary>
/// Maps <see cref="AuditAction"/> values to localization keys without reflection.
/// </summary>
public static class AuditText
{
    /// <summary>The audit actions offered in the filter dropdown.</summary>
    public static readonly AuditAction[] KnownActions =
    [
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
    ];

    private static readonly AuditAction[] s_security =
    [
        AuditAction.SessionRevoked, AuditAction.TokenReuseDetected, AuditAction.PasswordChanged, AuditAction.PasswordResetByAdmin,
        AuditAction.PasswordSignInFailed, AuditAction.SignInLockedOut, AuditAction.SessionTokenReissued,
    ];

    private static readonly AuditAction[] s_access =
    [
        AuditAction.MemberProvisioned, AuditAction.CustomRoleUpserted, AuditAction.CustomRoleDeleted, AuditAction.MemberRolesUpdated,
        AuditAction.OrganizationBootstrapped, AuditAction.MemberDisabled, AuditAction.MemberEnabled,
        AuditAction.ChannelAccountManagerSet, AuditAction.ChannelAccountManagerCleared, AuditAction.ChannelAccountConnected,
        AuditAction.ChannelAccountDisconnected, AuditAction.ChannelAccountRelogin, AuditAction.ChannelAccountTokenUpdated,
        AuditAction.OrganizationUnitMembersChanged,
    ];

    private static readonly AuditAction[] s_data =
    [
        AuditAction.MemberUpdatedByAdmin, AuditAction.ChatOverseeRoomsListed, AuditAction.ChatOverseeRoomRead,
        AuditAction.ContactsMerged, AuditAction.DataSubjectExportRequested, AuditAction.DataSubjectExportGenerated,
        AuditAction.DataSubjectExportDownloaded, AuditAction.MemberErased, AuditAction.ContactErased,
        AuditAction.DataSubjectRequestBlocked, AuditAction.DataSubjectErasureRequested, AuditAction.GroupSenderErased,
        AuditAction.FriendLookupStarted,
    ];

    /// <summary>Resource key of the sentence template; <c>{0}</c> is the target name, <c>{1}</c> the action number.</summary>
    public static string SentenceKey(AuditAction action)
        => IsKnown(action) ? $"Audit_Sentence_{(byte)action}" : "Audit_Sentence_Unknown";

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
        "roles" or "inherits" => RoleNaming.SystemKey(value),
        "refusal" => RefusalKey(value),
        "failure" => FailureKey(value),
        "kind" => action is AuditAction.OrganizationUnitCreated or AuditAction.OrganizationUnitUpdated or AuditAction.OrganizationUnitDeleted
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
        _ => null,
    };

    /// <summary>Returns whether <paramref name="action"/> has its own sentence template.</summary>
    public static bool IsKnown(AuditAction action) => System.Array.IndexOf(KnownActions, action) >= 0;
}
