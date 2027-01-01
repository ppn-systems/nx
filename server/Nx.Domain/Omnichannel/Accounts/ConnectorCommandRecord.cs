// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Contracts.Omnichannel;
using Nx.Domain.Identifiers;

namespace Nx.Domain.Omnichannel.Accounts;

/// <summary>Command sent from Nx.Host to a connector process.</summary>
public sealed record ConnectorCommandRecord
{
    /// <summary>Owning organization.</summary>
    public required OrganizationId OrganizationId { get; init; }

    /// <summary>Command identifier (UUIDv7).</summary>
    public required Guid Id { get; init; }

    /// <summary>Target connector kind.</summary>
    public required ChannelKind ChannelKind { get; init; }

    /// <summary>Target channel account, when applicable.</summary>
    public Guid? ChannelAccountId { get; init; }

    /// <summary>Command kind.</summary>
    public required ConnectorCommandKind Kind { get; init; }

    /// <summary>Lifecycle state.</summary>
    public required ConnectorCommandState State { get; init; }

    /// <summary>Requesting member.</summary>
    public required MemberId RequestedByMemberId { get; init; }

    /// <summary>The request while the command waits or runs; the result once it ended.</summary>
    public string PayloadJson { get; init; } = "{}";

    /// <summary>UTC creation time.</summary>
    public DateTimeOffset CreatedAt { get; init; }

    /// <summary>UTC last update time.</summary>
    public DateTimeOffset UpdatedAt { get; init; }

    /// <summary>UTC expiry time.</summary>
    public DateTimeOffset ExpiresAt { get; init; }
}
