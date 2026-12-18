// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;
using Nx.Contracts.Common;

namespace Nx.Contracts.Omnichannel.S2C;

/// <summary>
/// Reply to <see cref="C2S.QueryOmniConversations"/>.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class QueryOmniConversationsReply : PacketBase<QueryOmniConversationsReply>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => OmnichannelOpCode.QueryOmniConversationsReply;

    /// <summary>Operation outcome status.</summary>
    [SerializeOrder(0)]
    public OpStatus Status { get; set; }

    /// <summary>Matching conversations.</summary>
    [SerializeOrder(1)]
    public OmniConversationWire[] Conversations { get; set; } = [];

    /// <summary>Next cursor sort key.</summary>
    [SerializeOrder(2)]
    public long NextCursorSortKeyUnixMs { get; set; }

    /// <summary>Next cursor conversation.</summary>
    [SerializeOrder(3)]
    public Guid NextCursorConversationId { get; set; }

    /// <summary>Whether more rows exist.</summary>
    [SerializeOrder(4)]
    public bool HasMore { get; set; }
}
