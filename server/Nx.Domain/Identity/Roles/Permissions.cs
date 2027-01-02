// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Frozen;
using Nx.Contracts.Identity.Roles;

namespace Nx.Domain.Identity.Roles;

/// <summary>
/// Canonical hierarchical RBAC permission nodes evaluated in O(1) by <see cref="CompiledRole"/> and <see cref="EffectivePermissionSet"/>.
/// </summary>
public static class Permissions
{
    /// <summary>Wildcard granting all non-sensitive permissions.</summary>
    public const string WildcardAll = "*";

    /// <inheritdoc cref="PermissionNames.SessionManageOwn"/>
    public const string SessionManageOwn = PermissionNames.SessionManageOwn;

    /// <inheritdoc cref="PermissionNames.PasswordChangeOwn"/>
    public const string PasswordChangeOwn = PermissionNames.PasswordChangeOwn;

    /// <inheritdoc cref="PermissionNames.OrganizationMemberRead"/>
    public const string OrganizationMemberRead = PermissionNames.OrganizationMemberRead;

    /// <inheritdoc cref="PermissionNames.OrganizationMemberCreate"/>
    public const string OrganizationMemberCreate = PermissionNames.OrganizationMemberCreate;

    /// <inheritdoc cref="PermissionNames.OrganizationMemberUpdate"/>
    public const string OrganizationMemberUpdate = PermissionNames.OrganizationMemberUpdate;

    /// <inheritdoc cref="PermissionNames.OrganizationMemberDisable"/>
    public const string OrganizationMemberDisable = PermissionNames.OrganizationMemberDisable;

    /// <inheritdoc cref="PermissionNames.OrganizationRoleRead"/>
    public const string OrganizationRoleRead = PermissionNames.OrganizationRoleRead;

    /// <inheritdoc cref="PermissionNames.OrganizationRoleManage"/>
    public const string OrganizationRoleManage = PermissionNames.OrganizationRoleManage;

    /// <inheritdoc cref="PermissionNames.OrganizationUnitManage"/>
    public const string OrganizationUnitManage = PermissionNames.OrganizationUnitManage;

    /// <inheritdoc cref="PermissionNames.OrganizationRoleAssign"/>
    public const string OrganizationRoleAssign = PermissionNames.OrganizationRoleAssign;

    /// <inheritdoc cref="PermissionNames.OrganizationSessionRevokeAny"/>
    public const string OrganizationSessionRevokeAny = PermissionNames.OrganizationSessionRevokeAny;

    /// <inheritdoc cref="PermissionNames.OrganizationSettingsManage"/>
    public const string OrganizationSettingsManage = PermissionNames.OrganizationSettingsManage;

    /// <inheritdoc cref="PermissionNames.OrganizationAnnouncementManage"/>
    public const string OrganizationAnnouncementManage = PermissionNames.OrganizationAnnouncementManage;

    /// <inheritdoc cref="PermissionNames.ChatDirectOpen"/>
    public const string ChatDirectOpen = PermissionNames.ChatDirectOpen;

    /// <inheritdoc cref="PermissionNames.ChatChannelJoinPublic"/>
    public const string ChatChannelJoinPublic = PermissionNames.ChatChannelJoinPublic;

    /// <inheritdoc cref="PermissionNames.ChatChannelCreatePublic"/>
    public const string ChatChannelCreatePublic = PermissionNames.ChatChannelCreatePublic;

    /// <inheritdoc cref="PermissionNames.ChatChannelCreatePrivate"/>
    public const string ChatChannelCreatePrivate = PermissionNames.ChatChannelCreatePrivate;

    /// <inheritdoc cref="PermissionNames.ChatMessagePost"/>
    public const string ChatMessagePost = PermissionNames.ChatMessagePost;

    /// <inheritdoc cref="PermissionNames.ChatMessageEditOwn"/>
    public const string ChatMessageEditOwn = PermissionNames.ChatMessageEditOwn;

    /// <inheritdoc cref="PermissionNames.ChatMessageDeleteOwn"/>
    public const string ChatMessageDeleteOwn = PermissionNames.ChatMessageDeleteOwn;

    /// <inheritdoc cref="PermissionNames.ChatMessageDeleteAny"/>
    public const string ChatMessageDeleteAny = PermissionNames.ChatMessageDeleteAny;

    /// <inheritdoc cref="PermissionNames.ChatMessagePin"/>
    public const string ChatMessagePin = PermissionNames.ChatMessagePin;

    /// <inheritdoc cref="PermissionNames.ChatMentionAll"/>
    public const string ChatMentionAll = PermissionNames.ChatMentionAll;

    /// <inheritdoc cref="PermissionNames.ChatRoomManageMembers"/>
    public const string ChatRoomManageMembers = PermissionNames.ChatRoomManageMembers;

    /// <inheritdoc cref="PermissionNames.ChatRoomAdminister"/>
    public const string ChatRoomAdminister = PermissionNames.ChatRoomAdminister;

    /// <inheritdoc cref="PermissionNames.OmnichannelConversationRead"/>
    public const string OmnichannelConversationRead = PermissionNames.OmnichannelConversationRead;

    /// <inheritdoc cref="PermissionNames.OmnichannelConversationHandle"/>
    public const string OmnichannelConversationHandle = PermissionNames.OmnichannelConversationHandle;

    /// <inheritdoc cref="PermissionNames.OmnichannelConversationAssign"/>
    public const string OmnichannelConversationAssign = PermissionNames.OmnichannelConversationAssign;

    /// <inheritdoc cref="PermissionNames.OmnichannelPipelineOwn"/>
    public const string OmnichannelPipelineOwn = PermissionNames.OmnichannelPipelineOwn;

    /// <inheritdoc cref="PermissionNames.OmnichannelNoteWrite"/>
    public const string OmnichannelNoteWrite = PermissionNames.OmnichannelNoteWrite;

    /// <inheritdoc cref="PermissionNames.OmnichannelQuickReplyManage"/>
    public const string OmnichannelQuickReplyManage = PermissionNames.OmnichannelQuickReplyManage;

    /// <inheritdoc cref="PermissionNames.OmnichannelChannelAccountManage"/>
    public const string OmnichannelChannelAccountManage = PermissionNames.OmnichannelChannelAccountManage;

    /// <inheritdoc cref="PermissionNames.OmnichannelFriendRequestSend"/>
    public const string OmnichannelFriendRequestSend = PermissionNames.OmnichannelFriendRequestSend;

    /// <inheritdoc cref="PermissionNames.OmnichannelReportRead"/>
    public const string OmnichannelReportRead = PermissionNames.OmnichannelReportRead;

    /// <inheritdoc cref="PermissionNames.ComplianceOverseeRead"/>
    public const string ComplianceOverseeRead = PermissionNames.ComplianceOverseeRead;

    /// <inheritdoc cref="PermissionNames.ComplianceAuditRead"/>
    public const string ComplianceAuditRead = PermissionNames.ComplianceAuditRead;

    /// <inheritdoc cref="PermissionNames.ComplianceExport"/>
    public const string ComplianceExport = PermissionNames.ComplianceExport;

    /// <inheritdoc cref="PermissionNames.ComplianceErase"/>
    public const string ComplianceErase = PermissionNames.ComplianceErase;

    /// <inheritdoc cref="PermissionNames.StaffRecordRead"/>
    public const string StaffRecordRead = PermissionNames.StaffRecordRead;

    /// <inheritdoc cref="PermissionNames.StaffRecordManage"/>
    public const string StaffRecordManage = PermissionNames.StaffRecordManage;

    /// <inheritdoc cref="PermissionNames.StaffRecordReveal"/>
    public const string StaffRecordReveal = PermissionNames.StaffRecordReveal;

    /// <inheritdoc cref="PermissionNames.ComplianceFileRead"/>
    public const string ComplianceFileRead = PermissionNames.ComplianceFileRead;

    /// <inheritdoc cref="PermissionNames.ComplianceFileDelete"/>
    public const string ComplianceFileDelete = PermissionNames.ComplianceFileDelete;

    private static readonly FrozenSet<string> s_allNodes = FrozenSet.ToFrozenSet(
        [
            SessionManageOwn,
            PasswordChangeOwn,
            OrganizationMemberRead,
            OrganizationMemberCreate,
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
            ReadOnlySpan<char> prefix = trimmed.AsSpan(0, trimmed.Length - 1);
            foreach (string known in s_allNodes)
            {
                if (!IsSensitiveExplicitOnly(known)
                    && known.AsSpan().StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }

            return false;
        }

        return s_allNodes.Contains(trimmed);
    }
}
