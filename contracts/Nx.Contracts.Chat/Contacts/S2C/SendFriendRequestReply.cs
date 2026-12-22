// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;
using Nx.Contracts.Common;

namespace Nx.Contracts.Chat.Contacts.S2C;

/// <summary>
/// Reply to <see cref="C2S.SendFriendRequest"/> carrying the created request identifier or mutual auto-acceptance flag.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class SendFriendRequestReply : PacketBase<SendFriendRequestReply>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => ChatOpCode.SendFriendRequestReply;

    /// <summary>Operation outcome status.</summary>
    [SerializeOrder(0)]
    public OpStatus Status { get; set; }

    /// <summary>Friend request identifier, or <see cref="Guid.Empty"/> on error.</summary>
    [SerializeOrder(1)]
    public Guid RequestId { get; set; }

    /// <summary>True when a reciprocal pending request already existed and the pair became friends immediately.</summary>
    [SerializeOrder(2)]
    public bool AutoAccepted { get; set; }
}
