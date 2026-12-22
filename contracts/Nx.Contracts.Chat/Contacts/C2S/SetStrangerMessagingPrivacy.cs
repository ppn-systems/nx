// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;

namespace Nx.Contracts.Chat.Contacts.C2S;

/// <summary>
/// Updates whether non-friend organization colleagues may send direct messages to the caller.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class SetStrangerMessagingPrivacy : PacketBase<SetStrangerMessagingPrivacy>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => ChatOpCode.SetStrangerMessagingPrivacy;

    /// <summary>True to allow direct messages from non-friend colleagues; false to require friendship.</summary>
    [SerializeOrder(0)]
    public bool AllowStrangerMessages { get; set; } = true;
}
