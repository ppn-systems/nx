// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Diagnostics.CodeAnalysis;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;
using Nx.Contracts.Common.Wire;

namespace Nx.Contracts.Omnichannel.FriendRequests.C2S;

/// <summary>
/// Sends one friend request to the user found by an earlier lookup of the same member on the same channel account.
/// Replies with <c>ChannelFriendRequestStartedReply</c>; the result is read with <see cref="GetChannelFriendRequest"/>.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class SendChannelFriendRequest : PacketBase<SendChannelFriendRequest>, IPacketStaticOpcode, IPacketValidatable
{
    /// <summary>Wire-level bound for <see cref="Greeting"/>; must equal <c>ChannelFriendRequestPolicy.MaxGreetingChars</c> plus <c>WireBounds.TextSlack</c> (the service trims before checking).</summary>
    public const int MaxGreeting = 120 + WireBounds.TextSlack;

    /// <inheritdoc />
    public static ushort StaticOpCode => OmnichannelOpCode.SendChannelFriendRequest;

    /// <summary>Channel account that sends the request.</summary>
    [SerializeOrder(0)]
    public Guid ChannelAccountId { get; set; }

    /// <summary>Request id returned by the lookup that found the user.</summary>
    [SerializeOrder(1)]
    public Guid LookupRequestId { get; set; }

    /// <summary>Optional greeting; empty means the provider default.</summary>
    [SerializeOrder(2)]
    public string Greeting { get; set; } = string.Empty;

    /// <inheritdoc />
    public bool Validate([NotNullWhen(false)] out string? failureReason)
    {
        if (!WireBounds.Within(this.Greeting, MaxGreeting))
        {
            failureReason = "Greeting exceeds the wire bound.";
            return false;
        }

        failureReason = null;
        return true;
    }
}
