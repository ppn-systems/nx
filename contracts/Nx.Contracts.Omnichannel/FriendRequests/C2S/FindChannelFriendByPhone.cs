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
/// Looks up exactly one user of a channel account by phone number. Replies with <c>ChannelFriendRequestStartedReply</c>;
/// the result is read with <see cref="GetChannelFriendRequest"/>. The phone is never echoed in any reply, event, log or audit entry.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class FindChannelFriendByPhone : PacketBase<FindChannelFriendByPhone>, IPacketStaticOpcode, IPacketValidatable
{
    /// <summary>Wire-level bound for <see cref="Phone"/> (raw input, untrimmed); must equal <c>ChannelFriendRequestPolicy.MaxPhoneInputChars</c>.</summary>
    public const int MaxPhone = 24;

    /// <inheritdoc />
    public static ushort StaticOpCode => OmnichannelOpCode.FindChannelFriendByPhone;

    /// <summary>Channel account that performs the lookup.</summary>
    [SerializeOrder(0)]
    public Guid ChannelAccountId { get; set; }

    /// <summary>Phone number typed by the agent; digits, spaces and a leading plus are accepted.</summary>
    [SerializeOrder(1)]
    public string Phone { get; set; } = string.Empty;

    /// <inheritdoc />
    public bool Validate([NotNullWhen(false)] out string? failureReason)
    {
        if (!WireBounds.Within(this.Phone, MaxPhone))
        {
            failureReason = "Phone exceeds the wire bound.";
            return false;
        }

        failureReason = null;
        return true;
    }
}
