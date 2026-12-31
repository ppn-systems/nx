// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Collections.Generic;
using Nx.Contracts.Chat.Rooms;
using Nx.Domain.Identifiers;

namespace Nx.Abstractions.Chat.Rooms;

/// <summary>
/// Command to create a public or private channel inside the caller's organization.
/// </summary>
public sealed record CreateChannelCommand
{
    /// <summary>Channel kind (<see cref="RoomKind.PublicChannel"/> or <see cref="RoomKind.PrivateChannel"/>).</summary>
    public required RoomKind Kind { get; init; }

    /// <summary>Channel display name.</summary>
    public required string Name { get; init; }

    /// <summary>Optional channel topic.</summary>
    public string Topic { get; init; } = string.Empty;

    /// <summary>Initial posting policy.</summary>
    public RoomPostPolicy PostPolicy { get; init; }

    /// <summary>Optional initial member identifiers to add alongside the creator.</summary>
    public IReadOnlyList<MemberId> InitialMemberIds { get; init; } = [];
}
