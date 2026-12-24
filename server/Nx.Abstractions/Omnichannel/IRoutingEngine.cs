// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.Domain.Identifiers;

namespace Nx.Abstractions.Omnichannel;

/// <summary>Automatic distribution engine used by the inbound pipeline and the background routing worker: routes, drains the queue and escalates.</summary>
public interface IRoutingEngine
{
    /// <summary>
    /// Tries to distribute one unassigned conversation; returns the chosen member or <see langword="null"/>. Publishes the
    /// changed conversation but not that others lost it: the caller does, after what it has yet to publish to them.
    /// </summary>
    Task<MemberId?> RouteConversationAsync(OrganizationId organizationId, Guid conversationId, CancellationToken ct = default);

    /// <summary>Distributes queued conversations of the organization; returns how many were assigned.</summary>
    Task<int> DrainQueueAsync(OrganizationId organizationId, CancellationToken ct = default);

    /// <summary>Adds an extra agent to conversations nobody read in time; returns how many were escalated.</summary>
    Task<int> EscalateAsync(OrganizationId organizationId, CancellationToken ct = default);
}
