// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Diagnostics.CodeAnalysis;
using System;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Common.Paging;
using Nx.Contracts.Common.Wire;

namespace Nx.Contracts.Chat.Administration.C2S;

/// <summary>
/// Requests one page, by cursor or by number, of the members of a channel, for administration: owners first, then moderators, then
/// members, each by name without accents or case.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class ListAdministeredRoomMembers : PacketBase<ListAdministeredRoomMembers>, IPacketStaticOpcode, IPacketValidatable, IPagedRequest
{
    /// <summary>Wire-level bound for <see cref="Query"/>.</summary>
    public const int MaxQuery = 128;

    /// <inheritdoc />
    public static ushort StaticOpCode => ChatOpCode.ListAdministeredRoomMembers;

    /// <summary>Target channel.</summary>
    [SerializeOrder(0)]
    public Guid RoomId { get; set; }

    /// <summary>Exclusive keyset cursor; <see cref="Guid.Empty"/> requests the first page.</summary>
    [SerializeOrder(1)]
    public Guid AfterMemberId { get; set; }

    /// <inheritdoc />
    [SerializeOrder(2)]
    public int Limit { get; set; }

    /// <summary>Part of the display name, matched without accents or case; empty lists everybody.</summary>
    [SerializeOrder(3)]
    public string Query { get; set; } = string.Empty;

    /// <summary>
    /// Role of the row <see cref="AfterMemberId"/> as the caller was shown it; ignored on the first page. The page
    /// starts after that position even when that person has left the room since.
    /// </summary>
    [SerializeOrder(4)]
    public RoomMemberRole AfterRole { get; set; }

    /// <inheritdoc />
    [SerializeOrder(5)]
    public int Page { get; set; }

    /// <inheritdoc />
    public bool Validate([NotNullWhen(false)] out string? failureReason)
    {
        if (!WireBounds.Within(this.Query, MaxQuery))
        {
            failureReason = "Query exceeds the wire bound.";
            return false;
        }

        failureReason = null;
        return true;
    }
}
