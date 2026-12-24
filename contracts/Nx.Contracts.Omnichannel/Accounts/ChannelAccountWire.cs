// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nalix.Abstractions.Serialization;

namespace Nx.Contracts.Omnichannel.Accounts;

/// <summary>
/// Wire summary of a connected channel account. Carries no session material, phone number, or external identifier.
/// </summary>
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class ChannelAccountWire
{
    /// <summary>Factory method required by Nalix <c>LiteSerializer.Fill</c>.</summary>
    public static ChannelAccountWire Create() => new();

    /// <summary>Channel account identifier.</summary>
    [SerializeOrder(0)]
    public Guid ChannelAccountId { get; set; }

    /// <summary>Channel kind.</summary>
    [SerializeOrder(1)]
    public ChannelKind Kind { get; set; }

    /// <summary>Account display name.</summary>
    [SerializeOrder(2)]
    public string DisplayName { get; set; } = string.Empty;

    /// <summary>Connection state.</summary>
    [SerializeOrder(3)]
    public ChannelAccountState State { get; set; }

    /// <summary>Human-readable state reason, or empty.</summary>
    [SerializeOrder(4)]
    public string StateReason { get; set; } = string.Empty;

    /// <summary>Last successful connection time in Unix milliseconds, or <c>0</c>.</summary>
    [SerializeOrder(5)]
    public long LastConnectedAtUnixMs { get; set; }

    /// <summary>Appointed manager member, or <see cref="Guid.Empty"/>.</summary>
    [SerializeOrder(6)]
    public Guid ManagerMemberId { get; set; }

    /// <summary>Assigned egress proxy, or <see cref="Guid.Empty"/>; only set for callers who can manage channel accounts.</summary>
    [SerializeOrder(7)]
    public Guid EgressProxyId { get; set; }

    /// <summary>
    /// Since when the account is down, or not served, in Unix milliseconds; <c>0</c> otherwise. Only set for callers who can
    /// manage channel accounts.
    /// </summary>
    [SerializeOrder(8)]
    public long DownSinceUnixMs { get; set; }

    /// <summary>
    /// Whether the account is Active and no connector serves it. Only set for callers who can manage channel accounts.
    /// </summary>
    [SerializeOrder(9)]
    public bool IsUnserved { get; set; }
}
