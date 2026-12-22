// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;

namespace Nx.Domain.Identifiers;

/// <summary>
/// Strongly-typed identifier for a group or channel invitation.
/// </summary>
public readonly record struct RoomInvitationId(Guid Value)
{
    /// <summary>Empty <see cref="RoomInvitationId"/> sentinel.</summary>
    public static RoomInvitationId Empty => new(Guid.Empty);

    /// <summary>True when the underlying GUID is <see cref="Guid.Empty"/>.</summary>
    public bool IsEmpty => this.Value == Guid.Empty;

    /// <summary>Creates a new RFC 9562 UUIDv7 <see cref="RoomInvitationId"/>.</summary>
    public static RoomInvitationId NewVersion7() => new(Guid.CreateVersion7());

    /// <summary>Returns the canonical hyphenated GUID representation.</summary>
    public override string ToString() => this.Value.ToString("D");
}
