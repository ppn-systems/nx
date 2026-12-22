// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Diagnostics.CodeAnalysis;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;

namespace Nx.Contracts.Omnichannel.QuickReplies.C2S;

/// <summary>
/// Creates or updates a quick reply template.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class UpsertQuickReplyTemplate : PacketBase<UpsertQuickReplyTemplate>, IPacketStaticOpcode, IPacketValidatable
{

    /// <inheritdoc />
    public static ushort StaticOpCode => OmnichannelOpCode.UpsertQuickReplyTemplate;

    /// <summary>Quick reply to store.</summary>
    [SerializeOrder(0)]
    public QuickReplyWire QuickReply { get; set; } = new();

    /// <inheritdoc />
    public bool Validate([NotNullWhen(false)] out string? failureReason)
    {
        if (this.QuickReply is null || !this.QuickReply.IsWithinBounds())
        {
            failureReason = "QuickReply exceeds the wire bound.";
            return false;
        }

        failureReason = null;
        return true;
    }
}
