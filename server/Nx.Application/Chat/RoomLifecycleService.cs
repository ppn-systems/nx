// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Nx.Abstractions.Chat;
using Nx.Abstractions.Context;
using Nx.Abstractions.Persistence;
using Nx.Abstractions.Persistence.Chat;
using Nx.Abstractions.Realtime;
using Nx.Application.Internal;
using Nx.Contracts.Chat;
using Nx.Contracts.Common;
using Nx.Contracts.Identity;
using Nx.Domain.Chat;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity;

namespace Nx.Application.Chat;

/// <summary>
/// Manages connection room-group binding, 1-1 direct room opening, channel creation, and room memberships.
/// </summary>
public sealed class RoomLifecycleService : IConnectionRoomBinder, IRoomLifecycleService
{
    private readonly IRoomStore _roomStore;
    private readonly IRoomPreferenceStore? _roomPreferenceStore;
    private readonly IMemberDirectoryReader _memberDirectory;
    private readonly IRealtimeGroupManager _realtimeGroups;
    private readonly IChatRealtimeNotifier _chatNotifier;
    private readonly TimeProvider _time;
    private readonly ILogger _logger;

    /// <summary>Initializes a new <see cref="RoomLifecycleService"/>.</summary>
    public RoomLifecycleService(
        IRoomStore roomStore,
        IMemberDirectoryReader memberDirectory,
        IRealtimeGroupManager realtimeGroups,
        IChatRealtimeNotifier chatNotifier,
        TimeProvider time,
        ILogger logger,
        IRoomPreferenceStore? roomPreferenceStore = null)
    {
        ArgumentNullException.ThrowIfNull(roomStore);
        ArgumentNullException.ThrowIfNull(memberDirectory);
        ArgumentNullException.ThrowIfNull(realtimeGroups);
        ArgumentNullException.ThrowIfNull(chatNotifier);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(logger);

        _roomStore = roomStore;
        _roomPreferenceStore = roomPreferenceStore;
        _memberDirectory = memberDirectory;
        _realtimeGroups = realtimeGroups;
        _chatNotifier = chatNotifier;
        _time = time;
        _logger = logger;
    }

    /// <inheritdoc />
    public async Task BindConnectionRoomsAsync(RequestContext context, CancellationToken ct = default)
    {
        if (context.OrganizationId.IsEmpty || context.MemberId.IsEmpty || context.ConnectionKey == 0)
        {
            return;
        }

        MemberRecord? caller = await _memberDirectory
            .GetMemberAsync(context.OrganizationId, context.MemberId, ct)
            .ConfigureAwait(false);
        if (caller is null || caller.Status != MemberStatus.Active)
        {
            return;
        }

        IReadOnlyList<RoomId> roomIds = await _roomStore
            .ListMemberRoomIdsAsync(context.OrganizationId, context.MemberId, ct)
            .ConfigureAwait(false);

        await _realtimeGroups
            .JoinRoomGroupsAsync(context.ConnectionKey, context.OrganizationId, roomIds, ct)
            .ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<OpenRoomResult> OpenDirectRoomAsync(
        RequestContext context,
        MemberId peerMemberId,
        CancellationToken ct = default)
    {
        if (!context.Permissions.HasPermission(Permissions.ChatDirectOpen))
        {
            return new OpenRoomResult { Status = OpStatus.Forbidden };
        }

        if (peerMemberId.IsEmpty || peerMemberId == context.MemberId)
        {
            return new OpenRoomResult { Status = OpStatus.Invalid };
        }

        MemberRecord? caller = await OrganizationMemberValidator
            .GetActiveCallerAsync(_memberDirectory, context, ct)
            .ConfigureAwait(false);
        if (caller is null)
        {
            return new OpenRoomResult { Status = OpStatus.Forbidden };
        }

        MemberRecord? peer = await _memberDirectory
            .GetMemberAsync(context.OrganizationId, peerMemberId, ct)
            .ConfigureAwait(false);
        if (peer is null)
        {
            return new OpenRoomResult { Status = OpStatus.NotFound };
        }

        if (peer.Status != MemberStatus.Active)
        {
            return new OpenRoomResult { Status = OpStatus.Forbidden };
        }

        (MemberId directLow, MemberId directHigh) = ChatDomainPolicy.OrderDirectPairCanonical(context.MemberId, peerMemberId);
        RoomId candidateRoomId = RoomId.NewVersion7();
        DateTimeOffset nowUtc = _time.GetUtcNow();

        (RoomRecord room, bool created) = await _roomStore
            .OpenOrCreateDirectRoomAsync(
                context.OrganizationId,
                candidateRoomId,
                context.MemberId,
                directLow,
                directHigh,
                nowUtc,
                ct)
            .ConfigureAwait(false);

        await _realtimeGroups.AddMemberToRoomGroupAsync(context.OrganizationId, context.MemberId, room.Id, ct).ConfigureAwait(false);
        await _realtimeGroups.AddMemberToRoomGroupAsync(context.OrganizationId, peerMemberId, room.Id, ct).ConfigureAwait(false);

        if (created)
        {
            await _chatNotifier.PublishRoomListChangedAsync(
                context.OrganizationId,
                context.MemberId,
                room.Id,
                RoomListChangeKind.Joined,
                metadataVersion: room.MetadataVersion,
                ct: ct).ConfigureAwait(false);

            await _chatNotifier.PublishRoomListChangedAsync(
                context.OrganizationId,
                peerMemberId,
                room.Id,
                RoomListChangeKind.Joined,
                metadataVersion: room.MetadataVersion,
                ct: ct).ConfigureAwait(false);

            _logger.RoomCreated(context.OrganizationId.Value, room.Id.Value, (short)room.Kind);
        }

        return new OpenRoomResult
        {
            Status = OpStatus.Ok,
            RoomId = room.Id,
            Kind = room.Kind,
            Created = created,
            LastSeq = room.LastSeq,
            MetadataVersion = room.MetadataVersion,
        };
    }

    /// <inheritdoc />
    public async Task<OpenRoomResult> CreateChannelAsync(
        RequestContext context,
        CreateChannelCommand command,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(command);

        if (command.Kind is not (RoomKind.PublicChannel or RoomKind.PrivateChannel)
            || !Enum.IsDefined(command.PostPolicy))
        {
            return new OpenRoomResult { Status = OpStatus.Invalid };
        }

        string requiredPermission = command.Kind == RoomKind.PublicChannel
            ? Permissions.ChatChannelCreatePublic
            : Permissions.ChatChannelCreatePrivate;

        if (!context.Permissions.HasPermission(requiredPermission))
        {
            return new OpenRoomResult { Status = OpStatus.Forbidden };
        }

        if (!ChatDomainPolicy.TryNormalizeChannelMetadata(command.Name, command.Topic, out string trimmedName, out string? normalizedTopic))
        {
            return new OpenRoomResult { Status = OpStatus.Invalid };
        }

        MemberRecord? caller = await OrganizationMemberValidator
            .GetActiveCallerAsync(_memberDirectory, context, ct)
            .ConfigureAwait(false);
        if (caller is null)
        {
            return new OpenRoomResult { Status = OpStatus.Forbidden };
        }

        (OpStatus targetStatus, List<MemberId> validatedExtras) = await OrganizationMemberValidator
            .ValidateTargetMembersAsync(
                _memberDirectory,
                context.OrganizationId,
                command.InitialMemberIds,
                rejectInactiveTargets: true,
                ct)
            .ConfigureAwait(false);
        if (targetStatus != OpStatus.Ok)
        {
            return new OpenRoomResult { Status = targetStatus };
        }

        DateTimeOffset nowUtc = _time.GetUtcNow();
        RoomId roomId = RoomId.NewVersion7();
        List<MemberId> distinctMembers = [context.MemberId];
        for (int i = 0; i < validatedExtras.Count; i++)
        {
            if (validatedExtras[i] != context.MemberId)
            {
                distinctMembers.Add(validatedExtras[i]);
            }
        }

        RoomRecord room = new()
        {
            OrganizationId = context.OrganizationId,
            Id = roomId,
            Kind = command.Kind,
            Name = trimmedName,
            Topic = normalizedTopic,
            LastSeq = 0,
            MetadataVersion = 1,
            MemberCount = distinctMembers.Count,
            PostPolicy = command.PostPolicy,
            CreatedBy = context.MemberId,
            CreatedAt = nowUtc,
        };

        List<RoomMemberRecord> initialMembers = new(distinctMembers.Count);
        for (int i = 0; i < distinctMembers.Count; i++)
        {
            MemberId memberId = distinctMembers[i];
            initialMembers.Add(new RoomMemberRecord
            {
                OrganizationId = context.OrganizationId,
                RoomId = roomId,
                MemberId = memberId,
                Role = memberId == context.MemberId ? RoomMemberRole.Owner : RoomMemberRole.Member,
                JoinedAt = nowUtc,
                JoinedSeq = 0,
                LastReadSeq = 0,
                MentionCount = 0,
                NotifyLevel = NotifyLevel.Default,
            });
        }

        RoomRecord created = await _roomStore
            .CreateChannelAsync(context.OrganizationId, room, initialMembers, ct)
            .ConfigureAwait(false);

        for (int i = 0; i < distinctMembers.Count; i++)
        {
            MemberId memberId = distinctMembers[i];
            await _realtimeGroups.AddMemberToRoomGroupAsync(context.OrganizationId, memberId, created.Id, ct).ConfigureAwait(false);
            await _chatNotifier.PublishRoomListChangedAsync(
                context.OrganizationId,
                memberId,
                created.Id,
                RoomListChangeKind.Joined,
                metadataVersion: created.MetadataVersion,
                ct: ct).ConfigureAwait(false);
        }

        _logger.RoomCreated(context.OrganizationId.Value, created.Id.Value, (short)created.Kind);

        return new OpenRoomResult
        {
            Status = OpStatus.Ok,
            RoomId = created.Id,
            Kind = created.Kind,
            Created = true,
            LastSeq = created.LastSeq,
            MetadataVersion = created.MetadataVersion,
        };
    }

    /// <inheritdoc />
    public async Task<OpStatus> JoinPublicChannelAsync(
        RequestContext context,
        RoomId roomId,
        CancellationToken ct = default)
    {
        if (roomId.IsEmpty)
        {
            return OpStatus.Invalid;
        }

        if (!context.Permissions.HasPermission(Permissions.ChatChannelJoinPublic))
        {
            return OpStatus.Forbidden;
        }

        MemberRecord? caller = await OrganizationMemberValidator
            .GetActiveCallerAsync(_memberDirectory, context, ct)
            .ConfigureAwait(false);
        if (caller is null)
        {
            return OpStatus.Forbidden;
        }

        RoomRecord? room = await _roomStore.GetRoomAsync(context.OrganizationId, roomId, ct).ConfigureAwait(false);
        if (room is null || room.Kind == RoomKind.PrivateChannel)
        {
            return OpStatus.NotFound;
        }

        if (room.Kind == RoomKind.Direct)
        {
            return OpStatus.Invalid;
        }

        if (room.ArchivedAt is not null)
        {
            return OpStatus.Forbidden;
        }

        DateTimeOffset nowUtc = _time.GetUtcNow();
        (bool joined, int metadataVersion) = await _roomStore
            .JoinPublicChannelAsync(context.OrganizationId, roomId, context.MemberId, nowUtc, ct)
            .ConfigureAwait(false);

        await _realtimeGroups.AddMemberToRoomGroupAsync(context.OrganizationId, context.MemberId, roomId, ct).ConfigureAwait(false);

        if (joined)
        {
            await _chatNotifier.PublishRoomListChangedAsync(
                context.OrganizationId,
                context.MemberId,
                roomId,
                RoomListChangeKind.Joined,
                metadataVersion: metadataVersion,
                ct: ct).ConfigureAwait(false);
        }

        return OpStatus.Ok;
    }

    /// <inheritdoc />
    public async Task<OpStatus> AddRoomMembersAsync(
        RequestContext context,
        RoomId roomId,
        IReadOnlyList<MemberId> memberIds,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(memberIds);

        if (roomId.IsEmpty || memberIds.Count == 0)
        {
            return OpStatus.Invalid;
        }

        MemberRecord? caller = await OrganizationMemberValidator
            .GetActiveCallerAsync(_memberDirectory, context, ct)
            .ConfigureAwait(false);
        if (caller is null)
        {
            return OpStatus.Forbidden;
        }

        RoomRecord? room = await _roomStore.GetRoomAsync(context.OrganizationId, roomId, ct).ConfigureAwait(false);
        if (room is null)
        {
            return OpStatus.NotFound;
        }

        RoomMemberRecord? callerMembership = await _roomStore
            .GetRoomMemberAsync(context.OrganizationId, roomId, context.MemberId, ct)
            .ConfigureAwait(false);

        if (room.Kind == RoomKind.PrivateChannel && callerMembership is null)
        {
            return OpStatus.NotFound;
        }

        if (room.Kind == RoomKind.Direct)
        {
            return OpStatus.Invalid;
        }

        if (room.ArchivedAt is not null)
        {
            return OpStatus.Forbidden;
        }

        if (!RoomAuthorizer.CanAddMembers(context.Permissions, context.Role, room, callerMembership))
        {
            return OpStatus.Forbidden;
        }

        (OpStatus targetStatus, List<MemberId> validatedIds) = await OrganizationMemberValidator
            .ValidateTargetMembersAsync(
                _memberDirectory,
                context.OrganizationId,
                memberIds,
                rejectInactiveTargets: true,
                ct)
            .ConfigureAwait(false);
        if (targetStatus != OpStatus.Ok)
        {
            return targetStatus;
        }

        DateTimeOffset nowUtc = _time.GetUtcNow();
        IReadOnlyList<MemberId> added = await _roomStore
            .AddRoomMembersAsync(context.OrganizationId, roomId, validatedIds, nowUtc, ct)
            .ConfigureAwait(false);

        for (int i = 0; i < added.Count; i++)
        {
            MemberId addedId = added[i];
            if (!room.AllowNewMemberHistory && _roomPreferenceStore is not null && room.LastSeq > 0)
            {
                _ = await _roomPreferenceStore
                    .ClearRoomHistoryAsync(context.OrganizationId, roomId, addedId, room.LastSeq, ct)
                    .ConfigureAwait(false);
            }

            await _realtimeGroups.AddMemberToRoomGroupAsync(context.OrganizationId, addedId, roomId, ct).ConfigureAwait(false);
            await _chatNotifier.PublishRoomListChangedAsync(
                context.OrganizationId,
                addedId,
                roomId,
                RoomListChangeKind.Joined,
                metadataVersion: room.MetadataVersion,
                ct: ct).ConfigureAwait(false);
        }

        return OpStatus.Ok;
    }

    /// <inheritdoc />
    public async Task<OpStatus> LeaveRoomAsync(
        RequestContext context,
        RoomId roomId,
        CancellationToken ct = default)
    {
        if (roomId.IsEmpty)
        {
            return OpStatus.Invalid;
        }

        MemberRecord? caller = await OrganizationMemberValidator
            .GetActiveCallerAsync(_memberDirectory, context, ct)
            .ConfigureAwait(false);
        if (caller is null)
        {
            return OpStatus.Forbidden;
        }

        RoomRecord? room = await _roomStore.GetRoomAsync(context.OrganizationId, roomId, ct).ConfigureAwait(false);
        if (room is null)
        {
            return OpStatus.NotFound;
        }

        RoomMemberRecord? membership = await _roomStore
            .GetRoomMemberAsync(context.OrganizationId, roomId, context.MemberId, ct)
            .ConfigureAwait(false);

        if (membership is null)
        {
            return ChatDomainPolicy.ResolveNonMemberStatus(room.Kind);
        }

        if (room.Kind == RoomKind.Direct)
        {
            return OpStatus.Invalid;
        }

        if (!string.IsNullOrWhiteSpace(room.ManagedSource))
        {
            return OpStatus.Forbidden;
        }

        bool removed = await _roomStore
            .LeaveRoomAsync(context.OrganizationId, roomId, context.MemberId, ct)
            .ConfigureAwait(false);

        if (removed)
        {
            await _realtimeGroups.RemoveMemberFromRoomGroupAsync(context.OrganizationId, context.MemberId, roomId, ct).ConfigureAwait(false);
            await _chatNotifier.PublishRoomListChangedAsync(
                context.OrganizationId,
                context.MemberId,
                roomId,
                RoomListChangeKind.Left,
                metadataVersion: room.MetadataVersion,
                ct: ct).ConfigureAwait(false);
        }

        return OpStatus.Ok;
    }
}
