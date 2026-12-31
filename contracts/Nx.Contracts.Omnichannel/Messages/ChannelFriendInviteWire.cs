// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nalix.Abstractions.Serialization;
using Nx.Contracts.Omnichannel.FriendRequests;

namespace Nx.Contracts.Omnichannel.Messages;

/// <summary>The received friend request of a channel message. It carries no name, greeting or provider id.</summary>
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class ChannelFriendInviteWire
{
    /// <summary>Factory method required by Nalix <c>LiteSerializer.Fill</c>.</summary>
    public static ChannelFriendInviteWire Create() => new();

    /// <summary>Whether the message is a friend request; every other member is at its default when it is not.</summary>
    [SerializeOrder(0)]
    public bool HasInvite { get; set; }

    /// <summary>Where the request stands.</summary>
    [SerializeOrder(1)]
    public ChannelFriendInviteState State { get; set; }

    /// <summary>What happened to the last answer.</summary>
    [SerializeOrder(2)]
    public ChannelFriendInviteNote Note { get; set; }

    /// <summary>When the request arrived.</summary>
    [SerializeOrder(3)]
    public long RequestedAtUnixMs { get; set; }

    /// <summary>When the card was closed, or 0 while it is open.</summary>
    [SerializeOrder(4)]
    public long ClosedAtUnixMs { get; set; }
}
