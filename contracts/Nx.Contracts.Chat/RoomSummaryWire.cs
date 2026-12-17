// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using Nalix.Abstractions.Serialization;

namespace Nx.Contracts.Chat;

/// <summary>
/// Packable wire summary of a chat room and the caller's unread/mention state.
/// </summary>
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class RoomSummaryWire
{
    /// <summary>Factory method required by Nalix <c>LiteSerializer.Fill</c>.</summary>
    public static RoomSummaryWire Create() => new();

    /// <summary>Unique room identifier.</summary>
    [SerializeOrder(0)]
    public Guid RoomId { get; set; }

    /// <summary>Room kind.</summary>
    [SerializeOrder(1)]
    public RoomKindWire Kind { get; set; } = RoomKindWire.Direct;

    /// <summary>Channel name, or empty for direct message rooms.</summary>
    [SerializeOrder(2)]
    public string Name { get; set; } = string.Empty;

    /// <summary>Channel topic, or empty when unset.</summary>
    [SerializeOrder(3)]
    public string Topic { get; set; } = string.Empty;

    /// <summary>Peer member identifier for direct message rooms, or <see cref="Guid.Empty"/> for channels.</summary>
    [SerializeOrder(4)]
    public Guid PeerMemberId { get; set; }

    /// <summary>Current head sequence of the room timeline.</summary>
    [SerializeOrder(5)]
    public long LastSeq { get; set; }

    /// <summary>Monotonic room metadata version.</summary>
    [SerializeOrder(6)]
    public int MetadataVersion { get; set; }

    /// <summary>Current member count in the room.</summary>
    [SerializeOrder(7)]
    public int MemberCount { get; set; }

    /// <summary>Caller's role inside the room.</summary>
    [SerializeOrder(8)]
    public RoomMemberRoleWire MyRole { get; set; } = RoomMemberRoleWire.Member;

    /// <summary>Caller's highest read sequence in the room.</summary>
    [SerializeOrder(9)]
    public long LastReadSeq { get; set; }

    /// <summary>Direct <c>@user</c> mention count since <see cref="LastReadSeq"/>.</summary>
    [SerializeOrder(10)]
    public int MentionCount { get; set; }

    /// <summary>Capped unread message count (<c>0..100</c>, where <c>100</c> displays as <c>99+</c>).</summary>
    [SerializeOrder(11)]
    public int UnreadCountCapped { get; set; }

    /// <summary>Capped <c>@all</c> mention count since <see cref="LastReadSeq"/>.</summary>
    [SerializeOrder(12)]
    public int AllMentionCountCapped { get; set; }
}
