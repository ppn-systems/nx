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
/// Searches messages within a room using Vietnamese-aware full-text matching plus optional sender and time filters.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class SearchRoomMessages : PacketBase<SearchRoomMessages>, IPacketStaticOpcode, IPacketValidatable
{
    /// <summary>Wire-level bound for <see cref="Query"/>; must equal ChatDomainPolicy.MaxSearchQueryLength plus <c>WireBounds.TextSlack</c> (the service trims before checking).</summary>
    public const int MaxQuery = 200 + WireBounds.TextSlack;

    /// <inheritdoc />
    public static ushort StaticOpCode => ChatOpCode.SearchRoomMessages;

    /// <summary>
    /// Target room identifier, or <see cref="Guid.Empty"/> to search every room the caller belongs to.
    /// </summary>
    [SerializeOrder(0)]
    public Guid RoomId { get; set; }

    /// <summary>Search query string.</summary>
    [SerializeOrder(1)]
    public string Query { get; set; } = string.Empty;

    /// <summary>Optional sender filter, or <see cref="Guid.Empty"/> for any sender.</summary>
    [SerializeOrder(2)]
    public Guid SenderMemberId { get; set; }

    /// <summary>Optional inclusive start timestamp in UTC Unix milliseconds, or <c>0</c>.</summary>
    [SerializeOrder(3)]
    public long FromUnixMs { get; set; }

    /// <summary>Optional inclusive end timestamp in UTC Unix milliseconds, or <c>0</c>.</summary>
    [SerializeOrder(4)]
    public long ToUnixMs { get; set; }

    /// <summary>Maximum number of matching messages to return.</summary>
    [SerializeOrder(5)]
    public int Limit { get; set; } = 50;

    /// <summary>
    /// Keyset cursor timestamp in UTC Unix milliseconds, or <c>0</c> for none. Together with
    /// <see cref="BeforeMessageId"/> it returns only rows strictly older than <c>(created_at, id)</c>, newest first.
    /// </summary>
    [SerializeOrder(6)]
    public long BeforeUnixMs { get; set; }

    /// <summary>Keyset cursor message identifier paired with <see cref="BeforeUnixMs"/>, or <see cref="Guid.Empty"/> for none.</summary>
    [SerializeOrder(7)]
    public Guid BeforeMessageId { get; set; }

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
