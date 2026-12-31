// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Contracts.Omnichannel.Proxies;
using Nx.Domain.Identifiers;

namespace Nx.Domain.Omnichannel.Accounts;

/// <summary>A proxy of one organization that channel accounts may send their provider traffic through.</summary>
public sealed record EgressProxyRecord
{
    /// <summary>Owning organization.</summary>
    public required OrganizationId OrganizationId { get; init; }

    /// <summary>Proxy identifier (UUIDv7).</summary>
    public required Guid Id { get; init; }

    /// <summary>Display name.</summary>
    public required string Name { get; init; }

    /// <summary>Protocol.</summary>
    public required EgressProxyKind Kind { get; init; }

    /// <summary>Normalized host name or IP address.</summary>
    public required string Host { get; init; }

    /// <summary>Port.</summary>
    public required int Port { get; init; }

    /// <summary>Encrypted user name and password, or <see langword="null"/>.</summary>
    public byte[]? EncryptedCredentials { get; init; }

    /// <summary>Grows with every change of the protocol, address or credentials; a rename or a check leaves it.</summary>
    public int Revision { get; init; } = 1;

    /// <summary>UTC time of the last check.</summary>
    public DateTimeOffset? CheckedAt { get; init; }

    /// <summary>Result of the last check.</summary>
    public EgressProxyCheckOutcome CheckOutcome { get; init; }
}

/// <summary>A proxy with the number of channel accounts that use it.</summary>
/// <param name="Proxy">The proxy.</param>
/// <param name="AccountCount">Accounts that point to it.</param>
public sealed record EgressProxyUsage(EgressProxyRecord Proxy, int AccountCount);

/// <summary>Which proxy, at which revision, one channel account points to.</summary>
/// <param name="ProxyId">The assigned proxy, or <see langword="null"/>.</param>
/// <param name="Revision">Revision of that proxy, or <c>0</c>.</param>
public readonly record struct EgressProxyBinding(Guid? ProxyId, int Revision);

/// <summary>Outcome of a write on an egress proxy or an assignment.</summary>
public enum EgressProxyChange
{
    /// <summary>The write was applied.</summary>
    Applied,

    /// <summary>Nothing differed.</summary>
    Unchanged,

    /// <summary>The proxy or the account is not in the organization.</summary>
    NotFound,

    /// <summary>The proxy is used, already being checked, or was changed meanwhile.</summary>
    Conflict,

    /// <summary>The organization holds the maximum number of proxies.</summary>
    LimitReached,
}
