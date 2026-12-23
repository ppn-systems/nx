// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel.Proxies;

namespace Nx.Socket.Omnichannel;

/// <summary>Client copy of an egress proxy. Its credentials are never returned, only whether there are any.</summary>
public sealed record EgressProxySnapshot(
    Guid ProxyId,
    string Name,
    EgressProxyKind Kind,
    string Host,
    int Port,
    bool HasCredentials,
    long LastCheckedAtUnixMs,
    EgressProxyCheckOutcome LastCheckOutcome,
    int AccountCount);

/// <summary>Client outcome of <c>ListEgressProxies</c>.</summary>
/// <param name="Status">Outcome of the call.</param>
/// <param name="Proxies">The organization's proxies.</param>
/// <param name="CanStoreCredentials">Whether the server can store a user name and password.</param>
public sealed record ListEgressProxiesOutcome(OpStatus Status, IReadOnlyList<EgressProxySnapshot> Proxies, bool CanStoreCredentials)
{
    /// <summary>Gets a value indicating whether the call succeeded.</summary>
    public bool IsOk => this.Status == OpStatus.Ok;
}

/// <summary>Client outcome of <c>UpsertEgressProxy</c>.</summary>
public sealed record UpsertEgressProxyOutcome(OpStatus Status, Guid ProxyId)
{
    /// <summary>Gets a value indicating whether the call succeeded.</summary>
    public bool IsOk => this.Status == OpStatus.Ok;
}

/// <summary>
/// What to store. <paramref name="ProxyId"/> <see cref="Guid.Empty"/> creates a proxy. An empty user name and password keep
/// the stored ones, unless <paramref name="RemoveCredentials"/> is set.
/// </summary>
public sealed record EgressProxyDraft(
    Guid ProxyId,
    string Name,
    EgressProxyKind Kind,
    string Host,
    int Port,
    string UserName = "",
    string Password = "",
    bool RemoveCredentials = false)
{
    /// <summary>Keeps the credentials out of any text made from this value.</summary>
    public override string ToString() => $"{nameof(EgressProxyDraft)} {this.ProxyId:D}";
}
