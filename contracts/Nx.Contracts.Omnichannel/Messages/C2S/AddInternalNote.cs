// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Diagnostics.CodeAnalysis;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;
using Nx.Contracts.Common.Wire;

namespace Nx.Contracts.Omnichannel.Messages.C2S;

/// <summary>
/// Adds an internal note that is never delivered to the customer.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class AddInternalNote : PacketBase<AddInternalNote>, IPacketStaticOpcode, IPacketValidatable
{
    /// <summary>Wire-level bound for <see cref="Body"/>; must equal <c>OutboundMessageService.MaxBodyLength</c> plus <c>WireBounds.TextSlack</c> (the service trims before checking).</summary>
    public const int MaxBody = 4000 + WireBounds.TextSlack;

    /// <inheritdoc />
    public static ushort StaticOpCode => OmnichannelOpCode.AddInternalNote;

    /// <summary>Conversation identifier.</summary>
    [SerializeOrder(0)]
    public Guid ConversationId { get; set; }

    /// <summary>Client-generated dedupe identifier.</summary>
    [SerializeOrder(1)]
    public Guid ClientMessageId { get; set; }

    /// <summary>Note text.</summary>
    [SerializeOrder(2)]
    public string Body { get; set; } = string.Empty;

    /// <inheritdoc />
    public bool Validate([NotNullWhen(false)] out string? failureReason)
    {
        if (!WireBounds.Within(this.Body, MaxBody))
        {
            failureReason = "Body exceeds the wire bound.";
            return false;
        }

        failureReason = null;
        return true;
    }
}
