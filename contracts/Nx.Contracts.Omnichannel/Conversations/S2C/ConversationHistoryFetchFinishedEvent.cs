// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;

namespace Nx.Contracts.Omnichannel.Conversations.S2C;

/// <summary>
/// Unsolicited server push, sent only to the requester, reporting that a provider history fetch finished.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class ConversationHistoryFetchFinishedEvent : PacketBase<ConversationHistoryFetchFinishedEvent>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => OmnichannelOpCode.ConversationHistoryFetchFinishedEvent;

    /// <summary>Connector command identifier returned by the request.</summary>
    [SerializeOrder(0)]
    public Guid CommandId { get; set; }

    /// <summary>How the fetch finished.</summary>
    [SerializeOrder(1)]
    public ConversationHistoryFetchOutcome Outcome { get; set; }
}
