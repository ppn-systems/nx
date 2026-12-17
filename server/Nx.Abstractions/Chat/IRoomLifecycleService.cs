// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Context;
using Nx.Contracts.Common;
using Nx.Domain.Identifiers;

namespace Nx.Abstractions.Chat;

/// <summary>
/// Segregated application service managing 1-1 DM opening, channel creation, and room membership lifecycle.
/// </summary>
public interface IRoomLifecycleService
{
    /// <summary>Opens or lazily creates a 1-1 direct message room with <paramref name="peerMemberId"/>.</summary>
    Task<OpenRoomResult> OpenDirectRoomAsync(
        RequestContext context,
        MemberId peerMemberId,
        CancellationToken ct = default);

    /// <summary>Creates a public or private channel inside the caller's organization.</summary>
    Task<OpenRoomResult> CreateChannelAsync(
        RequestContext context,
        CreateChannelCommand command,
        CancellationToken ct = default);

    /// <summary>Joins a public channel in the caller's organization.</summary>
    Task<OpStatus> JoinPublicChannelAsync(
        RequestContext context,
        RoomId roomId,
        CancellationToken ct = default);

    /// <summary>Adds one or more active organization members to a channel.</summary>
    Task<OpStatus> AddRoomMembersAsync(
        RequestContext context,
        RoomId roomId,
        IReadOnlyList<MemberId> memberIds,
        CancellationToken ct = default);

    /// <summary>Removes the caller from a non-managed channel.</summary>
    Task<OpStatus> LeaveRoomAsync(
        RequestContext context,
        RoomId roomId,
        CancellationToken ct = default);
}
