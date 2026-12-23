// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using Nx.Contracts.Chat.Rooms;
using Nx.Domain.Identifiers;

namespace Nx.Domain.Chat;

/// <summary>One channel as an administrator sees it: facts about the room, nothing that was said in it.</summary>
public sealed record AdministeredRoomRecord
{
    /// <summary>Channel identifier.</summary>
    public required RoomId RoomId { get; init; }

    /// <summary>Public or private channel.</summary>
    public required RoomKind Kind { get; init; }

    /// <summary>Channel name.</summary>
    public required string Name { get; init; }

    /// <summary>Number of members.</summary>
    public int MemberCount { get; init; }

    /// <summary>Number of owners whose account is active.</summary>
    public int OwnerCount { get; init; }

    /// <summary>Names of the first active owners.</summary>
    public IReadOnlyList<string> OwnerNames { get; init; } = [];

    /// <summary>Time of the last member message, or of creation when there is none.</summary>
    public DateTimeOffset LastActivityAt { get; init; }

    /// <summary>Creation time.</summary>
    public DateTimeOffset CreatedAt { get; init; }

    /// <summary>Whether the channel is closed.</summary>
    public bool IsClosed { get; init; }

    /// <summary>Whether an organization unit manages the members.</summary>
    public bool IsManaged { get; init; }

    /// <summary>Whether the channel is under legal hold.</summary>
    public bool HasLegalHold { get; init; }

    /// <summary>Whether the caller is a member of the channel.</summary>
    public bool IsCallerMember { get; init; }
}
