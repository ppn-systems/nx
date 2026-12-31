// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel.Routing;

namespace Nx.Abstractions.Persistence.Omnichannel.Routing;

/// <summary>
/// Persistence port for routing work discovery: the unassigned queue and auto-routed accounts.
/// Every method is scoped by <see cref="OrganizationId"/>.
/// </summary>
public interface IRoutingQueueStore
{
    /// <summary>Lists unassigned open conversations, oldest waiting first.</summary>
    Task<IReadOnlyList<QueuedConversation>> ListQueuedConversationsAsync(
        OrganizationId organizationId,
        Guid channelAccountId,
        int limit,
        CancellationToken ct = default);

    /// <summary>Lists channel accounts of the organization with routing mode round-robin or load-balanced.</summary>
    Task<IReadOnlyList<Guid>> ListAutoRoutedAccountsAsync(OrganizationId organizationId, CancellationToken ct = default);
}
