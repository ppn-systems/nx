// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Frozen;

namespace Nx.Domain.Identity.Roles;

/// <summary>
/// Canonical hierarchical RBAC permission nodes evaluated in O(1) by <see cref="CompiledRole"/> and <see cref="EffectivePermissionSet"/>.
/// </summary>
public static class Permissions
{
    /// <summary>Wildcard granting all non-sensitive permissions.</summary>
    public const string WildcardAll = "*";

    /// <summary>Manage and sign out the caller's own device sessions.</summary>
    public const string SessionManageOwn = "session.manage_own";

    /// <summary>Change the caller's own password.</summary>
    public const string PasswordChangeOwn = "profile.password.change_own";

    /// <summary>Read organization member directory.</summary>
    public const string OrganizationMemberRead = "organization.member.read";

    /// <summary>Pre-provision new member accounts in the organization.</summary>
    public const string OrganizationMemberCreate = "organization.member.create";

    /// <summary>Create or manage invitations inside the organization.</summary>
    public const string OrganizationMemberInvite = "organization.member.invite";

    /// <summary>Update member profile or status in the organization.</summary>
    public const string OrganizationMemberUpdate = "organization.member.update";

    /// <summary>Disable or suspend member accounts in the organization.</summary>
    public const string OrganizationMemberDisable = "organization.member.disable";

    /// <summary>Read organization RBAC role definitions.</summary>
    public const string OrganizationRoleRead = "organization.role.read";

    /// <summary>Create, update, and delete custom organization RBAC roles.</summary>
    public const string OrganizationRoleManage = "organization.role.manage";

    /// <summary>Manage organization units (class, campus, team) and their assigned members; never implied by <c>organization.member.update</c>.</summary>
    public const string OrganizationUnitManage = "organization.unit.manage";

    /// <summary>Assign or remove RBAC roles on members.</summary>
    public const string OrganizationRoleAssign = "organization.role.assign";

    /// <summary>Revoke any member's device sessions in the organization.</summary>
    public const string OrganizationSessionRevokeAny = "organization.session.revoke_any";

    /// <summary>Manage organization-wide configuration and authentication settings.</summary>
    public const string OrganizationSettingsManage = "organization.settings.manage";

    /// <summary>Write, correct, end and withdraw announcements to everybody in the organization.</summary>
    public const string OrganizationAnnouncementManage = "organization.announcement.manage";

    /// <summary>Open 1-1 direct rooms inside the organization.</summary>
    public const string ChatDirectOpen = "chat.direct.open";

    /// <summary>Join public organization channels.</summary>
    public const string ChatChannelJoinPublic = "chat.channel.join_public";

    /// <summary>Create public organization channels.</summary>
    public const string ChatChannelCreatePublic = "chat.channel.create_public";

    /// <summary>Create private invite-only channels.</summary>
    public const string ChatChannelCreatePrivate = "chat.channel.create_private";

    /// <summary>Post messages or reactions inside rooms where the member participates.</summary>
    public const string ChatMessagePost = "chat.message.post";

    /// <summary>Edit the caller's own messages.</summary>
    public const string ChatMessageEditOwn = "chat.message.edit_own";

    /// <summary>Recall or delete the caller's own messages.</summary>
    public const string ChatMessageDeleteOwn = "chat.message.delete_own";

    /// <summary>Delete or moderate any message in a moderated room.</summary>
    public const string ChatMessageDeleteAny = "chat.message.delete_any";

    /// <summary>Pin or unpin messages in a room.</summary>
    public const string ChatMessagePin = "chat.message.pin";

    /// <summary>Use <c>@all</c> mentions in rooms.</summary>
    public const string ChatMentionAll = "chat.mention.all";

    /// <summary>Add or remove members in a channel.</summary>
    public const string ChatRoomManageMembers = "chat.room.manage_members";

    /// <summary>Update room metadata or posting policies.</summary>
    public const string ChatRoomManageSettings = "chat.room.manage_settings";

    /// <summary>
    /// Administer the organization's channels without reading them: list them, change owners and members, close and
    /// reopen. Never grants access to messages; never granted implicitly by wildcard.
    /// </summary>
    public const string ChatRoomAdminister = "chat.room.administer";

    /// <summary>View omnichannel inbox conversations.</summary>
    public const string OmnichannelConversationRead = "omnichannel.conversation.read";

    /// <summary>Reply to and handle assigned omnichannel conversations.</summary>
    public const string OmnichannelConversationHandle = "omnichannel.conversation.handle";

    /// <summary>Assign or reassign omnichannel conversations across agents.</summary>
    public const string OmnichannelConversationAssign = "omnichannel.conversation.assign";

    /// <summary>Make pipelines of one's own and change their steps; used together with <see cref="OmnichannelConversationHandle"/>.</summary>
    public const string OmnichannelPipelineOwn = "omnichannel.pipeline.own";

    /// <summary>Write internal agent notes on omnichannel conversations.</summary>
    public const string OmnichannelNoteWrite = "omnichannel.note.write";

    /// <summary>Manage shared omnichannel quick-reply templates.</summary>
    public const string OmnichannelQuickReplyManage = "omnichannel.quick_reply.manage";

    /// <summary>Connect or manage external Zalo and Facebook Messenger channel accounts.</summary>
    public const string OmnichannelChannelAccountManage = "omnichannel.channel_account.manage";

    /// <summary>Look up one Zalo user by phone and send a friend request from a channel account (never granted implicitly by wildcard).</summary>
    public const string OmnichannelFriendRequestSend = "omnichannel.friend_request.send";

    /// <summary>Read the customer-care figures: waits, replies and load per member.</summary>
    public const string OmnichannelReportRead = "omnichannel.report.read";

    /// <summary>Audited read-only oversee access (never granted implicitly by wildcard).</summary>
    public const string ComplianceOverseeRead = "compliance.oversee.read";

    /// <summary>Read organization security audit logs.</summary>
    public const string ComplianceAuditRead = "compliance.audit.read";

    /// <summary>Export organization compliance archives.</summary>
    public const string ComplianceExport = "compliance.export";

    /// <summary>Irreversibly erase a member's or customer contact's personal data (never granted implicitly by wildcard).</summary>
    public const string ComplianceErase = "compliance.erase";

    /// <summary>Read staff records without their protected values (never granted implicitly by wildcard).</summary>
    public const string StaffRecordRead = "staff.record.read";

    /// <summary>Create, change and delete staff records; works only with <see cref="StaffRecordRead"/> (never granted implicitly).</summary>
    public const string StaffRecordManage = "staff.record.manage";

    /// <summary>Open the protected values of staff records; works only with <see cref="StaffRecordRead"/> (never granted implicitly).</summary>
    public const string StaffRecordReveal = "staff.record.reveal";

    /// <summary>
    /// See the list of every stored file in the file library and open those of public channels and of conversations with
    /// customers, profile pictures and logos. Of a file of a private channel or of a 1-1 message only the sender, time, kind
    /// and size show (never granted implicitly by wildcard or inheritance).
    /// </summary>
    public const string ComplianceFileRead = "compliance.file.read";

    /// <summary>
    /// Delete files of messages in the file library, those that are not opened there included; works only with
    /// <see cref="ComplianceFileRead"/> (never granted implicitly).
    /// </summary>
    public const string ComplianceFileDelete = "compliance.file.delete";

    private static readonly FrozenSet<string> s_allNodes = FrozenSet.ToFrozenSet(
        [
            SessionManageOwn,
            PasswordChangeOwn,
            OrganizationMemberRead,
            OrganizationMemberCreate,
            OrganizationMemberInvite,
            OrganizationMemberUpdate,
            OrganizationMemberDisable,
            OrganizationRoleRead,
            OrganizationRoleManage,
            OrganizationUnitManage,
            OrganizationRoleAssign,
            OrganizationSessionRevokeAny,
            OrganizationSettingsManage,
            OrganizationAnnouncementManage,
            ChatDirectOpen,
            ChatChannelJoinPublic,
            ChatChannelCreatePublic,
            ChatChannelCreatePrivate,
            ChatMessagePost,
            ChatMessageEditOwn,
            ChatMessageDeleteOwn,
            ChatMessageDeleteAny,
            ChatMessagePin,
            ChatMentionAll,
            ChatRoomManageMembers,
            ChatRoomManageSettings,
            ChatRoomAdminister,
            OmnichannelConversationRead,
            OmnichannelConversationHandle,
            OmnichannelConversationAssign,
            OmnichannelPipelineOwn,
            OmnichannelNoteWrite,
            OmnichannelQuickReplyManage,
            OmnichannelChannelAccountManage,
            OmnichannelFriendRequestSend,
            OmnichannelReportRead,
            ComplianceOverseeRead,
            ComplianceAuditRead,
            ComplianceExport,
            ComplianceErase,
            StaffRecordRead,
            StaffRecordManage,
            StaffRecordReveal,
            ComplianceFileRead,
            ComplianceFileDelete,
        ],
        StringComparer.OrdinalIgnoreCase);

    /// <summary>All canonical non-wildcard permission nodes.</summary>
    public static FrozenSet<string> AllNodes => s_allNodes;

    /// <summary>
    /// Returns true when <paramref name="node"/> is a sensitive permission that must be granted explicitly
    /// (never implied by <c>*</c> or prefix wildcards).
    /// </summary>
    public static bool IsSensitiveExplicitOnly(string node)
        => string.Equals(node, ComplianceOverseeRead, StringComparison.OrdinalIgnoreCase)
            || string.Equals(node, ComplianceErase, StringComparison.OrdinalIgnoreCase)
            || string.Equals(node, OmnichannelFriendRequestSend, StringComparison.OrdinalIgnoreCase)
            || string.Equals(node, ChatRoomAdminister, StringComparison.OrdinalIgnoreCase)
            || IsStaffRecordNode(node)
            || IsFileLibraryNode(node);

    /// <summary>Returns true for the nodes of the file library: only a standing owner grants them, and no role inherits them.</summary>
    public static bool IsFileLibraryNode(string node)
        => string.Equals(node, ComplianceFileRead, StringComparison.OrdinalIgnoreCase)
            || string.Equals(node, ComplianceFileDelete, StringComparison.OrdinalIgnoreCase);

    /// <summary>Returns true for the nodes only a standing owner grants.</summary>
    public static bool IsOwnerOnlyNode(string node) => IsStaffRecordNode(node) || IsFileLibraryNode(node);

    /// <summary>Returns true for the nodes of staff records, which only a standing owner grants.</summary>
    public static bool IsStaffRecordNode(string node)
        => string.Equals(node, StaffRecordRead, StringComparison.OrdinalIgnoreCase)
            || string.Equals(node, StaffRecordManage, StringComparison.OrdinalIgnoreCase)
            || string.Equals(node, StaffRecordReveal, StringComparison.OrdinalIgnoreCase);

    /// <summary>Validates whether a role permission entry is a known node, valid prefix wildcard, or <c>*</c>.</summary>
    public static bool IsValidGrantEntry(string? entry)
    {
        if (string.IsNullOrWhiteSpace(entry))
        {
            return false;
        }

        string trimmed = entry.Trim();
        if (string.Equals(trimmed, WildcardAll, StringComparison.Ordinal))
        {
            return true;
        }

        if (trimmed.EndsWith(".*", StringComparison.Ordinal))
        {
            string prefix = trimmed[..^1];
            foreach (string known in s_allNodes)
            {
                if (!IsSensitiveExplicitOnly(known)
                    && known.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }

            return false;
        }

        return s_allNodes.Contains(trimmed);
    }
}
