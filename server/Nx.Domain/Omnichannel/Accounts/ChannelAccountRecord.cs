// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Accounts;
using Nx.Domain.Identifiers;

namespace Nx.Domain.Omnichannel.Accounts;

/// <summary>Connected external channel account (metadata only; session material is read separately).</summary>
public sealed record ChannelAccountRecord
{
    /// <summary>Owning organization.</summary>
    public required OrganizationId OrganizationId { get; init; }

    /// <summary>Channel account identifier (UUIDv7).</summary>
    public required Guid Id { get; init; }

    /// <summary>Provider kind.</summary>
    public required ChannelKind Kind { get; init; }

    /// <summary>Human-readable account name.</summary>
    public required string DisplayName { get; init; }

    /// <summary>Provider-side account uid once known.</summary>
    public string? ExternalAccountUid { get; init; }

    /// <summary>Connection state.</summary>
    public required ChannelAccountState State { get; init; }

    /// <summary>Machine-readable reason for the current state.</summary>
    public string StateReason { get; init; } = string.Empty;

    /// <summary>Egress proxy the connector uses for this account, or <see langword="null"/> for a direct connection.</summary>
    public Guid? EgressProxyId { get; init; }

    /// <summary>Member who created the account.</summary>
    public required MemberId CreatedByMemberId { get; init; }

    /// <summary>UTC creation time.</summary>
    public DateTimeOffset CreatedAt { get; init; }

    /// <summary>UTC last update time.</summary>
    public DateTimeOffset UpdatedAt { get; init; }

    /// <summary>UTC time of the last successful connection.</summary>
    public DateTimeOffset? LastConnectedAt { get; init; }

    /// <summary>Member appointed to re-assign this account's conversations, or null.</summary>
    public MemberId? ManagerMemberId { get; init; }

    /// <summary>Since when the account is degraded or needs a new login, or <see langword="null"/> while it is not down.</summary>
    public DateTimeOffset? DownSince { get; init; }

    /// <summary>
    /// Since when no connector serves this Active account, or <see langword="null"/>. A fact of the moment the record was
    /// read: the state stays as the connector left it.
    /// </summary>
    public DateTimeOffset? UnservedSince { get; init; }
}
