// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;

namespace Nx.Contracts.Identity.Settings.C2S;

/// <summary>Organization-admin request switching typing indicators and read receipts on or off. Replies with <c>MutationResult</c>.</summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class SetChatReceiptsEnabled : PacketBase<SetChatReceiptsEnabled>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => IdentityOpCode.SetChatReceiptsEnabled;

    /// <summary>Whether typing indicators and read receipts are shown in the caller's organization.</summary>
    [SerializeOrder(0)]
    public bool Enabled { get; set; }
}
