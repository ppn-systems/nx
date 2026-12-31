// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Threading;
using System.Threading.Tasks;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Organizations;

namespace Nx.Abstractions.Realtime;

/// <summary>Realtime port for changes every member of an organization sees.</summary>
public interface IOrganizationRealtimeNotifier
{
    /// <summary>Pushes the organization's current name and logo to every signed-in connection of the organization.</summary>
    Task PublishProfileChangedAsync(OrganizationId organizationId, OrganizationProfile profile, CancellationToken ct = default);
}
