// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Context;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel.Proxies;
using Nx.Domain.Omnichannel;

namespace Nx.Abstractions.Omnichannel;

/// <summary>A proxy as an administrator typed it. The user name and password are write-only.</summary>
/// <param name="ProxyId"><see cref="Guid.Empty"/> to create.</param>
/// <param name="Name">Display name.</param>
/// <param name="Kind">Protocol.</param>
/// <param name="Host">Host name or IP address.</param>
/// <param name="Port">Port.</param>
/// <param name="UserName">New user name, or empty to keep the stored credentials.</param>
/// <param name="Password">New password, set together with the user name.</param>
/// <param name="RemoveCredentials">Removes the stored credentials.</param>
public sealed record UpsertEgressProxyCommand(
    Guid ProxyId,
    string Name,
    EgressProxyKind Kind,
    string Host,
    int Port,
    string UserName,
    string Password,
    bool RemoveCredentials)
{
    /// <summary>Leaves the user name and password out of any text form (D17).</summary>
    public override string ToString() => nameof(UpsertEgressProxyCommand);
}

/// <summary>Result of listing egress proxies.</summary>
/// <param name="Status">Operation status.</param>
/// <param name="Proxies">The organization's proxies.</param>
/// <param name="CanStoreCredentials">Whether the server holds the key that protects credentials.</param>
public readonly record struct ListEgressProxiesResult(OpStatus Status, IReadOnlyList<EgressProxyUsage> Proxies, bool CanStoreCredentials);

/// <summary>Result of creating or changing an egress proxy.</summary>
/// <param name="Status">Operation status.</param>
/// <param name="ProxyId">The proxy.</param>
public readonly record struct UpsertEgressProxyResult(OpStatus Status, Guid ProxyId);

/// <summary>Administration of egress proxies. Every operation needs channel account management.</summary>
public interface IEgressProxyService
{
    /// <summary>Lists the proxies with their use counts.</summary>
    Task<ListEgressProxiesResult> ListAsync(RequestContext context, CancellationToken ct = default);

    /// <summary>Creates or changes a proxy.</summary>
    Task<UpsertEgressProxyResult> UpsertAsync(RequestContext context, UpsertEgressProxyCommand command, CancellationToken ct = default);

    /// <summary>Deletes a proxy no account uses.</summary>
    Task<OpStatus> DeleteAsync(RequestContext context, Guid proxyId, CancellationToken ct = default);

    /// <summary>Assigns a proxy to an account, or removes the assignment with <see cref="Guid.Empty"/>.</summary>
    Task<OpStatus> AssignAsync(RequestContext context, Guid channelAccountId, Guid proxyId, CancellationToken ct = default);

    /// <summary>Queues a check of a proxy.</summary>
    Task<OpStatus> CheckAsync(RequestContext context, Guid proxyId, CancellationToken ct = default);
}
