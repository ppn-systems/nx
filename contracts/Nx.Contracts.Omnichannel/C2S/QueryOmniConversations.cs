// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;

namespace Nx.Contracts.Omnichannel.C2S;

/// <summary>
/// Queries conversations with filters and a keyset cursor.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class QueryOmniConversations : PacketBase<QueryOmniConversations>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => OmnichannelOpCode.QueryOmniConversations;

    /// <summary>Filter criteria.</summary>
    [SerializeOrder(0)]
    public OmniConversationQueryWire Query { get; set; } = new();

    /// <summary>Cursor sort key, or <c>0</c> for the first page.</summary>
    [SerializeOrder(1)]
    public long CursorSortKeyUnixMs { get; set; }

    /// <summary>Cursor conversation, or <see cref="Guid.Empty"/>.</summary>
    [SerializeOrder(2)]
    public Guid CursorConversationId { get; set; }

    /// <summary>Maximum rows to return.</summary>
    [SerializeOrder(3)]
    public int Limit { get; set; }
}
