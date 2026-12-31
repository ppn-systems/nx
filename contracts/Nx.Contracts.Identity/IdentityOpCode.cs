// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Contracts.Identity;

/// <summary>
/// Wire opcodes for the Nx identity and device-session module (<c>0x1000–0x13FF</c>).
/// Staff records use <c>0x1080–0x10BF</c>; <c>0x10C0–0x10CF</c> is kept for their files and <c>0x10D0–0x10DF</c> for their reminders.
/// Development phase: values may change with their handlers, clients, tests and manifest in one PR; retired values are not reused in the same cycle.
/// </summary>
public static class IdentityOpCode
{
    /// <summary>Client request authenticating an existing device session token after <c>WireHello</c>.</summary>
    public const ushort AuthenticateSession = 0x1004;

    /// <summary>Server reply carrying the rotated session token and authenticated principal.</summary>
    public const ushort AuthenticateSessionReply = 0x1005;

    /// <summary>Client request signing out the current device session or all devices of the member.</summary>
    public const ushort SignOutSession = 0x1006;

    /// <summary>Client request revoking a specific device session (own or organization-admin authorized).</summary>
    public const ushort RevokeDeviceSession = 0x1008;

    /// <summary>Client request signing in with pre-provisioned organization slug, email, and password.</summary>
    public const ushort SignInWithPassword = 0x100A;

    /// <summary>Server reply carrying the device session token, principal, and compiled RBAC permissions.</summary>
    public const ushort SignInWithPasswordReply = 0x100B;

    /// <summary>Organization-admin request pre-provisioning a member account with password/invite and roles.</summary>
    public const ushort ProvisionMember = 0x100C;

    /// <summary>Server reply confirming member provisioning.</summary>
    public const ushort ProvisionMemberReply = 0x100D;

    /// <summary>Authenticated member request changing their own password.</summary>
    public const ushort ChangeOwnPassword = 0x100E;

    /// <summary>Server reply to <see cref="ChangeOwnPassword"/>.</summary>
    public const ushort ChangeOwnPasswordReply = 0x100F;

    /// <summary>Client request listing all system and organization RBAC roles in the caller's organization.</summary>
    public const ushort ListOrganizationRoles = 0x1010;

    /// <summary>Server reply carrying all role definitions in the caller's organization.</summary>
    public const ushort ListOrganizationRolesReply = 0x1011;

    /// <summary>Organization-admin request creating or updating a organization RBAC role.</summary>
    public const ushort UpsertOrganizationRole = 0x1012;

    /// <summary>Server reply confirming organization role creation or update.</summary>
    public const ushort UpsertOrganizationRoleReply = 0x1013;

    /// <summary>Organization-admin request deleting a organization RBAC role.</summary>
    public const ushort DeleteOrganizationRole = 0x1014;

    /// <summary>Organization-admin request replacing the RBAC roles assigned to a member.</summary>
    public const ushort SetMemberRoles = 0x1016;

    // 0x1018 / 0x1019: retired (the list of members cut at 200, replaced by SearchOrganizationMembers); not reused.

    /// <summary>Client request fetching a member's profile within the caller's organization.</summary>
    public const ushort GetMemberProfile = 0x101A;

    /// <summary>Server reply carrying the requested member profile.</summary>
    public const ushort GetMemberProfileReply = 0x101B;

    /// <summary>Client request updating the caller's own profile details and S3 avatar/cover references.</summary>
    public const ushort UpdateOwnProfile = 0x101C;

    /// <summary>Server reply carrying the updated member profile.</summary>
    public const ushort UpdateOwnProfileReply = 0x101D;

    /// <summary>Client request reading the picture ids of members of the caller's organization.</summary>
    public const ushort GetMemberPictures = 0x101E;

    /// <summary>Server reply to <see cref="GetMemberPictures"/>.</summary>
    public const ushort GetMemberPicturesReply = 0x101F;

    /// <summary>Authenticated request registering the caller's push token for the current device session.</summary>
    public const ushort RegisterPushDevice = 0x1020;

    /// <summary>Server reply carrying the registered push device identifier.</summary>
    public const ushort RegisterPushDeviceReply = 0x1021;

    /// <summary>Authenticated request unregistering one of the caller's push devices.</summary>
    public const ushort UnregisterPushDevice = 0x1022;

    /// <summary>Client request listing the organization audit log (requires <c>compliance.audit.read</c>).</summary>
    public const ushort ListAuditLog = 0x1030;

    /// <summary>Server reply carrying one page of audit log entries.</summary>
    public const ushort ListAuditLogReply = 0x1031;

    /// <summary>Client request listing every member of the organization in any status (requires <c>organization.member.read</c>).</summary>
    public const ushort ListMembersForAdmin = 0x1032;

    /// <summary>Server reply carrying every member of the organization with admin-facing fields.</summary>
    public const ushort ListMembersForAdminReply = 0x1033;

    /// <summary>Organization-admin request disabling or re-enabling a member account.</summary>
    public const ushort SetMemberDisabled = 0x1034;

    /// <summary>Organization-admin request editing a member's display name and email.</summary>
    public const ushort UpdateMemberByAdmin = 0x1036;

    /// <summary>Organization-admin request resetting a member's password.</summary>
    public const ushort ResetMemberPassword = 0x1038;

    /// <summary>Server reply to <see cref="ResetMemberPassword"/>.</summary>
    public const ushort ResetMemberPasswordReply = 0x1039;

    /// <summary>Client request listing the active device sessions of the caller or another member.</summary>
    public const ushort ListMemberDeviceSessions = 0x103A;

    /// <summary>Server reply carrying active device sessions.</summary>
    public const ushort ListMemberDeviceSessionsReply = 0x103B;

    /// <summary>Client request reading the caller's own privacy-notice acknowledgement status.</summary>
    public const ushort GetPrivacyNoticeStatus = 0x103C;

    /// <summary>Server reply carrying the current notice version and the caller's latest acknowledged version.</summary>
    public const ushort GetPrivacyNoticeStatusReply = 0x103D;

    /// <summary>Client request recording that the caller read and accepted a privacy-notice version.</summary>
    public const ushort AcknowledgePrivacyNotice = 0x103E;

    /// <summary>Organization-admin request listing organization units.</summary>
    public const ushort ListOrganizationUnits = 0x1040;

    /// <summary>Server reply carrying organization units.</summary>
    public const ushort ListOrganizationUnitsReply = 0x1041;

    /// <summary>Organization-admin request creating or renaming an organization unit.</summary>
    public const ushort UpsertOrganizationUnit = 0x1042;

    /// <summary>Server reply to <see cref="UpsertOrganizationUnit"/>.</summary>
    public const ushort UpsertOrganizationUnitReply = 0x1043;

    /// <summary>Organization-admin request deleting an organization unit (replies with <c>MutationResult</c>).</summary>
    public const ushort DeleteOrganizationUnit = 0x1044;

    /// <summary>Organization-admin request listing the members assigned to a unit.</summary>
    public const ushort ListOrganizationUnitMembers = 0x1046;

    /// <summary>Server reply carrying the members assigned to a unit.</summary>
    public const ushort ListOrganizationUnitMembersReply = 0x1047;

    /// <summary>Organization-admin request adding and removing members of a unit.</summary>
    public const ushort SetOrganizationUnitMembers = 0x1048;

    /// <summary>Server reply to <see cref="SetOrganizationUnitMembers"/>.</summary>
    public const ushort SetOrganizationUnitMembersReply = 0x1049;

    /// <summary>Organization-admin request renaming the organization (replies with <c>MutationResult</c>).</summary>
    public const ushort SetOrganizationName = 0x1056;

    /// <summary>Organization-admin request setting, replacing or removing the organization logo (replies with <c>MutationResult</c>).</summary>
    public const ushort SetOrganizationLogo = 0x1058;

    /// <summary>Member request reading the server's share of the key of the data on the caller's devices.</summary>
    public const ushort GetLocalDataKeyShare = 0x105E;

    /// <summary>Server reply to <see cref="GetLocalDataKeyShare"/>.</summary>
    public const ushort GetLocalDataKeyShareReply = 0x105F;

    /// <summary>Member request listing active announcements.</summary>
    public const ushort ListMyAnnouncements = 0x1060;

    /// <summary>Server reply carrying the active announcements.</summary>
    public const ushort ListMyAnnouncementsReply = 0x1061;

    /// <summary>Member request closing or confirming an announcement (replies with <c>MutationResult</c>).</summary>
    public const ushort DismissAnnouncement = 0x1062;

    /// <summary>Request listing every announcement of the organization.</summary>
    public const ushort ListAnnouncements = 0x1064;

    /// <summary>Server reply carrying one page of announcements.</summary>
    public const ushort ListAnnouncementsReply = 0x1065;

    /// <summary>Request creating an announcement (replies with <c>MutationResult</c>).</summary>
    public const ushort CreateAnnouncement = 0x1066;

    /// <summary>Request correcting a planned announcement (replies with <c>MutationResult</c>).</summary>
    public const ushort UpdateAnnouncement = 0x1068;

    /// <summary>Request ending an active announcement now (replies with <c>MutationResult</c>).</summary>
    public const ushort EndAnnouncement = 0x106A;

    /// <summary>Request withdrawing an announcement (replies with <c>MutationResult</c>).</summary>
    public const ushort WithdrawAnnouncement = 0x106C;

    // 0x1080 / 0x1081: retired (the list of staff records, replaced by ListPeople); not reused.

    /// <summary>Request reading one staff record.</summary>
    public const ushort GetStaffRecord = 0x1082;

    /// <summary>Server reply carrying one staff record.</summary>
    public const ushort GetStaffRecordReply = 0x1083;

    /// <summary>Request creating a staff record (replies with <c>MutationResult</c>).</summary>
    public const ushort CreateStaffRecord = 0x1084;

    /// <summary>Request saving the personal section.</summary>
    public const ushort SaveStaffPersonal = 0x1086;

    /// <summary>Request saving the papers section.</summary>
    public const ushort SaveStaffPapers = 0x1088;

    /// <summary>Request saving the work section.</summary>
    public const ushort SaveStaffWork = 0x108A;

    /// <summary>Request saving the pay and insurance section.</summary>
    public const ushort SaveStaffPayInsurance = 0x108C;

    /// <summary>Request saving the leaving section.</summary>
    public const ushort SaveStaffLeaving = 0x108E;

    /// <summary>Request linking or unlinking an account.</summary>
    public const ushort SetStaffRecordAccount = 0x1090;

    /// <summary>Request adding or correcting a contract or annex.</summary>
    public const ushort SaveStaffContract = 0x1092;

    /// <summary>Request adding or correcting a pay row.</summary>
    public const ushort SaveStaffPay = 0x1094;

    /// <summary>Request adding or correcting an event.</summary>
    public const ushort SaveStaffEventEntry = 0x1096;

    /// <summary>Request adding or correcting the figures of a year.</summary>
    public const ushort SaveStaffYear = 0x1098;

    /// <summary>Request deleting a repeated row.</summary>
    public const ushort DeleteStaffRow = 0x109A;

    /// <summary>Request opening one protected value.</summary>
    public const ushort RevealStaffValue = 0x109C;

    /// <summary>Server reply carrying the opened value.</summary>
    public const ushort RevealStaffValueReply = 0x109D;

    /// <summary>Request deleting a staff record.</summary>
    public const ushort DeleteStaffRecord = 0x109E;

    /// <summary>Request reading the retention term.</summary>
    public const ushort GetStaffRetention = 0x10A0;

    /// <summary>Server reply carrying the retention term.</summary>
    public const ushort GetStaffRetentionReply = 0x10A1;

    /// <summary>Request setting the retention term (replies with <c>MutationResult</c>).</summary>
    public const ushort SetStaffRetention = 0x10A2;

    // 0x10A4 / 0x10A5: retired (the records of accounts, which ListPeople names); not reused.

    /// <summary>Request listing the people of the organization.</summary>
    public const ushort ListPeople = 0x10A6;

    /// <summary>Reply with one page of people.</summary>
    public const ushort ListPeopleReply = 0x10A7;

    /// <summary>Request making the record of an account.</summary>
    public const ushort EnsureStaffRecord = 0x10A8;

    /// <summary>Reply naming the record.</summary>
    public const ushort EnsureStaffRecordReply = 0x10A9;

    /// <summary>Request giving a person with a record an account.</summary>
    public const ushort GiveSignIn = 0x10AA;

    /// <summary>Reply naming the account.</summary>
    public const ushort GiveSignInReply = 0x10AB;

    /// <summary>Request making one of two records.</summary>
    public const ushort MergeStaffRecords = 0x10AC;

    /// <summary>Reply naming the record that stays.</summary>
    public const ushort MergeStaffRecordsReply = 0x10AD;

    /// <summary>Request listing the files of a staff record.</summary>
    public const ushort ListStaffFiles = 0x10C0;

    /// <summary>Server reply carrying the files.</summary>
    public const ushort ListStaffFilesReply = 0x10C1;

    /// <summary>Request for an upload link for a file of a staff record.</summary>
    public const ushort RequestStaffFileUpload = 0x10C2;

    /// <summary>Server reply carrying the upload link.</summary>
    public const ushort RequestStaffFileUploadReply = 0x10C3;

    /// <summary>Request turning an uploaded object into a file.</summary>
    public const ushort CompleteStaffFileUpload = 0x10C4;

    /// <summary>Server reply naming the file.</summary>
    public const ushort CompleteStaffFileUploadReply = 0x10C5;

    /// <summary>Request for a link to look at a file.</summary>
    public const ushort OpenStaffFile = 0x10C6;

    /// <summary>Server reply carrying that link.</summary>
    public const ushort OpenStaffFileReply = 0x10C7;

    /// <summary>Request for a link to save a file.</summary>
    public const ushort DownloadStaffFile = 0x10C8;

    /// <summary>Server reply carrying that link.</summary>
    public const ushort DownloadStaffFileReply = 0x10C9;

    /// <summary>Request changing the name, kind and link of a file.</summary>
    public const ushort ChangeStaffFile = 0x10CA;

    /// <summary>Request deleting a file.</summary>
    public const ushort DeleteStaffFile = 0x10CC;

    /// <summary>Unsolicited server push notifying a live connection that its device session was revoked.</summary>
    public const ushort SessionRevokedEvent = 0x1200;

    /// <summary>Unsolicited server push updating the live connection's effective RBAC permissions.</summary>
    public const ushort MemberPermissionsChangedEvent = 0x1202;

    /// <summary>Unsolicited server push carrying the organization's current name and logo after either changed.</summary>
    public const ushort OrganizationProfileChangedEvent = 0x1204;

    /// <summary>Unsolicited server push telling members that their announcements changed.</summary>
    public const ushort AnnouncementsChangedEvent = 0x1206;

    /// <summary>Client request creating a data-subject request (member data export, member erasure or contact erasure).</summary>
    public const ushort CreateDataSubjectRequest = 0x104A;

    /// <summary>Server reply carrying the created (or already active) data-subject request identifier.</summary>
    public const ushort CreateDataSubjectRequestReply = 0x104B;

    /// <summary>Client request listing data-subject requests of the organization.</summary>
    public const ushort ListDataSubjectRequests = 0x104C;

    /// <summary>Server reply carrying one page of data-subject requests.</summary>
    public const ushort ListDataSubjectRequestsReply = 0x104D;

    /// <summary>Client request for a short-lived download URL of a completed member data export.</summary>
    public const ushort GetDataSubjectExportDownload = 0x104E;

    /// <summary>Server reply carrying the export download URL.</summary>
    public const ushort GetDataSubjectExportDownloadReply = 0x104F;

    /// <summary>Organization-admin request reading the organization's chat privacy settings.</summary>
    public const ushort GetOrganizationChatSettings = 0x1050;

    /// <summary>Server reply carrying the organization's chat privacy settings.</summary>
    public const ushort GetOrganizationChatSettingsReply = 0x1051;

    /// <summary>Organization-admin request switching typing indicators and read receipts on or off (replies with <c>MutationResult</c>).</summary>
    public const ushort SetChatReceiptsEnabled = 0x1052;

    /// <summary>Client request searching the active members of the caller's organization, one page at a time.</summary>
    public const ushort SearchOrganizationMembers = 0x1054;

    /// <summary>Server reply carrying one page of matching active members.</summary>
    public const ushort SearchOrganizationMembersReply = 0x1055;

    /// <summary>Organization-admin request reading the organization's sign-in rules.</summary>
    public const ushort GetOrganizationSignInRules = 0x105A;

    /// <summary>Server reply carrying the organization's sign-in rules.</summary>
    public const ushort GetOrganizationSignInRulesReply = 0x105B;

    /// <summary>Organization-admin request replacing the sign-in rules (replies with <c>MutationResult</c>).</summary>
    public const ushort SetOrganizationSignInRules = 0x105C;

    /// <summary>Staff reminders: counts what is due.</summary>
    public const ushort CountStaffReminders = 0x10D0;

    /// <summary>Staff reminders: reply.</summary>
    public const ushort CountStaffRemindersReply = 0x10D1;

    /// <summary>Staff reminders: lists what is due.</summary>
    public const ushort ListStaffReminders = 0x10D2;

    /// <summary>Staff reminders: reply.</summary>
    public const ushort ListStaffRemindersReply = 0x10D3;

    /// <summary>Staff reminders: hides a reminder or shows it again.</summary>
    public const ushort SetStaffReminderHidden = 0x10D4;
}
