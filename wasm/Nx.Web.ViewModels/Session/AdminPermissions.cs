// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Web.ViewModels.Session;

/// <summary>
/// Permission nodes the portal uses to gate screens and command buttons.
/// The server re-checks every command; these only decide what is shown.
/// The permissions the role screens list and describe are in <c>Screens/PermissionCatalog</c>, not here.
/// </summary>
public static class AdminPermissions
{
    /// <summary>Read the member directory.</summary>
    public const string MemberRead = "organization.member.read";

    /// <summary>Pre-provision members.</summary>
    public const string MemberCreate = "organization.member.create";

    /// <summary>Read role definitions.</summary>
    public const string RoleRead = "organization.role.read";

    /// <summary>Create, update and delete custom roles.</summary>
    public const string RoleManage = "organization.role.manage";

    /// <summary>Assign roles to members.</summary>
    public const string RoleAssign = "organization.role.assign";

    /// <summary>Edit a member's name and email and reset a member's password.</summary>
    public const string MemberUpdate = "organization.member.update";

    /// <summary>Disable and re-enable member accounts.</summary>
    public const string MemberDisable = "organization.member.disable";

    /// <summary>List and end another member's device sessions.</summary>
    public const string SessionRevokeAny = "organization.session.revoke_any";

    /// <summary>Read the audit log.</summary>
    public const string AuditRead = "compliance.audit.read";

    /// <summary>Connect, disconnect and configure omnichannel channel accounts.</summary>
    public const string ChannelAccountManage = "omnichannel.channel_account.manage";

    /// <summary>
    /// Read conversations: see the customers in care, see and set availability, and read the tag catalog and the quick
    /// replies.
    /// </summary>
    public const string ConversationRead = "omnichannel.conversation.read";

    /// <summary>Change the deals and tasks of customers.</summary>
    public const string ConversationHandle = "omnichannel.conversation.handle";

    /// <summary>Make and change pipelines of one's own.</summary>
    public const string PipelineOwn = "omnichannel.pipeline.own";

    /// <summary>Create, rename and delete organization units and assign their members.</summary>
    public const string UnitManage = "organization.unit.manage";

    /// <summary>Change organization settings such as typing indicators and read receipts.</summary>
    public const string SettingsManage = "organization.settings.manage";

    /// <summary>Assign conversations; also creates, changes and archives tags.</summary>
    public const string ConversationAssign = "omnichannel.conversation.assign";

    /// <summary>Create, change and delete the organization's shared quick replies.</summary>
    public const string QuickReplyManage = "omnichannel.quick_reply.manage";

    /// <summary>Read the customer-care figures.</summary>
    public const string ReportRead = "omnichannel.report.read";

    /// <summary>Permission to send, correct, end and withdraw announcements.</summary>
    public const string AnnouncementManage = "organization.announcement.manage";

    /// <summary>Export one member's personal data (data-subject access request).</summary>
    public const string ExportMember = "compliance.export";

    /// <summary>Irreversibly erase one member's personal data (explicit-only; never implied by a wildcard).</summary>
    public const string EraseMember = "compliance.erase";

    /// <summary>List the organization's channels and manage their members and whether they are open (explicit-only; never messages).</summary>
    public const string ChatRoomAdminister = "chat.room.administer";

    /// <summary>Read staff records (explicit-only; never implied by a wildcard on the server).</summary>
    public const string StaffRecordRead = "staff.record.read";

    /// <summary>Create, change and link staff records; works only together with <see cref="StaffRecordRead"/>.</summary>
    public const string StaffRecordManage = "staff.record.manage";

    /// <summary>Open a protected value of a staff record; every opening is audited.</summary>
    public const string StaffRecordReveal = "staff.record.reveal";

    /// <summary>See the file library (explicit-only; never implied by a wildcard on the server).</summary>
    public const string FileLibraryRead = "compliance.file.read";

    /// <summary>Delete files of messages in the file library; works only together with <see cref="FileLibraryRead"/>.</summary>
    public const string FileLibraryDelete = "compliance.file.delete";

    /// <summary>Nodes of which at least one is required to enter the portal.</summary>
    public static readonly string[] AccessNodes = [MemberRead, MemberCreate, RoleRead, RoleManage, AuditRead, ChannelAccountManage, ExportMember, EraseMember, ConversationAssign, QuickReplyManage, ChatRoomAdminister, ReportRead, AnnouncementManage, UnitManage, ConversationRead, StaffRecordRead, FileLibraryRead];
}
