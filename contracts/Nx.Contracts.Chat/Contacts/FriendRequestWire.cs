// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nalix.Abstractions.Serialization;

namespace Nx.Contracts.Chat.Contacts;

/// <summary>
/// Packable wire representation of a pending intra-organization friend request.
/// </summary>
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class FriendRequestWire
{
    /// <summary>Factory method required by Nalix <c>LiteSerializer.Fill</c>.</summary>
    public static FriendRequestWire Create() => new();

    /// <summary>Unique friend request identifier.</summary>
    [SerializeOrder(0)]
    public Guid RequestId { get; set; }

    /// <summary>Counterpart member identifier.</summary>
    [SerializeOrder(1)]
    public Guid PeerMemberId { get; set; }

    /// <summary>Counterpart display name.</summary>
    [SerializeOrder(2)]
    public string PeerDisplayName { get; set; } = string.Empty;

    /// <summary>Counterpart organization email.</summary>
    [SerializeOrder(3)]
    public string PeerEmail { get; set; } = string.Empty;

    /// <summary>Counterpart S3 avatar object identifier, or <see cref="Guid.Empty"/>.</summary>
    [SerializeOrder(4)]
    public Guid PeerAvatarObjectId { get; set; }

    /// <summary>Optional greeting message attached to the request.</summary>
    [SerializeOrder(5)]
    public string Greeting { get; set; } = string.Empty;

    /// <summary>Where the request was initiated.</summary>
    [SerializeOrder(6)]
    public FriendRequestSource Source { get; set; }

    /// <summary>UTC Unix milliseconds when the request was created.</summary>
    [SerializeOrder(7)]
    public long CreatedAtUnixMs { get; set; }
}
