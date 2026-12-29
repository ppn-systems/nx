// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Diagnostics.CodeAnalysis;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;
using Nx.Contracts.Common.Wire;

namespace Nx.Contracts.Omnichannel.Conversations.C2S;

/// <summary>
/// Reads how many of the conversations the caller may see are not answered, unread and assigned to nobody.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class GetInboxCounts : PacketBase<GetInboxCounts>, IPacketStaticOpcode, IPacketValidatable
{
    /// <summary>Most channel accounts a request may name.</summary>
    public const int MaxChannelAccountIds = 20;

    /// <inheritdoc />
    public static ushort StaticOpCode => OmnichannelOpCode.GetInboxCounts;

    /// <summary>Only conversations of these channel accounts; empty = all.</summary>
    [SerializeOrder(0)]
    public Guid[] ChannelAccountIds { get; set; } = [];

    /// <inheritdoc />
    public bool Validate([NotNullWhen(false)] out string? failureReason)
    {
        if (!WireBounds.Within(this.ChannelAccountIds, MaxChannelAccountIds))
        {
            failureReason = "ChannelAccountIds exceeds the wire bound.";
            return false;
        }

        failureReason = null;
        return true;
    }
}
