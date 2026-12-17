// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using Nx.Contracts.Chat;
using Nx.Domain.Identifiers;

namespace Nx.Domain.Chat;

/// <summary>
/// Domain representation of a persisted chat room.
/// </summary>
public sealed record RoomRecord
{
    /// <summary>Owning organization identifier.</summary>
    public required OrganizationId OrganizationId { get; init; }

    /// <summary>Room identifier.</summary>
    public required RoomId Id { get; init; }

    /// <summary>Room kind.</summary>
    public required RoomKind Kind { get; init; }

    /// <summary>Channel name, or <see langword="null"/> for direct rooms.</summary>
    public string? Name { get; init; }

    /// <summary>Optional channel topic.</summary>
    public string? Topic { get; init; }

    /// <summary>Canonical lower peer member ID for direct rooms.</summary>
    public MemberId? DirectLowMemberId { get; init; }

    /// <summary>Canonical higher peer member ID for direct rooms.</summary>
    public MemberId? DirectHighMemberId { get; init; }

    /// <summary>Monotonic head sequence number for the room timeline.</summary>
    public long LastSeq { get; init; }

    /// <summary>Metadata version counter.</summary>
    public int MetadataVersion { get; init; }

    /// <summary>Current room member count.</summary>
    public int MemberCount { get; init; }

    /// <summary>Posting policy.</summary>
    public RoomPostPolicy PostPolicy { get; init; }

    /// <summary>Directory sync source for managed channels, or <see langword="null"/>.</summary>
    public string? ManagedSource { get; init; }

    /// <summary>Whether retention purge is blocked by legal hold.</summary>
    public bool LegalHold { get; init; }

    /// <summary>Creator member identifier.</summary>
    public required MemberId CreatedBy { get; init; }

    /// <summary>UTC creation timestamp.</summary>
    public DateTimeOffset CreatedAt { get; init; }

    /// <summary>UTC archival timestamp, or <see langword="null"/> when active.</summary>
    public DateTimeOffset? ArchivedAt { get; init; }
}
