// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Diagnostics.CodeAnalysis;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;
using Nx.Contracts.Common.Wire;

namespace Nx.Contracts.Omnichannel.Proxies.C2S;

/// <summary>
/// Creates or changes an egress proxy. Changing the host, port or protocol of a proxy with credentials needs them again, or their removal.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class UpsertEgressProxy : PacketBase<UpsertEgressProxy>, IPacketStaticOpcode, IPacketValidatable
{
    /// <inheritdoc />
    public static ushort StaticOpCode => OmnichannelOpCode.UpsertEgressProxy;

    /// <summary>Wire-level bound for <see cref="Name"/>; the service trims and then allows <c>EgressProxyRules.MaxNameLength</c>.</summary>
    public const int MaxName = 80 + WireBounds.TextSlack;

    /// <summary>Wire-level bound for <see cref="Host"/>; the service trims and then allows <c>EgressProxyRules.MaxHostLength</c>.</summary>
    public const int MaxHost = 253 + WireBounds.TextSlack;

    /// <summary>Wire-level bound for <see cref="UserName"/>.</summary>
    public const int MaxUserName = 255;

    /// <summary>Wire-level bound for <see cref="Password"/>.</summary>
    public const int MaxPassword = 255;

    /// <summary><see cref="Guid.Empty"/> creates a proxy; otherwise the proxy to change.</summary>
    [SerializeOrder(0)]
    public Guid ProxyId { get; set; }

    /// <summary>Display name.</summary>
    [SerializeOrder(1)]
    public string Name { get; set; } = string.Empty;

    /// <summary>Protocol.</summary>
    [SerializeOrder(2)]
    public EgressProxyKind Kind { get; set; }

    /// <summary>Host name or IP address, without scheme, path or user part.</summary>
    [SerializeOrder(3)]
    public string Host { get; set; } = string.Empty;

    /// <summary>Port.</summary>
    [SerializeOrder(4)]
    public int Port { get; set; }

    /// <summary>Write-only user name; empty keeps the stored credentials.</summary>
    [SerializeOrder(5)]
    public string UserName { get; set; } = string.Empty;

    /// <summary>Write-only password; set together with <see cref="UserName"/>.</summary>
    [SerializeOrder(6)]
    public string Password { get; set; } = string.Empty;

    /// <summary>Removes the stored credentials.</summary>
    [SerializeOrder(7)]
    public bool RemoveCredentials { get; set; }

    /// <inheritdoc />
    public bool Validate([NotNullWhen(false)] out string? failureReason)
    {
        if (!WireBounds.Within(this.Name, MaxName))
        {
            failureReason = "Name exceeds the wire bound.";
            return false;
        }

        if (!WireBounds.Within(this.Host, MaxHost))
        {
            failureReason = "Host exceeds the wire bound.";
            return false;
        }

        if (!WireBounds.Within(this.UserName, MaxUserName))
        {
            failureReason = "UserName exceeds the wire bound.";
            return false;
        }

        if (!WireBounds.Within(this.Password, MaxPassword))
        {
            failureReason = "Password exceeds the wire bound.";
            return false;
        }

        failureReason = null;
        return true;
    }
}
