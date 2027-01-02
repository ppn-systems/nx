// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Linq;
using System.Reflection;
using Nx.Contracts.Identity.Roles;
using Xunit;

namespace Nx.Contracts.Tests.Identity;

/// <summary>Stored roles hold the values of <see cref="PermissionNames"/>, so the whole list is written out here.</summary>
public sealed class PermissionNamesTests
{
    private static readonly (string Name, string Node)[] s_stored =
    [
        ("SessionManageOwn", "session.manage_own"),
        ("PasswordChangeOwn", "profile.password.change_own"),
        ("OrganizationMemberRead", "organization.member.read"),
        ("OrganizationMemberCreate", "organization.member.create"),
        ("OrganizationMemberUpdate", "organization.member.update"),
        ("OrganizationMemberDisable", "organization.member.disable"),
        ("OrganizationRoleRead", "organization.role.read"),
        ("OrganizationRoleManage", "organization.role.manage"),
        ("OrganizationUnitManage", "organization.unit.manage"),
        ("OrganizationRoleAssign", "organization.role.assign"),
        ("OrganizationSessionRevokeAny", "organization.session.revoke_any"),
        ("OrganizationSettingsManage", "organization.settings.manage"),
        ("OrganizationAnnouncementManage", "organization.announcement.manage"),
        ("ChatDirectOpen", "chat.direct.open"),
        ("ChatChannelJoinPublic", "chat.channel.join_public"),
        ("ChatChannelCreatePublic", "chat.channel.create_public"),
        ("ChatChannelCreatePrivate", "chat.channel.create_private"),
        ("ChatMessagePost", "chat.message.post"),
        ("ChatMessageEditOwn", "chat.message.edit_own"),
        ("ChatMessageDeleteOwn", "chat.message.delete_own"),
        ("ChatMessageDeleteAny", "chat.message.delete_any"),
        ("ChatMessagePin", "chat.message.pin"),
        ("ChatMentionAll", "chat.mention.all"),
        ("ChatRoomManageMembers", "chat.room.manage_members"),
        ("ChatRoomAdminister", "chat.room.administer"),
        ("OmnichannelConversationRead", "omnichannel.conversation.read"),
        ("OmnichannelConversationHandle", "omnichannel.conversation.handle"),
        ("OmnichannelConversationAssign", "omnichannel.conversation.assign"),
        ("OmnichannelPipelineOwn", "omnichannel.pipeline.own"),
        ("OmnichannelNoteWrite", "omnichannel.note.write"),
        ("OmnichannelQuickReplyManage", "omnichannel.quick_reply.manage"),
        ("OmnichannelChannelAccountManage", "omnichannel.channel_account.manage"),
        ("OmnichannelFriendRequestSend", "omnichannel.friend_request.send"),
        ("OmnichannelReportRead", "omnichannel.report.read"),
        ("ComplianceOverseeRead", "compliance.oversee.read"),
        ("ComplianceAuditRead", "compliance.audit.read"),
        ("ComplianceExport", "compliance.export"),
        ("ComplianceErase", "compliance.erase"),
        ("StaffRecordRead", "staff.record.read"),
        ("StaffRecordManage", "staff.record.manage"),
        ("StaffRecordReveal", "staff.record.reveal"),
        ("ComplianceFileRead", "compliance.file.read"),
        ("ComplianceFileDelete", "compliance.file.delete"),
    ];

    [Fact]
    public void EveryName_HoldsTheNodeThatRolesStore()
    {
        (string Name, string Node)[] declared = [.. typeof(PermissionNames)
            .GetFields(BindingFlags.Public | BindingFlags.Static)
            .Select(static field => (field.Name, (string)field.GetRawConstantValue()!))];

        Assert.Equal(
            s_stored.OrderBy(static p => p.Name, StringComparer.Ordinal),
            declared.OrderBy(static p => p.Name, StringComparer.Ordinal));
    }
}
