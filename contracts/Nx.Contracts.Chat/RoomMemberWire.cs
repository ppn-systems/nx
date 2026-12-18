// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using Nalix.Abstractions.Serialization;

namespace Nx.Contracts.Chat;

/// <summary>
/// Packable wire representation of a member participating in a chat room.
/// </summary>
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class RoomMemberWire
{
    /// <summary>Factory method required by Nalix <c>LiteSerializer.Fill</c>.</summary>
    public static RoomMemberWire Create() => new();

    /// <summary>Member identifier.</summary>
    [SerializeOrder(0)]
    public Guid MemberId { get; set; }

    /// <summary>Member display name.</summary>
    [SerializeOrder(1)]
    public string DisplayName { get; set; } = string.Empty;

    /// <summary>Member role inside the room.</summary>
    [SerializeOrder(2)]
    public RoomMemberRole Role { get; set; } = RoomMemberRole.Member;

    /// <summary>S3-backed avatar object identifier, or <see cref="Guid.Empty"/>.</summary>
    [SerializeOrder(3)]
    public Guid AvatarObjectId { get; set; }

    /// <summary>UTC Unix milliseconds when the member joined the room.</summary>
    [SerializeOrder(4)]
    public long JoinedAtUnixMs { get; set; }
}
