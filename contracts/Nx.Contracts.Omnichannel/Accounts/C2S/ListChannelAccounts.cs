// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;

namespace Nx.Contracts.Omnichannel.Accounts.C2S;

/// <summary>
/// Lists channel accounts and their health.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class ListChannelAccounts : PacketBase<ListChannelAccounts>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => OmnichannelOpCode.ListChannelAccounts;
}
