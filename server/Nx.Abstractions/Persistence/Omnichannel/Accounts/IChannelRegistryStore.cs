// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Omnichannel;
using Nx.Domain.Identifiers;

namespace Nx.Abstractions.Persistence.Omnichannel.Accounts;

/// <summary>
/// Persistence port for the cross-organization channel registry read by connector supervisors and fallback sweeps.
/// Every tenant method takes <see cref="OrganizationId"/> first and runs under forced row-level security.
/// </summary>
public interface IChannelRegistryStore
{
    /// <summary>Lists registered channel accounts of <paramref name="kind"/> across all organizations (ids only).</summary>
    Task<IReadOnlyList<(OrganizationId OrganizationId, Guid ChannelAccountId)>> ListRegisteredChannelAccountsAsync(
        ChannelKind kind,
        CancellationToken ct = default);

    /// <summary>Lists all organization identifiers for fallback sweeps.</summary>
    Task<IReadOnlyList<OrganizationId>> ListOrganizationIdsAsync(CancellationToken ct = default);
}
