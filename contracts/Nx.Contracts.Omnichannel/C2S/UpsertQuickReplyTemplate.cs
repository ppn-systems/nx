// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;

namespace Nx.Contracts.Omnichannel.C2S;

/// <summary>
/// Creates or updates a quick reply template.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class UpsertQuickReplyTemplate : PacketBase<UpsertQuickReplyTemplate>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => OmnichannelOpCode.UpsertQuickReplyTemplate;

    /// <summary>Quick reply to store.</summary>
    [SerializeOrder(0)]
    public QuickReplyWire QuickReply { get; set; } = new();
}
