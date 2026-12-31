// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Context;
using Nx.Contracts.Common;

namespace Nx.Abstractions.Omnichannel.Routing;

/// <summary>Routing settings administration: reads and replaces the per-account routing settings and pool, and restarts the weighted cycle.</summary>
public interface IRoutingSettingsService
{
    /// <summary>Gets the routing settings and pool of a channel account.</summary>
    Task<RoutingSettingsResult> GetSettingsAsync(RequestContext context, Guid channelAccountId, CancellationToken ct = default);

    /// <summary>Replaces the routing settings and pool.</summary>
    Task<OpStatus> SetSettingsAsync(RequestContext context, SetRoutingSettingsCommand command, CancellationToken ct = default);

    /// <summary>Restarts the weighted cycle with the current weights.</summary>
    Task<OpStatus> ResetCycleAsync(RequestContext context, Guid channelAccountId, CancellationToken ct = default);
}
