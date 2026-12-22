// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nalix.Abstractions.Serialization;

namespace Nx.Contracts.Chat.Contacts;

/// <summary>
/// Packable wire representation of an accepted intra-organization friend contact.
/// </summary>
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class FriendContactWire
{
    /// <summary>Factory method required by Nalix <c>LiteSerializer.Fill</c>.</summary>
    public static FriendContactWire Create() => new();

    /// <summary>Friend's member identifier.</summary>
    [SerializeOrder(0)]
    public Guid MemberId { get; set; }

    /// <summary>Friend's display name.</summary>
    [SerializeOrder(1)]
    public string DisplayName { get; set; } = string.Empty;

    /// <summary>Friend's organization email.</summary>
    [SerializeOrder(2)]
    public string Email { get; set; } = string.Empty;

    /// <summary>Friend's S3 avatar object identifier, or <see cref="Guid.Empty"/>.</summary>
    [SerializeOrder(3)]
    public Guid AvatarObjectId { get; set; }

    /// <summary>UTC Unix milliseconds when the friendship was established.</summary>
    [SerializeOrder(4)]
    public long FriendedAtUnixMs { get; set; }
}
