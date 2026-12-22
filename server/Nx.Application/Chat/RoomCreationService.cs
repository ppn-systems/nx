// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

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
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Members;
using Nx.Domain.Chat;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity;

namespace Nx.Application.Chat;

/// <summary>Opens 1-1 direct rooms and creates channels.</summary>
public sealed class RoomCreationService : IRoomCreationService
{
    private readonly IRoomStore _roomStore;
    private readonly IMemberDirectoryReader _memberDirectory;
    private readonly IRealtimeGroupManager _realtimeGroups;
    private readonly IChatRealtimeNotifier _chatNotifier;
    private readonly TimeProvider _time;
    private readonly ILogger _logger;

    /// <summary>Initializes a new <see cref="RoomCreationService"/>.</summary>
    public RoomCreationService(
        IRoomStore roomStore,
        IMemberDirectoryReader memberDirectory,
        IRealtimeGroupManager realtimeGroups,
        IChatRealtimeNotifier chatNotifier,
        TimeProvider time,
        ILogger logger)
    {
        ArgumentNullException.ThrowIfNull(roomStore);
        ArgumentNullException.ThrowIfNull(memberDirectory);
        ArgumentNullException.ThrowIfNull(realtimeGroups);
        ArgumentNullException.ThrowIfNull(chatNotifier);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(logger);

        _roomStore = roomStore;
        _memberDirectory = memberDirectory;
        _realtimeGroups = realtimeGroups;
        _chatNotifier = chatNotifier;
        _time = time;
        _logger = logger;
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
}
