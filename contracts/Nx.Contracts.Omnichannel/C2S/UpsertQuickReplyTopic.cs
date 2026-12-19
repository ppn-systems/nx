// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System.Diagnostics.CodeAnalysis;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;

namespace Nx.Contracts.Omnichannel.C2S;

/// <summary>
/// Creates or updates a quick-reply topic.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class UpsertQuickReplyTopic : PacketBase<UpsertQuickReplyTopic>, IPacketStaticOpcode, IPacketValidatable
{

    /// <inheritdoc />
    public static ushort StaticOpCode => OmnichannelOpCode.UpsertQuickReplyTopic;

    /// <summary>Topic to store.</summary>
    [SerializeOrder(0)]
    public QuickReplyTopicWire Topic { get; set; } = new();

    /// <inheritdoc />
    public bool Validate([NotNullWhen(false)] out string? failureReason)
    {
        if (this.Topic is null || !this.Topic.IsWithinBounds())
        {
            failureReason = "Topic exceeds the wire bound.";
            return false;
        }

        failureReason = null;
        return true;
    }
}
