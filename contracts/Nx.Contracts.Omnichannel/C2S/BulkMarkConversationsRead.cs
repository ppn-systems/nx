// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Diagnostics.CodeAnalysis;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;
using Nx.Contracts.Common;

namespace Nx.Contracts.Omnichannel.C2S;

/// <summary>
/// Marks many conversations read.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class BulkMarkConversationsRead : PacketBase<BulkMarkConversationsRead>, IPacketStaticOpcode, IPacketValidatable
{
    /// <summary>Wire-level bound for <see cref="ConversationIds"/>; must equal <c>InboxService.MaxBulkConversations</c>.</summary>
    public const int MaxConversationIds = 100;

    /// <inheritdoc />
    public static ushort StaticOpCode => OmnichannelOpCode.BulkMarkConversationsRead;

    /// <summary>Target conversations.</summary>
    [SerializeOrder(0)]
    public Guid[] ConversationIds { get; set; } = [];

    /// <inheritdoc />
    public bool Validate([NotNullWhen(false)] out string? failureReason)
    {
        if (!WireBounds.Within(this.ConversationIds, MaxConversationIds))
        {
            failureReason = "ConversationIds exceeds the wire bound.";
            return false;
        }

        failureReason = null;
        return true;
    }
}
