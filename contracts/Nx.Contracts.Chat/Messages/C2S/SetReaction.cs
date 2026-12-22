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
/// Sets or replaces the caller's single reaction on a message.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class SetReaction : PacketBase<SetReaction>, IPacketStaticOpcode, IPacketValidatable
{
    /// <summary>Wire-level bound for <see cref="Emoji"/>; must equal the length check in <c>ReactionEmoji.TryNormalize</c>.</summary>
    public const int MaxEmoji = 16;

    /// <inheritdoc />
    public static ushort StaticOpCode => ChatOpCode.SetReaction;

    /// <summary>Target room identifier.</summary>
    [SerializeOrder(0)]
    public Guid RoomId { get; set; }

    /// <summary>Target message identifier.</summary>
    [SerializeOrder(1)]
    public Guid MessageId { get; set; }

    /// <summary>Requested emoji; must be allowlisted.</summary>
    [SerializeOrder(2)]
    public string Emoji { get; set; } = string.Empty;

    /// <inheritdoc />
    public bool Validate([NotNullWhen(false)] out string? failureReason)
    {
        if (!WireBounds.Within(this.Emoji, MaxEmoji))
        {
            failureReason = "Emoji exceeds the wire bound.";
            return false;
        }

        failureReason = null;
        return true;
    }
}
