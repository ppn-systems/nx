// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Diagnostics.CodeAnalysis;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;
using Nx.Contracts.Common.Wire;

namespace Nx.Contracts.Chat.Rooms.C2S;

/// <summary>
/// Adds one or more organization members to a channel. Replies with <c>MutationResult</c>.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class AddRoomMembers : PacketBase<AddRoomMembers>, IPacketStaticOpcode, IPacketValidatable
{
    /// <summary>Wire-level bound for <see cref="MemberIds"/>; must equal ChatDomainPolicy.MaxMemberIdsPerRequest.</summary>
    public const int MaxMemberIds = 200;

    /// <inheritdoc />
    public static ushort StaticOpCode => ChatOpCode.AddRoomMembers;

    /// <summary>Target channel identifier.</summary>
    [SerializeOrder(0)]
    public Guid RoomId { get; set; }

    /// <summary>Member identifiers in the caller's organization to add.</summary>
    [SerializeOrder(1)]
    public Guid[] MemberIds { get; set; } = [];

    /// <inheritdoc />
    public bool Validate([NotNullWhen(false)] out string? failureReason)
    {
        if (!WireBounds.Within(this.MemberIds, MaxMemberIds))
        {
            failureReason = "MemberIds exceeds the wire bound.";
            return false;
        }

        failureReason = null;
        return true;
    }
}
