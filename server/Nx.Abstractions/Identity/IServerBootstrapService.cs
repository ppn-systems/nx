// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System.Threading;
using System.Threading.Tasks;
using Nx.Domain.Identifiers;

namespace Nx.Abstractions.Identity;

/// <summary>
/// Idempotent first-run server bootstrap creating an organization, seeding its system RBAC roles,
/// and creating its initial owner account.
/// </summary>
public interface IServerBootstrapService
{
    /// <summary>
    /// Ensures the organization, system RBAC roles, and initial owner account exist idempotently.
    /// </summary>
    Task<(OrganizationId OrganizationId, MemberId OwnerMemberId)> BootstrapAsync(
        BootstrapOrganizationCommand command,
        CancellationToken ct = default);
}
