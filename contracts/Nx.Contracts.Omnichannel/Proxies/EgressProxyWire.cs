// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nalix.Abstractions.Serialization;

namespace Nx.Contracts.Omnichannel.Proxies;

/// <summary>Wire summary of one egress proxy of the organization. It never carries a user name or a password.</summary>
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class EgressProxyWire
{
    /// <summary>Factory method required by Nalix <c>LiteSerializer.Fill</c>.</summary>
    public static EgressProxyWire Create() => new();

    /// <summary>Proxy identifier.</summary>
    [SerializeOrder(0)]
    public Guid ProxyId { get; set; }

    /// <summary>Display name.</summary>
    [SerializeOrder(1)]
    public string Name { get; set; } = string.Empty;

    /// <summary>Protocol.</summary>
    [SerializeOrder(2)]
    public EgressProxyKind Kind { get; set; }

    /// <summary>Host name or IP address.</summary>
    [SerializeOrder(3)]
    public string Host { get; set; } = string.Empty;

    /// <summary>Port.</summary>
    [SerializeOrder(4)]
    public int Port { get; set; }

    /// <summary>Whether credentials are stored.</summary>
    [SerializeOrder(5)]
    public bool HasCredentials { get; set; }

    /// <summary>Time of the last check in Unix milliseconds, or <c>0</c>.</summary>
    [SerializeOrder(6)]
    public long LastCheckedAtUnixMs { get; set; }

    /// <summary>Result of the last check.</summary>
    [SerializeOrder(7)]
    public EgressProxyCheckOutcome LastCheckOutcome { get; set; }

    /// <summary>Number of channel accounts that use the proxy.</summary>
    [SerializeOrder(8)]
    public int AccountCount { get; set; }
}
