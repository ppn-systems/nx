// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Diagnostics.CodeAnalysis;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;
using Nx.Contracts.Common.Wire;

namespace Nx.Contracts.Chat.Administration.C2S;

/// <summary>
/// Adds organization members to a channel on an administrator's authority. Replies with <c>MutationResult</c>.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class AddAdministeredRoomMembers : PacketBase<AddAdministeredRoomMembers>, IPacketStaticOpcode, IPacketValidatable
{
    /// <summary>Wire-level bound for <see cref="MemberIds"/>; must equal ChatDomainPolicy.MaxMemberIdsPerRequest.</summary>
    public const int MaxMemberIds = 200;

    /// <inheritdoc />
    public static ushort StaticOpCode => ChatOpCode.AddAdministeredRoomMembers;

    /// <summary>Target channel.</summary>
    [SerializeOrder(0)]
    public Guid RoomId { get; set; }

    /// <summary>Members of the caller's organization to add; never the caller.</summary>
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
