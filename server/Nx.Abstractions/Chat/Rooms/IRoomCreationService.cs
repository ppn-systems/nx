// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Context;
using Nx.Domain.Identifiers;

namespace Nx.Abstractions.Chat.Rooms;

/// <summary>Segregated application service that opens or creates rooms.</summary>
public interface IRoomCreationService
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
}
