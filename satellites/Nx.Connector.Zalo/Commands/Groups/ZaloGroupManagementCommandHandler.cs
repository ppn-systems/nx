// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Omnichannel.Commands;
using Nx.Connector.Zalo.Api;
using Nx.Contracts.Omnichannel.Operations;
using Nx.Domain.Omnichannel.Accounts;
using Zalo.Net.Contracts;

namespace Nx.Connector.Zalo.Commands.Groups;

/// <summary>Executes group administration, roster, invite-link, and invite-box operations.</summary>
internal sealed class ZaloGroupManagementCommandHandler
{
    private readonly IZaloGroupManagementApi _api;
    private readonly ZaloOperationCommandSupport _support;

    public ZaloGroupManagementCommandHandler(IZaloGroupManagementApi api, ZaloOperationCommandSupport support)
    {
        ArgumentNullException.ThrowIfNull(api);
        ArgumentNullException.ThrowIfNull(support);
        _api = api;
        _support = support;
    }

    public async Task<ChannelOperationCommandResult> ExecuteAsync(
        ConnectorCommandRecord command,
        ZaloSession session,
        ChannelWorkspaceOperationKind kind,
        ChannelWorkspaceCommandRequest req,
        CancellationToken ct)
    {
        string groupId = string.IsNullOrEmpty(req.TargetId) ? req.ProviderThreadId : req.TargetId;
        switch ((int)kind)
        {
            case (int)ChannelWorkspaceOperationKind.GetGroupInfo:
                {
                    ZaloGroupDetail? detail = await _api.GetGroupInfoAsync(session, groupId, ct).ConfigureAwait(false);
                    return detail is null
                        ? new ChannelOperationCommandResult(ConnectorCommandStatuses.Failed, Reason: ConnectorCommandReasons.NotFound)
                        : MapGroupDetails([detail]);
                }
            case (int)ChannelWorkspaceOperationKind.GetGroupInfos:
                {
                    IReadOnlyList<ZaloGroupDetail> details = await _api.GetGroupInfosAsync(session, req.Items ?? [groupId], ct).ConfigureAwait(false);
                    return MapGroupDetails(details);
                }
            case (int)ChannelWorkspaceOperationKind.ListGroupMembers:
                {
                    IReadOnlyList<ZaloGroupMember> members = await _api.GetGroupMembersAsync(session, groupId, ct).ConfigureAwait(false);
                    return new ChannelOperationCommandResult(
                        ConnectorCommandStatuses.Completed,
                        NumberResult: members.Count,
                        Items: [.. members.Select(static m => new ChannelOperationItemPayload(m.UserId ?? string.Empty, Title: m.DisplayName ?? string.Empty, Subtitle: m.ZaloName ?? string.Empty, Badge: m.Role.ToString()))]);
                }
            case (int)ChannelWorkspaceOperationKind.CreateGroup:
                {
                    ZaloGroupCreateResult created = await _api.CreateGroupAsync(session, req.TextValue, req.Items ?? [], ct).ConfigureAwait(false);
                    return new ChannelOperationCommandResult(ConnectorCommandStatuses.Completed, TextResult: created.GroupId ?? string.Empty, NumberResult: created.ErrorMembers?.Count ?? 0);
                }
            case (int)ChannelWorkspaceOperationKind.ChangeGroupName:
                await _api.ChangeGroupNameAsync(session, groupId, req.TextValue, ct).ConfigureAwait(false);
                return new ChannelOperationCommandResult(ConnectorCommandStatuses.Completed);
            case (int)ChannelWorkspaceOperationKind.ChangeGroupAvatar:
                {
                    (byte[]? bytes, string fileName, string? error) = await _support.LoadAttachmentBytesAsync(command.OrganizationId, req.AttachmentObjectId, ct).ConfigureAwait(false);
                    if (bytes is null)
                    {
                        return new ChannelOperationCommandResult(ConnectorCommandStatuses.Failed, Reason: error);
                    }

                    int size = req.NumberValue > 0 ? (int)req.NumberValue : 512;
                    await _api.ChangeGroupAvatarAsync(session, groupId, bytes, fileName, size, size, ct).ConfigureAwait(false);
                    return new ChannelOperationCommandResult(ConnectorCommandStatuses.Completed);
                }
            case (int)ChannelWorkspaceOperationKind.UpdateGroupSettings:
                {
                    int mask = (int)req.NumberValue;
                    ZaloGroupSettingsOptions options = new(
                        (mask & 1) != 0,
                        (mask & 2) != 0,
                        (mask & 4) != 0,
                        (mask & 8) != 0,
                        (mask & 16) != 0,
                        (mask & 32) != 0,
                        (mask & 64) != 0,
                        (mask & 128) != 0,
                        (mask & 256) != 0);
                    await _api.UpdateGroupSettingsAsync(session, groupId, options, ct).ConfigureAwait(false);
                    return new ChannelOperationCommandResult(ConnectorCommandStatuses.Completed);
                }
            case (int)ChannelWorkspaceOperationKind.LeaveGroup:
                await _api.LeaveGroupAsync(session, groupId, req.FlagValue, ct).ConfigureAwait(false);
                return new ChannelOperationCommandResult(ConnectorCommandStatuses.Completed);
            case (int)ChannelWorkspaceOperationKind.LeaveGroupSilently:
                await _api.LeaveGroupSilentlyAsync(session, groupId, ct).ConfigureAwait(false);
                return new ChannelOperationCommandResult(ConnectorCommandStatuses.Completed);
            case (int)ChannelWorkspaceOperationKind.DisperseGroup:
                await _api.DisperseGroupAsync(session, groupId, ct).ConfigureAwait(false);
                return new ChannelOperationCommandResult(ConnectorCommandStatuses.Completed);
            case (int)ChannelWorkspaceOperationKind.AddUsersToGroup:
                await _api.AddUserToGroupAsync(session, groupId, req.Items ?? [], ct).ConfigureAwait(false);
                return new ChannelOperationCommandResult(ConnectorCommandStatuses.Completed);
            case (int)ChannelWorkspaceOperationKind.InviteUserToGroups:
                await _api.InviteUserToGroupsAsync(session, req.TargetId, req.Items ?? [], ct).ConfigureAwait(false);
                return new ChannelOperationCommandResult(ConnectorCommandStatuses.Completed);
            case (int)ChannelWorkspaceOperationKind.RemoveUsersFromGroup:
                await _api.RemoveUserFromGroupAsync(session, groupId, req.Items ?? [], ct).ConfigureAwait(false);
                return new ChannelOperationCommandResult(ConnectorCommandStatuses.Completed);
            case (int)ChannelWorkspaceOperationKind.KickGroupMember:
                await _api.KickGroupMemberAsync(session, req.ProviderThreadId, req.TargetId, ct).ConfigureAwait(false);
                return new ChannelOperationCommandResult(ConnectorCommandStatuses.Completed);
            case (int)ChannelWorkspaceOperationKind.PromoteGroupAdmin:
                await _api.PromoteGroupAdminAsync(session, req.ProviderThreadId, req.TargetId, ct).ConfigureAwait(false);
                return new ChannelOperationCommandResult(ConnectorCommandStatuses.Completed);
            case (int)ChannelWorkspaceOperationKind.RemoveGroupDeputy:
                await _api.RemoveGroupDeputyAsync(session, groupId, req.Items ?? [req.TargetId], ct).ConfigureAwait(false);
                return new ChannelOperationCommandResult(ConnectorCommandStatuses.Completed);
            case (int)ChannelWorkspaceOperationKind.ChangeGroupOwner:
                await _api.ChangeGroupOwnerAsync(session, req.ProviderThreadId, req.TargetId, ct).ConfigureAwait(false);
                return new ChannelOperationCommandResult(ConnectorCommandStatuses.Completed);
            case (int)ChannelWorkspaceOperationKind.ListPendingGroupMembers:
                {
                    IReadOnlyList<string> ids = await _api.GetPendingGroupMembersAsync(session, groupId, ct).ConfigureAwait(false);
                    return new ChannelOperationCommandResult(ConnectorCommandStatuses.Completed, NumberResult: ids.Count, Items: [.. ids.Select(static id => new ChannelOperationItemPayload(id, Title: id))]);
                }
            case (int)ChannelWorkspaceOperationKind.ReviewJoinRequests:
                await _api.ReviewJoinRequestsAsync(session, groupId, req.Items ?? [req.TargetId], req.FlagValue, ct).ConfigureAwait(false);
                return new ChannelOperationCommandResult(ConnectorCommandStatuses.Completed);
            case (int)ChannelWorkspaceOperationKind.ListGroupBlockedMembers:
                {
                    int page = req.NumberValue > 0 ? (int)req.NumberValue : 1;
                    int count = req.SecondNumberValue > 0 ? (int)req.SecondNumberValue : 20;
                    IReadOnlyList<string> ids = await _api.GetGroupBlockedMembersAsync(session, groupId, page, count, ct).ConfigureAwait(false);
                    return new ChannelOperationCommandResult(ConnectorCommandStatuses.Completed, NumberResult: ids.Count, Items: [.. ids.Select(static id => new ChannelOperationItemPayload(id, Title: id))]);
                }
            case (int)ChannelWorkspaceOperationKind.AddGroupBlockedMembers:
                await _api.AddGroupBlockedMemberAsync(session, groupId, req.Items ?? [req.TargetId], ct).ConfigureAwait(false);
                return new ChannelOperationCommandResult(ConnectorCommandStatuses.Completed);
            case (int)ChannelWorkspaceOperationKind.RemoveGroupBlockedMembers:
                await _api.RemoveGroupBlockedMemberAsync(session, groupId, req.Items ?? [req.TargetId], ct).ConfigureAwait(false);
                return new ChannelOperationCommandResult(ConnectorCommandStatuses.Completed);
            case (int)ChannelWorkspaceOperationKind.GetGroupLinkDetail:
                {
                    ZaloGroupLinkDetail link = await _api.GetGroupLinkDetailAsync(session, groupId, ct).ConfigureAwait(false);
                    return new ChannelOperationCommandResult(ConnectorCommandStatuses.Completed, TextResult: link.Link ?? string.Empty, Items: [new ChannelOperationItemPayload(groupId, Title: link.Link ?? string.Empty, TimestampUnixMs: link.ExpirationDate, Enabled: link.Enabled)]);
                }
            case (int)ChannelWorkspaceOperationKind.EnableGroupLink:
                {
                    ZaloGroupLinkDetail link = await _api.EnableGroupLinkAsync(session, groupId, ct).ConfigureAwait(false);
                    return new ChannelOperationCommandResult(ConnectorCommandStatuses.Completed, TextResult: link.Link ?? string.Empty, Items: [new ChannelOperationItemPayload(groupId, Title: link.Link ?? string.Empty, TimestampUnixMs: link.ExpirationDate, Enabled: link.Enabled)]);
                }
            case (int)ChannelWorkspaceOperationKind.DisableGroupLink:
                await _api.DisableGroupLinkAsync(session, groupId, ct).ConfigureAwait(false);
                return new ChannelOperationCommandResult(ConnectorCommandStatuses.Completed);
            case (int)ChannelWorkspaceOperationKind.GetGroupLinkInfo:
                {
                    int page = req.NumberValue > 0 ? (int)req.NumberValue : 1;
                    ZaloGroupInfo info = await _api.GetGroupLinkInfoAsync(session, req.TargetId, page, ct).ConfigureAwait(false);
                    return new ChannelOperationCommandResult(ConnectorCommandStatuses.Completed, TextResult: info.Name ?? string.Empty, NumberResult: info.MemberCount, Items: [new ChannelOperationItemPayload(info.GroupId ?? string.Empty, Title: info.Name ?? string.Empty, Count: info.MemberCount)]);
                }
            case (int)ChannelWorkspaceOperationKind.JoinGroupViaLink:
                await _api.JoinGroupViaLinkAsync(session, req.TargetId, ct).ConfigureAwait(false);
                return new ChannelOperationCommandResult(ConnectorCommandStatuses.Completed);
            case (int)ChannelWorkspaceOperationKind.ListGroupInviteBox:
                {
                    int page = req.NumberValue > 0 ? (int)req.NumberValue : 1;
                    int count = req.SecondNumberValue > 0 ? (int)req.SecondNumberValue : 20;
                    IReadOnlyList<ZaloGroupInvitation> invites = await _api.GetGroupInviteBoxListAsync(session, page, count, ct).ConfigureAwait(false);
                    return new ChannelOperationCommandResult(
                        ConnectorCommandStatuses.Completed,
                        NumberResult: invites.Count,
                        Items: [.. invites.Select(static i => new ChannelOperationItemPayload(i.GroupId ?? string.Empty, SecondaryId: i.InviterUid ?? string.Empty, Title: i.GroupName ?? string.Empty, Subtitle: i.InviterName ?? string.Empty, Count: i.TotalMembers))]);
                }
            case (int)ChannelWorkspaceOperationKind.GetGroupInviteBoxInfo:
                {
                    int page = req.NumberValue > 0 ? (int)req.NumberValue : 1;
                    int count = req.SecondNumberValue > 0 ? (int)req.SecondNumberValue : 20;
                    ZaloGroupInvitation? invite = await _api.GetGroupInviteBoxInfoAsync(session, groupId, page, count, ct).ConfigureAwait(false);
                    return invite is null
                        ? new ChannelOperationCommandResult(ConnectorCommandStatuses.Failed, Reason: ConnectorCommandReasons.NotFound)
                        : new ChannelOperationCommandResult(
                            ConnectorCommandStatuses.Completed,
                            TextResult: invite.GroupName ?? string.Empty,
                            NumberResult: invite.TotalMembers,
                            Items: [new ChannelOperationItemPayload(invite.GroupId ?? string.Empty, SecondaryId: invite.InviterUid ?? string.Empty, Title: invite.GroupName ?? string.Empty, Subtitle: invite.InviterName ?? string.Empty, Count: invite.TotalMembers)]);
                }
            case (int)ChannelWorkspaceOperationKind.JoinGroupInviteBox:
                await _api.JoinGroupInviteBoxAsync(session, groupId, ct).ConfigureAwait(false);
                return new ChannelOperationCommandResult(ConnectorCommandStatuses.Completed);
            case (int)ChannelWorkspaceOperationKind.DeleteGroupInviteBox:
                await _api.DeleteGroupInviteBoxAsync(session, req.Items ?? [groupId], req.FlagValue, ct).ConfigureAwait(false);
                return new ChannelOperationCommandResult(ConnectorCommandStatuses.Completed);
            default:
                return new ChannelOperationCommandResult(ConnectorCommandStatuses.Failed, Reason: ConnectorCommandReasons.UnsupportedCommand);
        }
    }

    private static ChannelOperationCommandResult MapGroupDetails(IReadOnlyList<ZaloGroupDetail> details)
        => new(
            ConnectorCommandStatuses.Completed,
            NumberResult: details.Count,
            TextResult: details.Count > 0 ? details[0].Name ?? string.Empty : string.Empty,
            Items: [.. details.Select(static g => new ChannelOperationItemPayload(g.GroupId ?? string.Empty, SecondaryId: g.GlobalId ?? string.Empty, Title: g.Name ?? string.Empty, Subtitle: g.Description ?? string.Empty, Count: g.TotalMembers, Enabled: g.IsPostingRestricted))]);
}
