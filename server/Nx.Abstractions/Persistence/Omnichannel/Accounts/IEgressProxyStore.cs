// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Omnichannel.Proxies;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel.Accounts;

namespace Nx.Abstractions.Persistence.Omnichannel.Accounts;

/// <summary>
/// Persistence port for egress proxies and their assignment to channel accounts. Every method is bound to one
/// organization and runs under forced row-level security. Writes of an administrator append their audit row in the same
/// transaction.
/// </summary>
public interface IEgressProxyStore
{
    /// <summary>Lists the proxies of the organization with the number of accounts using each.</summary>
    Task<IReadOnlyList<EgressProxyUsage>> ListEgressProxiesAsync(OrganizationId organizationId, CancellationToken ct = default);

    /// <summary>Gets one proxy, or <see langword="null"/>.</summary>
    Task<EgressProxyRecord?> GetEgressProxyAsync(OrganizationId organizationId, Guid proxyId, CancellationToken ct = default);

    /// <summary>Creates a proxy; <see cref="EgressProxyChange.LimitReached"/> at <see cref="EgressProxyRules.MaxPerOrganization"/>.</summary>
    Task<EgressProxyChange> CreateEgressProxyAsync(EgressProxyRecord proxy, MemberId actorMemberId, DateTimeOffset nowUtc, CancellationToken ct = default);

    /// <summary>
    /// Replaces a proxy read at <paramref name="expectedRevision"/>. A record with a higher revision clears the last check.
    /// <see cref="EgressProxyChange.Conflict"/> when the stored revision differs.
    /// </summary>
    Task<EgressProxyChange> UpdateEgressProxyAsync(EgressProxyRecord proxy, int expectedRevision, MemberId actorMemberId, DateTimeOffset nowUtc, CancellationToken ct = default);

    /// <summary>Deletes a proxy; <see cref="EgressProxyChange.Conflict"/> while an account uses it.</summary>
    Task<EgressProxyChange> DeleteEgressProxyAsync(OrganizationId organizationId, Guid proxyId, MemberId actorMemberId, DateTimeOffset nowUtc, CancellationToken ct = default);

    /// <summary>
    /// Points an account to a proxy, or to none. <see cref="EgressProxyChange.NotFound"/> when the account or the proxy is
    /// not in the organization.
    /// </summary>
    Task<EgressProxyChange> SetChannelAccountProxyAsync(
        OrganizationId organizationId,
        Guid channelAccountId,
        Guid? proxyId,
        MemberId actorMemberId,
        DateTimeOffset nowUtc,
        CancellationToken ct = default);

    /// <summary>The binding of every channel account of the organization.</summary>
    Task<IReadOnlyDictionary<Guid, EgressProxyBinding>> ListProxyBindingsAsync(OrganizationId organizationId, CancellationToken ct = default);

    /// <summary>
    /// Queues a check command of a proxy unless one is already waiting or running
    /// (<see cref="EgressProxyChange.Conflict"/>); <see cref="EgressProxyChange.NotFound"/> for an unknown proxy.
    /// </summary>
    Task<EgressProxyChange> TryCreateProxyCheckAsync(ConnectorCommandRecord command, Guid proxyId, CancellationToken ct = default);

    /// <summary>Stores a check outcome, only while the proxy is still at <paramref name="revision"/>.</summary>
    Task SaveProxyCheckAsync(
        OrganizationId organizationId,
        Guid proxyId,
        int revision,
        EgressProxyCheckOutcome outcome,
        DateTimeOffset nowUtc,
        CancellationToken ct = default);
}
