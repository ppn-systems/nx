// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Common;
using Nx.UI.Core.Messages;

namespace Nx.UI.Core.Rooms.Abstractions;

/// <summary>
/// Segregated workspace session port for group/DM management and mutual groups.
/// </summary>
public interface IRoomManagementWorkspaceSession
{
    /// <summary>Adds organization members to a channel or group.</summary>
    Task<OpStatus> AddRoomMembersAsync(Guid roomId, IReadOnlyList<Guid> memberIds, CancellationToken ct = default);

    /// <summary>Removes a member from a channel or group.</summary>
    Task<OpStatus> RemoveRoomMemberAsync(Guid roomId, Guid targetMemberId, CancellationToken ct = default);

    /// <summary>Promotes or demotes a room member's role.</summary>
    Task<OpStatus> SetRoomMemberRoleAsync(Guid roomId, Guid targetMemberId, RoomMemberRole role, CancellationToken ct = default);

    /// <summary>Updates a group or channel's name, topic, and S3 avatar object identifier.</summary>
    Task<OpStatus> UpdateRoomProfileAsync(
        Guid roomId,
        string name,
        string topic,
        Guid avatarObjectId,
        CancellationToken ct = default);

    /// <summary>Uploads a group/channel avatar image to S3-compatible storage and returns its committed object ID.</summary>
    Task<(OpStatus Status, Guid ObjectId)> UploadRoomAvatarAsync(
        Guid roomId,
        PickedMediaFile file,
        CancellationToken ct = default);

    /// <summary>Updates group member permissions, admin highlight, history visibility, and disappearing interval.</summary>
    Task<OpStatus> UpdateRoomManagementAsync(
        Guid roomId,
        RoomMemberPermissions memberPermissions,
        bool highlightAdminMessages,
        bool allowNewMemberHistory,
        int disappearingSeconds,
        CancellationToken ct = default);

    /// <summary>Turns the room's "block sharing" deterrence flag on or off.</summary>
    Task<OpStatus> SetRoomSharingBlockedAsync(Guid roomId, bool isBlocked, CancellationToken ct = default);

    /// <summary>Deletes/archives a group or channel.</summary>
    Task<OpStatus> DeleteRoomAsync(Guid roomId, CancellationToken ct = default);

    /// <summary>
    /// Hides one message for the caller only (server-side), then drops it from the local store; omnichannel rooms stay local-only.
    /// </summary>
    Task<OpStatus> HideMessageForMeAsync(Guid roomId, Guid messageId, CancellationToken ct = default);

    /// <summary>Pins or unpins a message in a room.</summary>
    Task<OpStatus> SetMessagePinnedAsync(Guid roomId, Guid messageId, bool isPinned, CancellationToken ct = default);

    /// <summary>Lists mutual groups shared with <paramref name="peerMemberId"/>.</summary>
    Task<IReadOnlyList<ConversationRoomItem>> LoadMutualGroupsAsync(Guid peerMemberId, CancellationToken ct = default);
}
