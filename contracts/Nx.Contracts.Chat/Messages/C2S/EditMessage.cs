// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Diagnostics.CodeAnalysis;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;
using Nx.Contracts.Common.Wire;

namespace Nx.Contracts.Chat.Messages.C2S;

/// <summary>
/// Replaces the text body of the caller's own message. Mentions are not re-parsed in v1.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class EditMessage : PacketBase<EditMessage>, IPacketStaticOpcode, IPacketValidatable
{
    /// <summary>Wire-level bound for <see cref="Body"/>; must equal ChatDomainPolicy.MaxMessageBodyUtf8Bytes.</summary>
    public const int MaxBodyUtf8Bytes = 8192;

    /// <inheritdoc />
    public static ushort StaticOpCode => ChatOpCode.EditMessage;

    /// <summary>Target room identifier.</summary>
    [SerializeOrder(0)]
    public Guid RoomId { get; set; }

    /// <summary>Target message identifier.</summary>
    [SerializeOrder(1)]
    public Guid MessageId { get; set; }

    /// <summary>New message text.</summary>
    [SerializeOrder(2)]
    public string Body { get; set; } = string.Empty;

    /// <inheritdoc />
    public bool Validate([NotNullWhen(false)] out string? failureReason)
    {
        if (!WireBounds.WithinUtf8Bytes(this.Body, MaxBodyUtf8Bytes))
        {
            failureReason = "Body exceeds the wire bound.";
            return false;
        }

        failureReason = null;
        return true;
    }
}
