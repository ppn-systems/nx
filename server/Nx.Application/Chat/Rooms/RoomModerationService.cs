// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Chat.Rooms;
using Nx.Abstractions.Context;
using Nx.Abstractions.Persistence.Chat.Rooms;
using Nx.Abstractions.Persistence.Storage;
using Nx.Abstractions.Realtime;
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Common;
using Nx.Contracts.Storage;
using Nx.Domain.Chat;
using Nx.Domain.Chat.Rooms;
using Nx.Domain.Identifiers;
using Nx.Domain.Storage;

namespace Nx.Application.Chat.Rooms;

/// <summary>
/// Implements room member moderation, group profile/policy management, and room deletion.
/// </summary>
public sealed class RoomModerationService : IRoomModerationService
{
    private readonly IRoomStore _roomStore;
    private readonly IRoomAccessStore _roomAccessStore;
    private readonly IRoomModerationStore _moderationStore;
    private readonly IConnectionGroupMembership _realtimeGroups;
    private readonly IChatRealtimeNotifier _chatNotifier;
    private readonly IStorageObjectStore _storageStore;
    private readonly TimeProvider _time;

    /// <summary>Initializes a new <see cref="RoomModerationService"/>.</summary>
    public RoomModerationService(
        IRoomStore roomStore,
        IRoomAccessStore roomAccessStore,
        IRoomModerationStore moderationStore,
        IConnectionGroupMembership realtimeGroups,
        IChatRealtimeNotifier chatNotifier,
        TimeProvider time,
        IStorageObjectStore storageStore)
    {
        ArgumentNullException.ThrowIfNull(roomStore);
        ArgumentNullException.ThrowIfNull(moderationStore);
        ArgumentNullException.ThrowIfNull(realtimeGroups);
        ArgumentNullException.ThrowIfNull(chatNotifier);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(storageStore);

        _roomStore = roomStore;
        _roomAccessStore = roomAccessStore;
        _moderationStore = moderationStore;
        _realtimeGroups = realtimeGroups;
        _chatNotifier = chatNotifier;
        _time = time;
        _storageStore = storageStore;
    }

    /// <inheritdoc />
    public async Task<(OpStatus Status, IReadOnlyList<RoomMemberSummaryRecord> Members)> ListRoomMembersAsync(
        RequestContext context,
        RoomId roomId,
        CancellationToken ct = default)
    {
        RoomAccessCheck access = await CallerRoomAccessGuard
            .RequireRoomMemberAsync(_roomAccessStore, context, roomId, ct: ct)
            .ConfigureAwait(false);
        if (!access.IsOk)
        {
            return (access.Status, []);
        }

        IReadOnlyList<RoomMemberSummaryRecord> members = await _moderationStore
            .ListRoomMemberSummariesAsync(context.OrganizationId, roomId, ct)
            .ConfigureAwait(false);

        return (OpStatus.Ok, members);
    }

    /// <inheritdoc />
    public async Task<OpStatus> RemoveRoomMemberAsync(
        RequestContext context,
        RoomId roomId,
        MemberId targetMemberId,
        CancellationToken ct = default)
    {
        if (roomId.IsEmpty || targetMemberId.IsEmpty || targetMemberId == context.MemberId)
        {
            return OpStatus.Invalid;
        }

        RoomAccessCheck access = await this.ResolveActorAsync(context, roomId, ct).ConfigureAwait(false);
        if (!access.IsOk)
        {
            return access.Status;
        }

        RoomRecord room = access.Room!;
        RoomMemberRecord? callerMembership = access.Membership;

        RoomMemberRecord? targetMembership = await _roomStore.GetRoomMemberAsync(context.OrganizationId, roomId, targetMemberId, ct).ConfigureAwait(false);
        if (targetMembership is null)
        {
            return OpStatus.NotFound;
        }

        if (!RoomAuthorizer.CanRemoveMember(context.Permissions, context.Role, room, callerMembership, targetMembership))
        {
            return OpStatus.Forbidden;
        }

        (bool removed, RoomInvitationId cancelledInvitationId) = await _moderationStore.RemoveRoomMemberAsync(context.OrganizationId, roomId, targetMemberId, ct).ConfigureAwait(false);
        if (!removed)
        {
            return OpStatus.NotFound;
        }

        // The removal has committed: a cancelled request must not stop the notices.
        await _realtimeGroups.RemoveMemberFromRoomGroupAsync(context.OrganizationId, targetMemberId, roomId, CancellationToken.None).ConfigureAwait(false);
        await _chatNotifier.PublishRoomListChangedAsync(
            context.OrganizationId,
            targetMemberId,
            roomId,
            RoomListChangeKind.Left,
            ct: CancellationToken.None).ConfigureAwait(false);
        await _chatNotifier.PublishRoomMembersChangedAsync(context.OrganizationId, roomId, context.ConnectionKey, CancellationToken.None).ConfigureAwait(false);
        if (!cancelledInvitationId.IsEmpty)
        {
            await _chatNotifier.PublishContactsChangedAsync(
                context.OrganizationId,
                targetMemberId,
                CancellationToken.None).ConfigureAwait(false);
        }

        return OpStatus.Ok;
    }

    /// <inheritdoc />
    public async Task<OpStatus> SetRoomMemberRoleAsync(
        RequestContext context,
        RoomId roomId,
        MemberId targetMemberId,
        RoomMemberRole role,
        CancellationToken ct = default)
    {
        if (roomId.IsEmpty || targetMemberId.IsEmpty || role == RoomMemberRole.Owner)
        {
            return OpStatus.Invalid;
        }

        RoomAccessCheck access = await this.ResolveActorAsync(context, roomId, ct).ConfigureAwait(false);
        if (!access.IsOk)
        {
            return access.Status;
        }

        RoomRecord room = access.Room!;
        RoomMemberRecord? callerMembership = access.Membership;

        if (room.Kind == RoomKind.Direct)
        {
            return OpStatus.Invalid;
        }

        RoomMemberRecord? targetMembership = await _roomStore.GetRoomMemberAsync(context.OrganizationId, roomId, targetMemberId, ct).ConfigureAwait(false);
        if (targetMembership is null)
        {
            return OpStatus.NotFound;
        }

        if (!RoomAuthorizer.CanSetMemberRole(context.Role, room, callerMembership, targetMembership, role))
        {
            return OpStatus.Forbidden;
        }

        bool updated = await _moderationStore.SetRoomMemberRoleAsync(context.OrganizationId, roomId, targetMemberId, role, ct).ConfigureAwait(false);
        if (!updated)
        {
            return OpStatus.NotFound;
        }

        // The role has committed: a cancelled request must not stop the notices.
        await _chatNotifier.PublishRoomListChangedAsync(
            context.OrganizationId,
            targetMemberId,
            roomId,
            RoomListChangeKind.MetadataUpdated,
            ct: CancellationToken.None).ConfigureAwait(false);
        if (targetMembership.Role != role)
        {
            await _chatNotifier.PublishRoomMembersChangedAsync(context.OrganizationId, roomId, context.ConnectionKey, CancellationToken.None).ConfigureAwait(false);
        }

        return OpStatus.Ok;
    }

    /// <inheritdoc />
    public async Task<OpStatus> UpdateRoomProfileAsync(
        RequestContext context,
        RoomId roomId,
        string name,
        string topic,
        StorageObjectId? avatarObjectId,
        CancellationToken ct = default)
    {
        if (roomId.IsEmpty || !ChatDomainPolicy.TryNormalizeChannelMetadata(name, topic, out string normalizedName, out string? normalizedTopic))
        {
            return OpStatus.Invalid;
        }

        RoomAccessCheck access = await this.ResolveActorAsync(context, roomId, ct).ConfigureAwait(false);
        if (!access.IsOk)
        {
            return access.Status;
        }

        RoomRecord room = access.Room!;
        RoomMemberRecord? callerMembership = access.Membership;

        if (!RoomAuthorizer.CanEditRoomProfile(context.Role, room, callerMembership))
        {
            return OpStatus.Forbidden;
        }

        // A managed (organization unit) room takes its name from the unit; topic and avatar stay editable.
        if (room.ManagedSource is not null && !string.Equals(normalizedName, room.Name, StringComparison.Ordinal))
        {
            return OpStatus.Forbidden;
        }

        if (avatarObjectId is { IsEmpty: false } avId)
        {
            StorageObjectRecord? avObj = await _storageStore.GetObjectAsync(context.OrganizationId, avId, ct).ConfigureAwait(false);
            if (avObj?.Purpose == StorageObjectPurpose.OmniMedia
                || !StorageDomainPolicy.IsValidCommittedObject(avObj, StorageObjectPurpose.RoomAvatar, roomId))
            {
                return OpStatus.Invalid;
            }
        }

        StorageObjectId? chosenAvatar = avatarObjectId is { IsEmpty: false } av ? av : null;
        (OpStatus status, RoomRecord? updated) = await _moderationStore
            .UpdateRoomProfileAsync(context.OrganizationId, roomId, normalizedName, normalizedTopic, chosenAvatar, ct)
            .ConfigureAwait(false);
        if (updated is null)
        {
            return status;
        }

        await this.NotifyRoomMembersMetadataUpdatedAsync(context.OrganizationId, roomId).ConfigureAwait(false);
        return OpStatus.Ok;
    }

    /// <inheritdoc />
    public async Task<OpStatus> UpdateRoomManagementAsync(
        RequestContext context,
        RoomId roomId,
        RoomMemberPermissions memberPermissions,
        bool highlightAdminMessages,
        bool allowNewMemberHistory,
        int disappearingSeconds,
        CancellationToken ct = default)
    {
        if (roomId.IsEmpty
            || !ChatDomainPolicy.IsValidMemberPermissions(memberPermissions)
            || !ChatDomainPolicy.IsValidDisappearingSeconds(disappearingSeconds))
        {
            return OpStatus.Invalid;
        }

        RoomAccessCheck access = await this.ResolveActorAsync(context, roomId, ct).ConfigureAwait(false);
        if (!access.IsOk)
        {
            return access.Status;
        }

        RoomRecord room = access.Room!;
        RoomMemberRecord? callerMembership = access.Membership;

        if (!RoomAuthorizer.CanManageRoomSettings(context.Role, room, callerMembership))
        {
            return OpStatus.Forbidden;
        }

        RoomRecord? updated = await _moderationStore
            .UpdateRoomManagementAsync(
                context.OrganizationId,
                roomId,
                memberPermissions,
                highlightAdminMessages,
                allowNewMemberHistory,
                disappearingSeconds,
                ct)
            .ConfigureAwait(false);

        if (updated is null)
        {
            return OpStatus.NotFound;
        }

        await this.NotifyRoomMembersMetadataUpdatedAsync(context.OrganizationId, roomId).ConfigureAwait(false);
        return OpStatus.Ok;
    }

    /// <inheritdoc />
    public async Task<OpStatus> SetRoomSharingBlockedAsync(
        RequestContext context,
        RoomId roomId,
        bool isBlocked,
        CancellationToken ct = default)
    {
        if (roomId.IsEmpty)
        {
            return OpStatus.Invalid;
        }

        RoomAccessCheck access = await this.ResolveActorAsync(context, roomId, ct).ConfigureAwait(false);
        if (!access.IsOk)
        {
            return access.Status;
        }

        RoomRecord room = access.Room!;
        RoomMemberRecord? callerMembership = access.Membership;

        if (!RoomAuthorizer.CanManageRoomSettings(context.Role, room, callerMembership))
        {
            return OpStatus.Forbidden;
        }

        if (room.IsSharingBlocked == isBlocked)
        {
            return OpStatus.Ok;
        }

        RoomRecord? updated = await _moderationStore
            .SetRoomSharingBlockedAsync(context.OrganizationId, roomId, isBlocked, ct)
            .ConfigureAwait(false);

        if (updated is null)
        {
            return OpStatus.NotFound;
        }

        await this.NotifyRoomMembersMetadataUpdatedAsync(context.OrganizationId, roomId).ConfigureAwait(false);
        return OpStatus.Ok;
    }

    /// <inheritdoc />
    public async Task<OpStatus> ClearHistoryForEveryoneAsync(
        RequestContext context,
        RoomId roomId,
        long upToRoomSeq,
        CancellationToken ct = default)
    {
        if (roomId.IsEmpty || upToRoomSeq < 0)
        {
            return OpStatus.Invalid;
        }

        RoomAccessCheck access = await this.ResolveActorAsync(context, roomId, ct).ConfigureAwait(false);
        if (!access.IsOk)
        {
            return access.Status;
        }

        OpStatus allowed = RoomAuthorizer.ResolveClearHistoryForEveryone(context.Role, access.Room!, access.Membership, upToRoomSeq);
        if (allowed != OpStatus.Ok)
        {
            return allowed;
        }

        ClearedForEveryone cleared = await _moderationStore
            .ClearHistoryForEveryoneAsync(context.OrganizationId, roomId, context.MemberId, context.Role, upToRoomSeq, _time.GetUtcNow(), ct)
            .ConfigureAwait(false);
        if (cleared.Event is not { } message)
        {
            return cleared.Status;
        }

        // The clear has committed: a cancelled request must not stop before every member's devices have heard.
        await _chatNotifier
            .PublishRoomMessageCreatedAsync(context.OrganizationId, message, excludeConnectionKey: null, CancellationToken.None)
            .ConfigureAwait(false);
        for (int i = 0; i < cleared.Members.Count; i++)
        {
            await _chatNotifier
                .PublishRoomHistoryHiddenAsync(context.OrganizationId, cleared.Members[i], roomId, context.ConnectionKey, CancellationToken.None)
                .ConfigureAwait(false);
        }

        return OpStatus.Ok;
    }

    /// <inheritdoc />
    public async Task<OpStatus> DeleteRoomAsync(
        RequestContext context,
        RoomId roomId,
        CancellationToken ct = default)
    {
        if (roomId.IsEmpty)
        {
            return OpStatus.Invalid;
        }

        RoomAccessCheck access = await this.ResolveActorAsync(context, roomId, ct).ConfigureAwait(false);
        if (!access.IsOk)
        {
            return access.Status;
        }

        RoomRecord room = access.Room!;
        RoomMemberRecord? callerMembership = access.Membership;

        if (!RoomAuthorizer.CanDeleteRoom(context.Role, room, callerMembership))
        {
            return OpStatus.Forbidden;
        }

        IReadOnlyList<MemberId> formerMembers = await _moderationStore
            .DeleteRoomAsync(context.OrganizationId, roomId, context.MemberId, _time.GetUtcNow(), ct)
            .ConfigureAwait(false);

        if (formerMembers.Count == 0)
        {
            return OpStatus.NotFound;
        }

        // The archive has committed: a cancelled request must not stop before every member is out of the group.
        for (int i = 0; i < formerMembers.Count; i++)
        {
            MemberId memberId = formerMembers[i];
            await _realtimeGroups.RemoveMemberFromRoomGroupAsync(context.OrganizationId, memberId, roomId, CancellationToken.None).ConfigureAwait(false);
            await _chatNotifier.PublishRoomListChangedAsync(
                context.OrganizationId,
                memberId,
                roomId,
                RoomListChangeKind.RoomDeleted,
                ct: CancellationToken.None).ConfigureAwait(false);
        }

        return OpStatus.Ok;
    }

    private Task<RoomAccessCheck> ResolveActorAsync(RequestContext context, RoomId roomId, CancellationToken ct)
        => CallerRoomAccessGuard.RequireRoomActorAsync(_roomAccessStore, context, roomId, ct);

    private async Task NotifyRoomMembersMetadataUpdatedAsync(OrganizationId organizationId, RoomId roomId)
    {
        // The change has committed: a cancelled request must not stop before every member has heard.
        IReadOnlyList<RoomMemberRecord> members = await _roomStore
            .ListRoomMembersAsync(organizationId, roomId, CancellationToken.None)
            .ConfigureAwait(false);
        for (int i = 0; i < members.Count; i++)
        {
            await _chatNotifier.PublishRoomListChangedAsync(
                organizationId,
                members[i].MemberId,
                roomId,
                RoomListChangeKind.MetadataUpdated,
                ct: CancellationToken.None).ConfigureAwait(false);
        }
    }
}
