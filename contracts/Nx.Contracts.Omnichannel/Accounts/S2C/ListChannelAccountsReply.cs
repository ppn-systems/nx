// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;
using Nx.Contracts.Common;

namespace Nx.Contracts.Omnichannel.Accounts.S2C;

/// <summary>
/// Reply to <see cref="C2S.ListChannelAccounts"/>.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class ListChannelAccountsReply : PacketBase<ListChannelAccountsReply>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => OmnichannelOpCode.ListChannelAccountsReply;

    /// <summary>Operation outcome status.</summary>
    [SerializeOrder(0)]
    public OpStatus Status { get; set; }

    /// <summary>Channel accounts.</summary>
    [SerializeOrder(1)]
    public ChannelAccountWire[] Accounts { get; set; } = [];

    /// <summary>Whether the caller holds channel account management.</summary>
    [SerializeOrder(2)]
    public bool CallerCanManage { get; set; }

    /// <summary>What this server lets agents do with polls.</summary>
    [SerializeOrder(3)]
    public ChannelPollFeatures PollFeatures { get; set; }

    /// <summary>Whether this server lets agents answer received friend requests.</summary>
    [SerializeOrder(4)]
    public bool FriendAnswersEnabled { get; set; }
}
