// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System.Threading;
using System.Threading.Tasks;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity;

namespace Nx.Abstractions.Persistence.Identity;

/// <summary>
/// Segregated persistence port for organization tenant lookup and registration.
/// </summary>
public interface IOrganizationStore
{
    /// <summary>Gets an organization by identifier.</summary>
    Task<OrganizationRecord?> GetOrganizationAsync(OrganizationId organizationId, CancellationToken ct = default);

    /// <summary>Gets an organization by unique lowercase slug.</summary>
    Task<OrganizationRecord?> GetOrganizationBySlugAsync(string slug, CancellationToken ct = default);

    /// <summary>Creates or updates an organization tenant record.</summary>
    Task UpsertOrganizationAsync(OrganizationRecord organization, CancellationToken ct = default);
}
