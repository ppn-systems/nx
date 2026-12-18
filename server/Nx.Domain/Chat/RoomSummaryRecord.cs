// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using Nx.Contracts.Chat;
using Nx.Domain.Identifiers;

namespace Nx.Domain.Chat;

/// <summary>
/// Authoritative room summary returned by <c>SyncRooms</c>.
/// </summary>
public sealed record RoomSummaryRecord
{
    /// <summary>Room identifier.</summary>
    public required RoomId RoomId { get; init; }

    /// <summary>Room kind.</summary>
    public required RoomKind Kind { get; init; }

    /// <summary>Channel name, or empty for direct rooms.</summary>
    public string Name { get; init; } = string.Empty;

    /// <summary>Channel topic, or empty when unset.</summary>
    public string Topic { get; init; } = string.Empty;

    /// <summary>Peer member identifier for direct rooms, or <see langword="null"/> for channels.</summary>
    public MemberId? PeerMemberId { get; init; }

    /// <summary>Current room head sequence.</summary>
    public long LastSeq { get; init; }

    /// <summary>Room metadata version.</summary>
    public int MetadataVersion { get; init; }

    /// <summary>Current member count.</summary>
    public int MemberCount { get; init; }

    /// <summary>Caller's role in the room.</summary>
    public RoomMemberRole MyRole { get; init; }

    /// <summary>Caller's highest read sequence.</summary>
    public long LastReadSeq { get; init; }

    /// <summary>Direct <c>@user</c> mention count since <see cref="LastReadSeq"/>.</summary>
    public int MentionCount { get; init; }

    /// <summary>Capped unread message count (<c>0..100</c>).</summary>
    public int UnreadCountCapped { get; init; }

    /// <summary>Capped <c>@all</c> mention count since <see cref="LastReadSeq"/> (<c>0..100</c>).</summary>
    public int AllMentionCountCapped { get; init; }
}
