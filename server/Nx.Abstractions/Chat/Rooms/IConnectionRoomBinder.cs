// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Context;

namespace Nx.Abstractions.Chat.Rooms;

/// <summary>
/// Segregated application service port binding an authenticated connection to its room timeline groups.
/// </summary>
public interface IConnectionRoomBinder
{
    /// <summary>Binds an authenticated connection to all room timeline groups (<c>r:</c>) it belongs to.</summary>
    Task BindConnectionRoomsAsync(RequestContext context, CancellationToken ct = default);
}
