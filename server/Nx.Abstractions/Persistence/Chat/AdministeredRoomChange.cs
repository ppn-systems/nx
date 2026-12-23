// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Collections.Generic;
using Nx.Contracts.Common;
using Nx.Domain.Chat;
using Nx.Domain.Identifiers;

namespace Nx.Abstractions.Persistence.Chat;

/// <summary>What one administration write did, for the caller to publish after the commit.</summary>
public sealed record AdministeredRoomChange
{
    /// <summary>The decision; anything but <see cref="OpStatus.Ok"/> means nothing was written.</summary>
    public required OpStatus Status { get; init; }

    /// <summary>The room's metadata version after the write.</summary>
    public int MetadataVersion { get; init; }

    /// <summary>Members the write added, removed or re-ranked; empty when it changed nothing.</summary>
    public IReadOnlyList<MemberId> Affected { get; init; } = [];

    /// <summary>The system message written for the room, or <see langword="null"/> when nothing changed.</summary>
    public MessageRecord? Event { get; init; }

    /// <summary>Pending invitations that adding settled.</summary>
    public IReadOnlyList<ClosedRoomInvitation> SettledInvitations { get; init; } = [];

    /// <summary>The pending invitation that removing cancelled, or empty.</summary>
    public RoomInvitationId CancelledInvitationId { get; init; }

    /// <summary>A refusal.</summary>
    public static AdministeredRoomChange Refused(OpStatus status) => new() { Status = status };
}
