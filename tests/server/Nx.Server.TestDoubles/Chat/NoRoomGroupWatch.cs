// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Realtime;
using Nx.Domain.Identifiers;

namespace Nx.Server.TestDoubles.Chat;

/// <summary>The watch of a realtime double that keeps no groups: there is never a removal to settle.</summary>
public sealed class NoRoomGroupWatch : IRoomGroupWatch
{
    /// <summary>The shared instance.</summary>
    public static NoRoomGroupWatch Instance { get; } = new();

    /// <inheritdoc />
    public Task SettleAsync(Func<CancellationToken, Task<IReadOnlyList<RoomId>>> readMemberRoomIds, CancellationToken ct = default)
        => Task.CompletedTask;

    /// <inheritdoc />
    public void Dispose()
    {
    }
}
