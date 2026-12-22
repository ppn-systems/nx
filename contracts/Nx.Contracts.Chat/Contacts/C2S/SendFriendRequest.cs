// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Diagnostics.CodeAnalysis;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;
using Nx.Contracts.Common.Wire;

namespace Nx.Contracts.Chat.Contacts.C2S;

/// <summary>
/// Sends an intra-organization friend request to a colleague.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class SendFriendRequest : PacketBase<SendFriendRequest>, IPacketStaticOpcode, IPacketValidatable
{
    /// <summary>Wire-level bound for <see cref="Greeting"/>; must equal ContactDomainPolicy.MaxGreetingLength plus <c>WireBounds.TextSlack</c> (the service trims before checking).</summary>
    public const int MaxGreeting = 300 + WireBounds.TextSlack;

    /// <inheritdoc />
    public static ushort StaticOpCode => ChatOpCode.SendFriendRequest;

    /// <summary>Target colleague member identifier.</summary>
    [SerializeOrder(0)]
    public Guid TargetMemberId { get; set; }

    /// <summary>Optional greeting message.</summary>
    [SerializeOrder(1)]
    public string Greeting { get; set; } = string.Empty;

    /// <summary>Where the request was initiated.</summary>
    [SerializeOrder(2)]
    public FriendRequestSource Source { get; set; }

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
