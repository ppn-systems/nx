// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Omnichannel;
using Nx.Domain.Identifiers;

namespace Nx.Abstractions.Persistence.Omnichannel.Accounts;

/// <summary>
/// Resolves the organization and channel account that owns a provider account uid (for example a Facebook Page id)
/// when an inbound webhook knows no organization. Returns ids only, from the cross-organization registry.
/// </summary>
public interface IExternalChannelAccountResolver
{
    /// <summary>Finds the account of <paramref name="kind"/> whose provider uid is <paramref name="externalAccountUid"/>, or <see langword="null"/> when unknown.</summary>
    Task<(OrganizationId OrganizationId, Guid ChannelAccountId)?> FindAsync(
        ChannelKind kind,
        string externalAccountUid,
        CancellationToken ct = default);
}
