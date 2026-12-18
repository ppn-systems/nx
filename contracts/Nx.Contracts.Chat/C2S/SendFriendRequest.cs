// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;

namespace Nx.Contracts.Chat.C2S;

/// <summary>
/// Sends an intra-organization friend request to a colleague.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class SendFriendRequest : PacketBase<SendFriendRequest>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => ChatOpCode.SendFriendRequest;

    /// <summary>Target colleague member identifier.</summary>
    [SerializeOrder(0)]
    public Guid TargetMemberId { get; set; }

    /// <summary>Optional greeting message.</summary>
    [SerializeOrder(1)]
    public string Greeting { get; set; } = string.Empty;

    /// <summary>Origin source identifier (e.g. directory, chat, profile).</summary>
    [SerializeOrder(2)]
    public string Source { get; set; } = string.Empty;
}
