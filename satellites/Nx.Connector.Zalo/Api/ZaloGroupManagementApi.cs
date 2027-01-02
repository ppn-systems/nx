// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Zalo.Net;
using Zalo.Net.Contracts;

namespace Nx.Connector.Zalo.Api;

/// <summary>Group administration, roster, settings, invite link, and invite-box operations behind a fakeable seam.</summary>
internal interface IZaloGroupManagementApi
{
    Task<ZaloGroupDetail?> GetGroupInfoAsync(ZaloSession session, string groupId, CancellationToken ct);

    Task<IReadOnlyList<ZaloGroupDetail>> GetGroupInfosAsync(ZaloSession session, IReadOnlyList<string> groupIds, CancellationToken ct);

    Task<IReadOnlyList<ZaloGroupMember>> GetGroupMembersAsync(ZaloSession session, string groupId, CancellationToken ct);

    Task<ZaloGroupCreateResult> CreateGroupAsync(ZaloSession session, string name, IEnumerable<string> memberIds, CancellationToken ct);

    Task ChangeGroupNameAsync(ZaloSession session, string groupId, string newName, CancellationToken ct);

    Task ChangeGroupAvatarAsync(ZaloSession session, string groupId, byte[] imageBytes, string fileName, int width, int height, CancellationToken ct);

    Task UpdateGroupSettingsAsync(ZaloSession session, string groupId, ZaloGroupSettingsOptions options, CancellationToken ct);

    Task LeaveGroupAsync(ZaloSession session, string groupId, bool silent, CancellationToken ct);

    Task LeaveGroupSilentlyAsync(ZaloSession session, string groupId, CancellationToken ct);

    Task DisperseGroupAsync(ZaloSession session, string groupId, CancellationToken ct);

    Task AddUserToGroupAsync(ZaloSession session, string groupId, IEnumerable<string> memberIds, CancellationToken ct);

    Task InviteUserToGroupsAsync(ZaloSession session, string userId, IReadOnlyList<string> groupIds, CancellationToken ct);

    Task RemoveUserFromGroupAsync(ZaloSession session, string groupId, IEnumerable<string> memberIds, CancellationToken ct);

    Task KickGroupMemberAsync(ZaloSession session, string groupId, string memberId, CancellationToken ct);

    Task PromoteGroupAdminAsync(ZaloSession session, string groupId, string memberId, CancellationToken ct);

    Task RemoveGroupDeputyAsync(ZaloSession session, string groupId, string[] memberIds, CancellationToken ct);

    Task ChangeGroupOwnerAsync(ZaloSession session, string groupId, string newOwnerId, CancellationToken ct);

    Task<IReadOnlyList<string>> GetPendingGroupMembersAsync(ZaloSession session, string groupId, CancellationToken ct);

    Task ReviewJoinRequestsAsync(ZaloSession session, string groupId, string[] memberIds, bool approve, CancellationToken ct);

    Task<IReadOnlyList<string>> GetGroupBlockedMembersAsync(ZaloSession session, string groupId, int page, int count, CancellationToken ct);

    Task AddGroupBlockedMemberAsync(ZaloSession session, string groupId, string[] memberIds, CancellationToken ct);

    Task RemoveGroupBlockedMemberAsync(ZaloSession session, string groupId, string[] memberIds, CancellationToken ct);

    Task<ZaloGroupLinkDetail> GetGroupLinkDetailAsync(ZaloSession session, string groupId, CancellationToken ct);

    Task<ZaloGroupLinkDetail> EnableGroupLinkAsync(ZaloSession session, string groupId, CancellationToken ct);

    Task DisableGroupLinkAsync(ZaloSession session, string groupId, CancellationToken ct);

    Task<ZaloGroupInfo> GetGroupLinkInfoAsync(ZaloSession session, string groupLink, int memberPage, CancellationToken ct);

    Task JoinGroupViaLinkAsync(ZaloSession session, string groupLink, CancellationToken ct);

    Task<IReadOnlyList<ZaloGroupInvitation>> GetGroupInviteBoxListAsync(ZaloSession session, int page, int count, CancellationToken ct);

    Task<ZaloGroupInvitation?> GetGroupInviteBoxInfoAsync(ZaloSession session, string groupId, int mpage, int mcount, CancellationToken ct);

    Task JoinGroupInviteBoxAsync(ZaloSession session, string groupId, CancellationToken ct);

    Task DeleteGroupInviteBoxAsync(ZaloSession session, IReadOnlyList<string> groupIds, bool blockFutureInvites, CancellationToken ct);
}

internal sealed class ZaloGroupManagementApi : IZaloGroupManagementApi
{
    public async Task<ZaloGroupDetail?> GetGroupInfoAsync(ZaloSession session, string groupId, CancellationToken ct)
    {
        using ZaloWebClient client = new(session.Proxy);
        return await client.GetGroupInfoAsync(session, groupId, ct).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<ZaloGroupDetail>> GetGroupInfosAsync(ZaloSession session, IReadOnlyList<string> groupIds, CancellationToken ct)
    {
        using ZaloWebClient client = new(session.Proxy);
        return await client.GetGroupInfosAsync(session, groupIds, ct).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<ZaloGroupMember>> GetGroupMembersAsync(ZaloSession session, string groupId, CancellationToken ct)
    {
        using ZaloWebClient client = new(session.Proxy);
        return await client.GetGroupMembersAsync(session, groupId, ct).ConfigureAwait(false);
    }

    public Task<ZaloGroupCreateResult> CreateGroupAsync(ZaloSession session, string name, IEnumerable<string> memberIds, CancellationToken ct)
        => ZaloWebClient.CreateGroupAsync(session, name, memberIds, ct);

    public Task ChangeGroupNameAsync(ZaloSession session, string groupId, string newName, CancellationToken ct)
        => ZaloWebClient.ChangeGroupNameAsync(session, groupId, newName, ct);

    public async Task ChangeGroupAvatarAsync(ZaloSession session, string groupId, byte[] imageBytes, string fileName, int width, int height, CancellationToken ct)
    {
        using ZaloWebClient client = new(session.Proxy);
        await client.ChangeGroupAvatarAsync(session, groupId, imageBytes, fileName, width, height, ct).ConfigureAwait(false);
    }

    public async Task UpdateGroupSettingsAsync(ZaloSession session, string groupId, ZaloGroupSettingsOptions options, CancellationToken ct)
    {
        using ZaloWebClient client = new(session.Proxy);
        await client.UpdateGroupSettingsAsync(session, groupId, options, ct).ConfigureAwait(false);
    }

    public Task LeaveGroupAsync(ZaloSession session, string groupId, bool silent, CancellationToken ct)
        => ZaloWebClient.LeaveGroupAsync(session, groupId, silent, ct);

    public async Task LeaveGroupSilentlyAsync(ZaloSession session, string groupId, CancellationToken ct)
    {
        using ZaloWebClient client = new(session.Proxy);
        await client.LeaveGroupSilentlyAsync(session, groupId, ct).ConfigureAwait(false);
    }

    public async Task DisperseGroupAsync(ZaloSession session, string groupId, CancellationToken ct)
    {
        using ZaloWebClient client = new(session.Proxy);
        await client.DisperseGroupAsync(session, groupId, ct).ConfigureAwait(false);
    }

    public Task AddUserToGroupAsync(ZaloSession session, string groupId, IEnumerable<string> memberIds, CancellationToken ct)
        => ZaloWebClient.AddUserToGroupAsync(session, groupId, memberIds, ct);

    public async Task InviteUserToGroupsAsync(ZaloSession session, string userId, IReadOnlyList<string> groupIds, CancellationToken ct)
    {
        using ZaloWebClient client = new(session.Proxy);
        await client.InviteUserToGroupsAsync(session, userId, groupIds, ct).ConfigureAwait(false);
    }

    public Task RemoveUserFromGroupAsync(ZaloSession session, string groupId, IEnumerable<string> memberIds, CancellationToken ct)
        => ZaloWebClient.RemoveUserFromGroupAsync(session, groupId, memberIds, ct);

    public async Task KickGroupMemberAsync(ZaloSession session, string groupId, string memberId, CancellationToken ct)
    {
        using ZaloWebClient client = new(session.Proxy);
        await client.KickGroupMemberAsync(session, groupId, memberId, ct).ConfigureAwait(false);
    }

    public async Task PromoteGroupAdminAsync(ZaloSession session, string groupId, string memberId, CancellationToken ct)
    {
        using ZaloWebClient client = new(session.Proxy);
        await client.PromoteGroupAdminAsync(session, groupId, memberId, ct).ConfigureAwait(false);
    }

    public async Task RemoveGroupDeputyAsync(ZaloSession session, string groupId, string[] memberIds, CancellationToken ct)
    {
        using ZaloWebClient client = new(session.Proxy);
        await client.RemoveGroupDeputyAsync(session, groupId, memberIds, ct).ConfigureAwait(false);
    }

    public async Task ChangeGroupOwnerAsync(ZaloSession session, string groupId, string newOwnerId, CancellationToken ct)
    {
        using ZaloWebClient client = new(session.Proxy);
        await client.ChangeGroupOwnerAsync(session, groupId, newOwnerId, ct).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<string>> GetPendingGroupMembersAsync(ZaloSession session, string groupId, CancellationToken ct)
    {
        using ZaloWebClient client = new(session.Proxy);
        return await client.GetPendingGroupMembersAsync(session, groupId, ct).ConfigureAwait(false);
    }

    public async Task ReviewJoinRequestsAsync(ZaloSession session, string groupId, string[] memberIds, bool approve, CancellationToken ct)
    {
        using ZaloWebClient client = new(session.Proxy);
        await client.ReviewJoinRequestsAsync(session, groupId, memberIds, approve, ct).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<string>> GetGroupBlockedMembersAsync(ZaloSession session, string groupId, int page, int count, CancellationToken ct)
    {
        using ZaloWebClient client = new(session.Proxy);
        return await client.GetGroupBlockedMembersAsync(session, groupId, page, count, ct).ConfigureAwait(false);
    }

    public async Task AddGroupBlockedMemberAsync(ZaloSession session, string groupId, string[] memberIds, CancellationToken ct)
    {
        using ZaloWebClient client = new(session.Proxy);
        await client.AddGroupBlockedMemberAsync(session, groupId, memberIds, ct).ConfigureAwait(false);
    }

    public async Task RemoveGroupBlockedMemberAsync(ZaloSession session, string groupId, string[] memberIds, CancellationToken ct)
    {
        using ZaloWebClient client = new(session.Proxy);
        await client.RemoveGroupBlockedMemberAsync(session, groupId, memberIds, ct).ConfigureAwait(false);
    }

    public async Task<ZaloGroupLinkDetail> GetGroupLinkDetailAsync(ZaloSession session, string groupId, CancellationToken ct)
    {
        using ZaloWebClient client = new(session.Proxy);
        return await client.GetGroupLinkDetailAsync(session, groupId, ct).ConfigureAwait(false);
    }

    public async Task<ZaloGroupLinkDetail> EnableGroupLinkAsync(ZaloSession session, string groupId, CancellationToken ct)
    {
        using ZaloWebClient client = new(session.Proxy);
        return await client.EnableGroupLinkAsync(session, groupId, ct).ConfigureAwait(false);
    }

    public async Task DisableGroupLinkAsync(ZaloSession session, string groupId, CancellationToken ct)
    {
        using ZaloWebClient client = new(session.Proxy);
        await client.DisableGroupLinkAsync(session, groupId, ct).ConfigureAwait(false);
    }

    public async Task<ZaloGroupInfo> GetGroupLinkInfoAsync(ZaloSession session, string groupLink, int memberPage, CancellationToken ct)
    {
        using ZaloWebClient client = new(session.Proxy);
        return await client.GetGroupLinkInfoAsync(session, groupLink, memberPage, ct).ConfigureAwait(false);
    }

    public async Task JoinGroupViaLinkAsync(ZaloSession session, string groupLink, CancellationToken ct)
    {
        using ZaloWebClient client = new(session.Proxy);
        await client.JoinGroupViaLinkAsync(session, groupLink, ct).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<ZaloGroupInvitation>> GetGroupInviteBoxListAsync(ZaloSession session, int page, int count, CancellationToken ct)
    {
        using ZaloWebClient client = new(session.Proxy);
        return await client.GetGroupInviteBoxListAsync(session, page, count, ct).ConfigureAwait(false);
    }

    public async Task<ZaloGroupInvitation?> GetGroupInviteBoxInfoAsync(ZaloSession session, string groupId, int mpage, int mcount, CancellationToken ct)
    {
        using ZaloWebClient client = new(session.Proxy);
        return await client.GetGroupInviteBoxInfoAsync(session, groupId, mpage, mcount, ct).ConfigureAwait(false);
    }

    public async Task JoinGroupInviteBoxAsync(ZaloSession session, string groupId, CancellationToken ct)
    {
        using ZaloWebClient client = new(session.Proxy);
        await client.JoinGroupInviteBoxAsync(session, groupId, ct).ConfigureAwait(false);
    }

    public async Task DeleteGroupInviteBoxAsync(ZaloSession session, IReadOnlyList<string> groupIds, bool blockFutureInvites, CancellationToken ct)
    {
        using ZaloWebClient client = new(session.Proxy);
        await client.DeleteGroupInviteBoxAsync(session, groupIds, blockFutureInvites, ct).ConfigureAwait(false);
    }
}
