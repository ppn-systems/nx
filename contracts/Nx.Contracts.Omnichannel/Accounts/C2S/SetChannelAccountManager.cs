// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;

namespace Nx.Contracts.Omnichannel.Accounts.C2S;

/// <summary>
/// Appoints, replaces or clears the manager of a channel account. Replies with <c>MutationResult</c>.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class SetChannelAccountManager : PacketBase<SetChannelAccountManager>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => OmnichannelOpCode.SetChannelAccountManager;

    /// <summary>Channel account identifier.</summary>
    [SerializeOrder(0)]
    public Guid ChannelAccountId { get; set; }

    /// <summary>Member to appoint as manager, or <see cref="Guid.Empty"/> to clear the manager.</summary>
    [SerializeOrder(1)]
    public Guid ManagerMemberId { get; set; }
}
