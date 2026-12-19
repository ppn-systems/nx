// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel.Routing;

namespace Nx.Abstractions.Persistence.Omnichannel;

/// <summary>
/// Persistence port for the routing settings concern: per-account settings, the agent pool and the persisted weighted cycle.
/// Every method is scoped by <see cref="OrganizationId"/>.
/// </summary>
public interface IRoutingSettingsStore
{
    /// <summary>Gets the settings of a channel account; a missing row yields <see cref="RoutingSettings.CreateDefault"/>.</summary>
    Task<RoutingSettings> GetSettingsAsync(OrganizationId organizationId, Guid channelAccountId, CancellationToken ct = default);

    /// <summary>Lists the routing pool of a channel account ordered by sort order.</summary>
    Task<IReadOnlyList<RoutingAgent>> GetAgentsAsync(OrganizationId organizationId, Guid channelAccountId, CancellationToken ct = default);

    /// <summary>
    /// Lists the distinct member ids that belong to the pool of any listed channel account of the organization, ascending;
    /// an empty input returns an empty list without a round trip.
    /// </summary>
    Task<IReadOnlyList<Guid>> ListPoolMemberIdsAsync(OrganizationId organizationId, IReadOnlyList<Guid> channelAccountIds, CancellationToken ct = default);

    /// <summary>
    /// Upserts the settings and replaces the agent pool in one transaction, bumping the version; optionally resets
    /// the weighted cycle. Returns <see langword="null"/> when the channel account does not exist.
    /// </summary>
    Task<RoutingSettings?> SaveSettingsAsync(
        OrganizationId organizationId,
        RoutingSettings settings,
        IReadOnlyList<RoutingAgent> agents,
        bool resetCycle,
        MemberId updatedBy,
        CancellationToken ct = default);

    /// <summary>Deletes the persisted cycle so the next assignment refills it with the current weights.</summary>
    Task ResetCycleAsync(OrganizationId organizationId, Guid channelAccountId, CancellationToken ct = default);

    /// <summary>Gets the persisted cycle (diagnostics and tests).</summary>
    Task<IReadOnlyList<CycleSlot>> GetCycleAsync(OrganizationId organizationId, Guid channelAccountId, CancellationToken ct = default);
}
